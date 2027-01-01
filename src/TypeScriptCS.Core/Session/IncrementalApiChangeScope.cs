using System.Collections.ObjectModel;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Session;

/// <summary>
/// Bounded, fail-closed dependency scope for a changed source module export surface.
/// A changed export name is propagated only through static imports, re-exports, and local
/// declarations whose identifiers are syntactically reachable from that name. Modules whose
/// public surface may change propagate only the affected export names; any construct that
/// cannot be accounted for remains outside this narrow planner and uses the conservative
/// weak-component path instead.
/// </summary>
internal static class IncrementalApiChangeScope
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    internal static IReadOnlyList<string>? FindAffectedDependents(
        IReadOnlyList<IncrementalParsedModule> nextModules,
        ProjectSnapshot nextSnapshot,
        IncrementalReusePlan plan,
        string changedPath,
        IReadOnlyList<StableExportSurfaceEntry> previousSurface,
        IReadOnlyList<StableExportSurfaceEntry> nextSurface)
    {
        ArgumentNullException.ThrowIfNull(nextModules);
        ArgumentNullException.ThrowIfNull(nextSnapshot);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(previousSurface);
        ArgumentNullException.ThrowIfNull(nextSurface);

        if (!TryReadSurface(previousSurface, out var previousByExport) ||
            !TryReadSurface(nextSurface, out var nextByExport))
        {
            return null;
        }

        var changedExports = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in previousByExport.Keys.Concat(nextByExport.Keys).Distinct(StringComparer.Ordinal))
        {
            if (!previousByExport.TryGetValue(name, out var previousSignature) ||
                !nextByExport.TryGetValue(name, out var nextSignature) ||
                !string.Equals(previousSignature, nextSignature, StringComparison.Ordinal))
            {
                changedExports.Add(name);
            }
        }

        if (changedExports.Count == 0)
        {
            return Array.Empty<string>();
        }

        var nextByPath = new Dictionary<string, IncrementalParsedModule>(PathComparer);
        foreach (var module in nextModules)
        {
            if (!nextByPath.TryAdd(module.Path, module))
            {
                return null;
            }
        }

        var observationsByPath = new Dictionary<string, SnapshotModuleObservation>(PathComparer);
        foreach (var module in nextSnapshot.Observation.Graph.Modules)
        {
            if (!observationsByPath.TryAdd(module.Path, module))
            {
                return null;
            }
        }

        if (!nextByPath.ContainsKey(changedPath) ||
            !observationsByPath.TryGetValue(changedPath, out var changedObservation) ||
            !IsSafeExternalSource(changedObservation))
        {
            return null;
        }

        var reverseReachable = new HashSet<string>(PathComparer);
        var reverseQueue = new Queue<string>();
        foreach (var dependent in plan.Graph.GetDependents(changedPath))
        {
            if (reverseReachable.Add(dependent))
            {
                reverseQueue.Enqueue(dependent);
            }
        }

        while (reverseQueue.Count > 0)
        {
            var current = reverseQueue.Dequeue();
            foreach (var dependent in plan.Graph.GetDependents(current))
            {
                if (reverseReachable.Add(dependent))
                {
                    reverseQueue.Enqueue(dependent);
                }
            }
        }

        if (reverseReachable.Contains(changedPath))
        {
            return null;
        }

        var taintByModule = new Dictionary<string, HashSet<string>>(PathComparer)
        {
            [changedPath] = changedExports,
        };
        var affected = new HashSet<string>(PathComparer);
        var pending = new Queue<string>();
        var pendingSet = new HashSet<string>(PathComparer);

        void Schedule(string path)
        {
            if (reverseReachable.Contains(path) && pendingSet.Add(path))
            {
                pending.Enqueue(path);
            }
        }

        foreach (var dependent in plan.Graph.GetDependents(changedPath))
        {
            Schedule(dependent);
        }

        while (pending.Count > 0)
        {
            var path = pending.Dequeue();
            pendingSet.Remove(path);
            var hasTaintedDependency = false;
            foreach (var dependency in plan.Graph.GetDependencies(path))
            {
                if (taintByModule.ContainsKey(dependency))
                {
                    hasTaintedDependency = true;
                    break;
                }
            }

            if (!hasTaintedDependency)
            {
                continue;
            }

            var analysis = AnalyzeDependent(
                path,
                plan.Graph,
                taintByModule,
                nextByPath,
                observationsByPath);
            if (analysis.Unsupported)
            {
                if (plan.Graph.GetDependents(path).Count != 0)
                {
                    return null;
                }

                // The changed module is a direct dependency and this is a terminal
                // consumer. Recheck that consumer; no downstream API can observe it.
                affected.Add(path);
                continue;
            }

            if (!analysis.ReferencesChangedExport)
            {
                continue;
            }

            affected.Add(path);
            if (analysis.OutwardChangedExports.Count == 0)
            {
                if (analysis.ExplicitReexports.Count == 0)
                {
                    continue;
                }

                // An acyclic barrel may continue the taint only through explicit
                // identifier-to-identifier named re-exports. AnalyzeDependent has
                // already rejected any additional local/inferred outward taint or
                // mixed export form in that barrel.
                var propagated = new HashSet<string>(StringComparer.Ordinal);
                foreach (var alias in analysis.ExplicitReexports)
                {
                    propagated.Add(alias.ExportedName);
                }

                taintByModule[path] = propagated;
                foreach (var dependent in plan.Graph.GetDependents(path))
                {
                    Schedule(dependent);
                }

                continue;
            }

            // A consumer whose public surface can change through a local or
            // inferred export keeps the existing conservative component check.
            return null;
        }

        return Array.AsReadOnly(nextSnapshot.ModulePaths.Where(affected.Contains).ToArray());
    }

    private static bool TryReadSurface(
        IReadOnlyList<StableExportSurfaceEntry> entries,
        out Dictionary<string, string> signatures)
    {
        signatures = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (!signatures.TryAdd(entry.Name, entry.Signature))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsSafeExternalSource(SnapshotModuleObservation module) =>
        module.IsExternalModule &&
        !module.IsDeclarationFile &&
        !module.IsJsonFile &&
        !module.IsTypeDirectiveFile &&
        !module.IsGeneratedLibrary &&
        !module.AffectsGlobalScope &&
        !module.HasGlobalAugmentation &&
        !module.HasUnresolvedModuleAugmentation;

    private static DependentAnalysis AnalyzeDependent(
        string path,
        IncrementalDependencyGraph graph,
        IReadOnlyDictionary<string, HashSet<string>> taintByModule,
        IReadOnlyDictionary<string, IncrementalParsedModule> nextByPath,
        IReadOnlyDictionary<string, SnapshotModuleObservation> observationsByPath)
    {
        if (!nextByPath.TryGetValue(path, out var module) ||
            !observationsByPath.TryGetValue(path, out var observation) ||
            !IsSafeExternalSource(observation))
        {
            return DependentAnalysis.UnsupportedResult;
        }

        var taintedDependencies = new Dictionary<string, HashSet<string>>(PathComparer);
        foreach (var dependency in graph.GetDependencies(path))
        {
            if (taintByModule.TryGetValue(dependency, out var taint))
            {
                taintedDependencies[dependency] = taint;
            }
        }

        if (taintedDependencies.Count == 0)
        {
            return DependentAnalysis.NoReference;
        }

        var localTaint = new HashSet<string>(StringComparer.Ordinal);
        var outwardTaint = new HashSet<string>(StringComparer.Ordinal);
        var explicitReexports = new List<ExplicitReexportAlias>();
        var matchedEdges = new HashSet<SnapshotModuleEdgeObservation>();
        var referencesChangedExport = false;

        foreach (var statement in module.Syntax.Statements)
        {
            switch (statement)
            {
                case ImportDeclarationSyntax import:
                {
                    var matchingEdges = observation.Edges
                        .Where(edge => edge.SpanStart >= import.Span.Start && edge.SpanStart < import.Span.End)
                        .ToArray();
                    if (matchingEdges.Length != 1)
                    {
                        return DependentAnalysis.UnsupportedResult;
                    }

                    var edge = matchingEdges[0];
                    matchedEdges.Add(edge);
                    if (string.IsNullOrWhiteSpace(edge.ResolvedPath) ||
                        !taintedDependencies.TryGetValue(edge.ResolvedPath, out var targetTaint))
                    {
                        break;
                    }

                    if (import.HasParseError ||
                        import.IsDeferred ||
                        import.ImportAttributes is not null ||
                        edge.Kind is not ("import-value" or "import-type-only") ||
                        import.NamedImports.Any(static specifier =>
                            specifier.ImportedName is not IdentifierNameSyntax))
                    {
                        return DependentAnalysis.UnsupportedResult;
                    }

                    foreach (var specifier in import.NamedImports)
                    {
                        if (targetTaint.Contains(specifier.ImportedName.Value))
                        {
                            referencesChangedExport = true;
                            localTaint.Add(specifier.LocalName.Value);
                        }
                    }

                    if (import.DefaultImport is not null && targetTaint.Contains("default"))
                    {
                        referencesChangedExport = true;
                        localTaint.Add(import.DefaultImport.Value);
                    }

                    if (import.NamespaceImport is not null && targetTaint.Count != 0)
                    {
                        referencesChangedExport = true;
                        localTaint.Add(import.NamespaceImport.Value);
                    }

                    break;
                }
                case ExportDeclarationSyntax export when export.ModuleSpecifier is not null:
                {
                    var matchingEdges = observation.Edges
                        .Where(edge => edge.SpanStart >= export.Span.Start && edge.SpanStart < export.Span.End)
                        .ToArray();
                    if (matchingEdges.Length != 1)
                    {
                        return DependentAnalysis.UnsupportedResult;
                    }

                    var edge = matchingEdges[0];
                    matchedEdges.Add(edge);
                    if (string.IsNullOrWhiteSpace(edge.ResolvedPath) ||
                        !taintedDependencies.TryGetValue(edge.ResolvedPath, out var targetTaint))
                    {
                        break;
                    }

                    if (export.HasParseError ||
                        export.ImportAttributes is not null ||
                        edge.Kind is not ("reexport-value" or "reexport-type-only") ||
                        export.NamedExports.Any(static specifier =>
                            specifier.LocalName is not IdentifierNameSyntax ||
                            specifier.ExportedName is not IdentifierNameSyntax) ||
                        export.NamespaceExport is not (null or IdentifierNameSyntax))
                    {
                        return DependentAnalysis.UnsupportedResult;
                    }

                    if (export.HasNamedExportsClause)
                    {
                        foreach (var specifier in export.NamedExports)
                        {
                            if (targetTaint.Contains(specifier.LocalName.Value))
                            {
                                referencesChangedExport = true;
                                explicitReexports.Add(new ExplicitReexportAlias(
                                    specifier.LocalName.Value,
                                    specifier.ExportedName.Value));
                            }
                        }
                    }
                    else if (export.NamespaceExport is not null)
                    {
                        if (targetTaint.Count != 0)
                        {
                            return DependentAnalysis.UnsupportedResult;
                        }
                    }
                    else
                    {
                        foreach (var name in targetTaint)
                        {
                            if (string.Equals(name, "default", StringComparison.Ordinal))
                            {
                                continue;
                            }

                            return DependentAnalysis.UnsupportedResult;
                        }
                    }

                    break;
                }
                case ImportEqualsDeclarationSyntax importEquals:
                {
                    var matchingEdges = observation.Edges
                        .Where(edge => edge.SpanStart >= importEquals.Span.Start && edge.SpanStart < importEquals.Span.End)
                        .ToArray();
                    if (matchingEdges.Length > 1)
                    {
                        return DependentAnalysis.UnsupportedResult;
                    }

                    if (matchingEdges.Length == 1)
                    {
                        var edge = matchingEdges[0];
                        matchedEdges.Add(edge);
                        if (!string.IsNullOrWhiteSpace(edge.ResolvedPath) &&
                            taintedDependencies.ContainsKey(edge.ResolvedPath))
                        {
                            if (edge.Kind is not ("import-equals-require" or "import-equals-type-only"))
                            {
                                return DependentAnalysis.UnsupportedResult;
                            }

                            referencesChangedExport = true;
                            localTaint.Add(importEquals.Name.Value);
                        }
                    }

                    break;
                }
            }
        }

        foreach (var reference in observation.ImportTypeReferences)
        {
            if (!string.IsNullOrWhiteSpace(reference.ResolvedPath) &&
                taintedDependencies.ContainsKey(reference.ResolvedPath))
            {
                return DependentAnalysis.UnsupportedResult;
            }
        }

        foreach (var edge in observation.Edges)
        {
            if (!matchedEdges.Contains(edge) &&
                !string.IsNullOrWhiteSpace(edge.ResolvedPath) &&
                taintedDependencies.ContainsKey(edge.ResolvedPath))
            {
                return DependentAnalysis.UnsupportedResult;
            }
        }

        if (!referencesChangedExport)
        {
            return DependentAnalysis.NoReference;
        }

        if (graph.GetDependents(path).Count == 0)
        {
            return new DependentAnalysis(
                true,
                Array.Empty<string>(),
                Array.Empty<ExplicitReexportAlias>(),
                unsupported: false);
        }

        var declarations = new List<TopLevelDeclaration>();
        var opaqueStatements = new List<StatementSyntax>();
        foreach (var statement in module.Syntax.Statements)
        {
            switch (statement)
            {
                case ImportDeclarationSyntax:
                case ExportDeclarationSyntax:
                case ExportAssignmentSyntax:
                case EmptyStatementSyntax:
                    break;
                case VariableStatementSyntax variable:
                {
                    var names = new List<string>();
                    foreach (var declaration in variable.DeclarationList.Declarations)
                    {
                        if (declaration.Name is not IdentifierNameSyntax identifier)
                        {
                            return DependentAnalysis.UnsupportedResult;
                        }

                        names.Add(identifier.Value);
                    }

                    declarations.Add(new TopLevelDeclaration(statement, names));
                    break;
                }
                case FunctionDeclarationSyntax function:
                    declarations.Add(new TopLevelDeclaration(statement, [function.Name.Value]));
                    break;
                case ClassDeclarationSyntax classDeclaration when classDeclaration.Name is not null:
                    declarations.Add(new TopLevelDeclaration(statement, [classDeclaration.Name.Value]));
                    break;
                case InterfaceDeclarationSyntax interfaceDeclaration:
                    declarations.Add(new TopLevelDeclaration(statement, [interfaceDeclaration.Name.Value]));
                    break;
                case TypeAliasDeclarationSyntax typeAlias:
                    declarations.Add(new TopLevelDeclaration(statement, [typeAlias.Name.Value]));
                    break;
                case EnumDeclarationSyntax enumDeclaration:
                    declarations.Add(new TopLevelDeclaration(statement, [enumDeclaration.Name.Value]));
                    break;
                case ImportEqualsDeclarationSyntax importEquals:
                    if (localTaint.Contains(importEquals.Name.Value))
                    {
                        break;
                    }

                    declarations.Add(new TopLevelDeclaration(statement, [importEquals.Name.Value]));
                    break;
                default:
                    opaqueStatements.Add(statement);
                    break;
            }
        }

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var declaration in declarations)
            {
                if (declaration.Names.All(localTaint.Contains) ||
                    !ContainsTaintedIdentifier(module.Source, declaration.Statement.Span, localTaint))
                {
                    continue;
                }

                foreach (var name in declaration.Names)
                {
                    changed |= localTaint.Add(name);
                }
            }

            foreach (var statement in opaqueStatements)
            {
                if (ContainsTaintedIdentifier(module.Source, statement.Span, localTaint))
                {
                    return DependentAnalysis.UnsupportedResult;
                }
            }
        }

        foreach (var statement in module.Syntax.Statements)
        {
            switch (statement)
            {
                case ExportDeclarationSyntax { ModuleSpecifier: null } export:
                    if (export.HasParseError ||
                        export.ImportAttributes is not null ||
                        export.NamedExports.Any(static specifier =>
                            specifier.LocalName is not IdentifierNameSyntax ||
                            specifier.ExportedName is not IdentifierNameSyntax))
                    {
                        return DependentAnalysis.UnsupportedResult;
                    }

                    foreach (var specifier in export.NamedExports)
                    {
                        if (localTaint.Contains(specifier.LocalName.Value))
                        {
                            return DependentAnalysis.UnsupportedResult;
                        }
                    }

                    break;
                case FunctionDeclarationSyntax function
                    when (function.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    var exportedName = (function.Modifiers & SyntaxModifiers.Default) != 0
                        ? "default"
                        : function.Name.Value;
                    var fullyTyped = function.ReturnType is not null &&
                        function.Parameters.All(static parameter => parameter.Type is not null);
                    if (!fullyTyped)
                    {
                        if (localTaint.Contains(function.Name.Value) ||
                            ContainsTaintedIdentifier(module.Source, function.Span, localTaint))
                        {
                            outwardTaint.Add(exportedName);
                        }
                    }
                    else
                    {
                        var signatureStart = function.Name.Span.End;
                        var signatureEnd = function.Body?.Span.Start ?? function.Span.End;
                        if (signatureStart < signatureEnd &&
                            ContainsTaintedIdentifier(
                                module.Source,
                                new TextSpan(signatureStart, signatureEnd - signatureStart),
                                localTaint))
                        {
                            outwardTaint.Add(exportedName);
                        }
                    }

                    break;
                }
                case VariableStatementSyntax variable
                    when (variable.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    foreach (var declaration in variable.DeclarationList.Declarations)
                    {
                        if (declaration.Name is not IdentifierNameSyntax identifier)
                        {
                            return DependentAnalysis.UnsupportedResult;
                        }

                        if (declaration.Type is not null)
                        {
                            if (ContainsTaintedIdentifier(module.Source, declaration.Type.Span, localTaint))
                            {
                                outwardTaint.Add(identifier.Value);
                            }
                        }
                        else if (localTaint.Contains(identifier.Value) ||
                                 (declaration.Initializer is not null &&
                                  ContainsTaintedIdentifier(module.Source, declaration.Initializer.Span, localTaint)))
                        {
                            outwardTaint.Add(identifier.Value);
                        }
                    }

                    break;
                }
                case ClassDeclarationSyntax classDeclaration
                    when (classDeclaration.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    if (ContainsTaintedIdentifier(module.Source, classDeclaration.Span, localTaint))
                    {
                        outwardTaint.Add((classDeclaration.Modifiers & SyntaxModifiers.Default) != 0 ||
                                         classDeclaration.Name is null
                            ? "default"
                            : classDeclaration.Name.Value);
                    }

                    break;
                }
                case InterfaceDeclarationSyntax interfaceDeclaration
                    when (interfaceDeclaration.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    if (ContainsTaintedIdentifier(module.Source, interfaceDeclaration.Span, localTaint))
                    {
                        outwardTaint.Add(interfaceDeclaration.Name.Value);
                    }

                    break;
                }
                case TypeAliasDeclarationSyntax typeAlias
                    when (typeAlias.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    if (ContainsTaintedIdentifier(module.Source, typeAlias.Span, localTaint))
                    {
                        outwardTaint.Add(typeAlias.Name.Value);
                    }

                    break;
                }
                case EnumDeclarationSyntax enumDeclaration
                    when (enumDeclaration.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    if (ContainsTaintedIdentifier(module.Source, enumDeclaration.Span, localTaint))
                    {
                        outwardTaint.Add(enumDeclaration.Name.Value);
                    }

                    break;
                }
                case ImportEqualsDeclarationSyntax importEquals
                    when (importEquals.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    if (localTaint.Contains(importEquals.Name.Value) ||
                        ContainsTaintedIdentifier(module.Source, importEquals.Span, localTaint))
                    {
                        outwardTaint.Add(importEquals.Name.Value);
                    }

                    break;
                }
                case ExportAssignmentSyntax exportAssignment:
                {
                    if (!ContainsTaintedIdentifier(module.Source, exportAssignment.Span, localTaint))
                    {
                        break;
                    }

                    if (exportAssignment.IsExportEquals)
                    {
                        return DependentAnalysis.UnsupportedResult;
                    }

                    outwardTaint.Add("default");
                    break;
                }
                case NamespaceExportDeclarationSyntax namespaceExport:
                    if (ContainsTaintedIdentifier(module.Source, namespaceExport.Span, localTaint))
                    {
                        return DependentAnalysis.UnsupportedResult;
                    }

                    break;
                case ModuleDeclarationSyntax moduleDeclaration:
                    if (ContainsTaintedIdentifier(module.Source, moduleDeclaration.Span, localTaint))
                    {
                        return DependentAnalysis.UnsupportedResult;
                    }

                    break;
            }
        }

        if (explicitReexports.Count != 0)
        {
            if (outwardTaint.Count != 0 ||
                !TryValidateExplicitReexportBarrel(module, observation))
            {
                return DependentAnalysis.UnsupportedResult;
            }

            return new DependentAnalysis(
                true,
                Array.Empty<string>(),
                Array.AsReadOnly(explicitReexports
                    .OrderBy(static alias => alias.ExportedName, StringComparer.Ordinal)
                    .ThenBy(static alias => alias.SourceName, StringComparer.Ordinal)
                    .ToArray()),
                unsupported: false);
        }

        return new DependentAnalysis(
            true,
            Array.AsReadOnly(outwardTaint.OrderBy(static name => name, StringComparer.Ordinal).ToArray()),
            Array.Empty<ExplicitReexportAlias>(),
            unsupported: false);
    }

    /// <summary>
    /// A barrel that propagates a tainted export name must consist only of explicit
    /// identifier-to-identifier named export declarations (plus other unambiguous,
    /// explicitly named public exports). Wildcard or namespace re-exports, unresolved
    /// edges, unsupported syntax, and duplicate public names fail closed.
    /// </summary>
    private static bool TryValidateExplicitReexportBarrel(
        IncrementalParsedModule module,
        SnapshotModuleObservation observation)
    {
        foreach (var edge in observation.Edges)
        {
            if (string.IsNullOrWhiteSpace(edge.ResolvedPath) ||
                edge.Kind is "dynamic-import" or "module-augmentation")
            {
                return false;
            }
        }

        var exportedNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var statement in module.Syntax.Statements)
        {
            switch (statement)
            {
                case ImportDeclarationSyntax import:
                    if (import.HasParseError || import.ImportAttributes is not null)
                    {
                        return false;
                    }

                    break;
                case ExportDeclarationSyntax export:
                {
                    if (export.HasParseError ||
                        export.ImportAttributes is not null ||
                        !export.HasNamedExportsClause ||
                        export.NamespaceExport is not null ||
                        export.NamedExports.Any(static specifier =>
                            specifier.LocalName is not IdentifierNameSyntax ||
                            specifier.ExportedName is not IdentifierNameSyntax))
                    {
                        return false;
                    }

                    if (export.ModuleSpecifier is not null)
                    {
                        var matchingEdges = observation.Edges
                            .Where(edge => edge.SpanStart >= export.Span.Start &&
                                           edge.SpanStart < export.Span.End)
                            .ToArray();
                        if (matchingEdges.Length != 1 ||
                            string.IsNullOrWhiteSpace(matchingEdges[0].ResolvedPath) ||
                            matchingEdges[0].Kind is not ("reexport-value" or "reexport-type-only"))
                        {
                            return false;
                        }
                    }

                    foreach (var specifier in export.NamedExports)
                    {
                        if (!exportedNames.Add(specifier.ExportedName.Value))
                        {
                            return false;
                        }
                    }

                    break;
                }
                case NamespaceExportDeclarationSyntax:
                    return false;
                case ExportAssignmentSyntax exportAssignment:
                    if (exportAssignment.IsExportEquals || !exportedNames.Add("default"))
                    {
                        return false;
                    }

                    break;
                case FunctionDeclarationSyntax function
                    when (function.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    var exportedName = (function.Modifiers & SyntaxModifiers.Default) != 0
                        ? "default"
                        : function.Name.Value;
                    if (!exportedNames.Add(exportedName))
                    {
                        return false;
                    }

                    break;
                }
                case VariableStatementSyntax variable
                    when (variable.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    foreach (var declaration in variable.DeclarationList.Declarations)
                    {
                        if (declaration.Name is not IdentifierNameSyntax identifier ||
                            !exportedNames.Add(identifier.Value))
                        {
                            return false;
                        }
                    }

                    break;
                }
                case ClassDeclarationSyntax classDeclaration
                    when (classDeclaration.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    var exportedName = (classDeclaration.Modifiers & SyntaxModifiers.Default) != 0 ||
                                       classDeclaration.Name is null
                        ? "default"
                        : classDeclaration.Name.Value;
                    if (!exportedNames.Add(exportedName))
                    {
                        return false;
                    }

                    break;
                }
                case InterfaceDeclarationSyntax interfaceDeclaration
                    when (interfaceDeclaration.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    if (!exportedNames.Add(interfaceDeclaration.Name.Value))
                    {
                        return false;
                    }

                    break;
                }
                case TypeAliasDeclarationSyntax typeAlias
                    when (typeAlias.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    if (!exportedNames.Add(typeAlias.Name.Value))
                    {
                        return false;
                    }

                    break;
                }
                case EnumDeclarationSyntax enumDeclaration
                    when (enumDeclaration.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    if (!exportedNames.Add(enumDeclaration.Name.Value))
                    {
                        return false;
                    }

                    break;
                }
                case ImportEqualsDeclarationSyntax importEquals
                    when (importEquals.Modifiers & SyntaxModifiers.Export) != 0:
                {
                    if (!exportedNames.Add(importEquals.Name.Value))
                    {
                        return false;
                    }

                    break;
                }
                case ModuleDeclarationSyntax moduleDeclaration
                    when (moduleDeclaration.Modifiers & SyntaxModifiers.Export) != 0:
                    return false;
            }
        }

        return true;
    }

    private static bool ContainsTaintedIdentifier(
        SourceText source,
        TextSpan span,
        IReadOnlySet<string> taintedNames)
    {
        if (taintedNames.Count == 0 || span.Length <= 0)
        {
            return false;
        }

        var scanner = new Scanner(source, new DiagnosticBag(), span.Start);
        scanner.NextToken();
        while (scanner.Token.Kind != SyntaxKind.EndOfFileToken && scanner.Token.Start < span.End)
        {
            var token = scanner.Token;
            if (token.Start >= span.End)
            {
                break;
            }

            if (token.Kind.IsIdentifierKind())
            {
                var text = source.ToString(token.Start, Math.Max(0, token.End - token.Start));
                if (text.IndexOf('\\') >= 0 || taintedNames.Contains(text))
                {
                    return true;
                }
            }

            scanner.NextToken();
        }

        return false;
    }

    private sealed record TopLevelDeclaration(
        StatementSyntax Statement,
        IReadOnlyList<string> Names);

    private sealed record ExplicitReexportAlias(
        string SourceName,
        string ExportedName);

    private sealed record DependentAnalysis(
        bool ReferencesChangedExport,
        IReadOnlyList<string> OutwardChangedExports,
        IReadOnlyList<ExplicitReexportAlias> ExplicitReexports,
        bool unsupported)
    {
        internal bool Unsupported => unsupported;

        internal static DependentAnalysis UnsupportedResult { get; } =
            new(false, Array.Empty<string>(), Array.Empty<ExplicitReexportAlias>(), unsupported: true);

        internal static DependentAnalysis NoReference { get; } =
            new(false, Array.Empty<string>(), Array.Empty<ExplicitReexportAlias>(), unsupported: false);
    }
}
