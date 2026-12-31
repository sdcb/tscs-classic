using System.Collections.ObjectModel;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Session;

internal sealed record IncrementalLocalReuseCandidate(
    string ChangedPath,
    IReadOnlyList<string> CheckedPaths,
    IReadOnlyList<string> CompilationPaths,
    bool StableExportSurface);

/// <summary>
/// Fail-closed projection for one local edit inside an acyclic external-module component, plus
/// a narrower residual-cycle path for acyclic modules embedded in a cyclic weak component.
/// The candidate never carries a binder, checker, symbol, or semantic model across generations;
/// it only narrows which modules the next fresh compilation is allowed to check. A changed leaf
/// consumer needs no dependent recheck, and a changed producer with a provably stable primitive
/// export surface can keep its unchanged importers on detached diagnostics.
/// </summary>
internal static class IncrementalLocalReusePlanner
{
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    internal static IncrementalLocalReuseCandidate? TryCreate(
        SemanticIncrementalCompilationResult previousResult,
        IReadOnlyList<IncrementalParsedModule> nextModules,
        ProjectSnapshot nextSnapshot,
        IncrementalReusePlan plan)
    {
        ArgumentNullException.ThrowIfNull(previousResult);
        ArgumentNullException.ThrowIfNull(nextModules);
        ArgumentNullException.ThrowIfNull(nextSnapshot);
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.Decision != IncrementalReuseDecision.Incremental ||
            plan.DirectlyChangedModulePaths.Count != 1 ||
            plan.Diagnostics.CycleResidualNodeCount != 0)
        {
            return null;
        }

        var changedPath = plan.DirectlyChangedModulePaths[0];
        var nextByPath = nextModules.ToDictionary(static module => module.Path, PathComparer);
        if (!nextByPath.TryGetValue(changedPath, out var nextModule))
        {
            return null;
        }

        var dependents = plan.Graph.GetDependents(changedPath);
        var stableExportSurface = false;
        var checkedPaths = new List<string> { changedPath };
        if (dependents.Count != 0)
        {
            var previousFile = previousResult.Files.FirstOrDefault(file =>
                PathComparer.Equals(file.FilePath, changedPath));
            if (previousFile is null ||
                !StableExportSurface.TryBuild(previousFile.Source, previousFile.Syntax, out var previousSurface) ||
                !StableExportSurface.TryBuild(nextModule.Source, nextModule.Syntax, out var nextSurface))
            {
                return null;
            }

            if (StringSequenceEqual(
                    previousSurface.Select(static item => item.Signature),
                    nextSurface.Select(static item => item.Signature)))
            {
                stableExportSurface = true;
            }
            else
            {
                var affectedDependents = IncrementalApiChangeScope.FindAffectedDependents(
                    nextModules,
                    nextSnapshot,
                    plan,
                    changedPath,
                    previousSurface,
                    nextSurface);
                if (affectedDependents is null)
                {
                    return null;
                }

                checkedPaths.AddRange(affectedDependents);
            }
        }

        var checkedSet = new HashSet<string>(checkedPaths, PathComparer);
        foreach (var path in checkedPaths)
        {
            if (!nextByPath.TryGetValue(path, out var checkedModule) ||
                !AreImportsSafeForLinkOnlyDependencies(
                    path,
                    checkedModule.Syntax,
                    nextSnapshot.Observation,
                    nextByPath,
                    checkedSet))
            {
                return null;
            }
        }

        var compilationSet = new HashSet<string>(checkedSet, PathComparer);
        var queue = new Queue<string>();
        foreach (var path in checkedSet)
        {
            foreach (var dependency in plan.Graph.GetDependencies(path))
            {
                if (compilationSet.Add(dependency))
                {
                    queue.Enqueue(dependency);
                }
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var dependency in plan.Graph.GetDependencies(current))
            {
                if (compilationSet.Add(dependency))
                {
                    queue.Enqueue(dependency);
                }
            }
        }

        var snapshotPaths = new HashSet<string>(nextSnapshot.ModulePaths, PathComparer);
        if (compilationSet.Any(path => !snapshotPaths.Contains(path) || !nextByPath.ContainsKey(path)))
        {
            return null;
        }

        var compilationPaths = nextSnapshot.ModulePaths
            .Where(compilationSet.Contains)
            .ToArray();
        var orderedCheckedPaths = nextSnapshot.ModulePaths
            .Where(checkedSet.Contains)
            .ToArray();
        return new IncrementalLocalReuseCandidate(
            changedPath,
            Array.AsReadOnly(orderedCheckedPaths),
            Array.AsReadOnly(compilationPaths),
            stableExportSurface);
    }

    /// <summary>
    /// Residual-cycle prototype for a single changed source module that is not itself on a
    /// directed cycle, even when its weak component contains a cycle elsewhere. A leaf consumer
    /// rechecks its complete transitive dependency closure so imported declarations are resolved
    /// from freshly checked files instead of provisional linker types. A producer with dependents
    /// is admitted only when its complete syntactic export contract is unchanged and explicit.
    /// A changed global/ambient module, a cyclic member, any extra planner fallback, or any
    /// unresolved/unsupported dependency in the closure remains fail-closed.
    /// </summary>
    internal static IncrementalLocalReuseCandidate? TryCreateResidualCycle(
        SemanticIncrementalCompilationResult previousResult,
        IReadOnlyList<IncrementalParsedModule> nextModules,
        ProjectSnapshot nextSnapshot,
        IncrementalReusePlan plan)
    {
        ArgumentNullException.ThrowIfNull(previousResult);
        ArgumentNullException.ThrowIfNull(nextModules);
        ArgumentNullException.ThrowIfNull(nextSnapshot);
        ArgumentNullException.ThrowIfNull(plan);

        if (plan.Decision != IncrementalReuseDecision.FullRebuild ||
            plan.DirectlyChangedModulePaths.Count != 1 ||
            plan.Diagnostics.CycleResidualNodeCount == 0 ||
            plan.Diagnostics.FallbackReasons.Count == 0 ||
            !plan.Diagnostics.FallbackReasons.All(static item =>
                item.Reason == IncrementalFallbackReason.CycleDetected))
        {
            return null;
        }

        var changedPath = plan.DirectlyChangedModulePaths[0];
        var nextByPath = nextModules.ToDictionary(static module => module.Path, PathComparer);
        if (!nextByPath.TryGetValue(changedPath, out var nextModule))
        {
            return null;
        }

        var changedObservation = nextSnapshot.Observation.Graph.Modules.FirstOrDefault(module =>
            PathComparer.Equals(module.Path, changedPath));
        if (changedObservation is null ||
            !changedObservation.IsExternalModule ||
            changedObservation.IsDeclarationFile ||
            changedObservation.IsJsonFile ||
            changedObservation.IsTypeDirectiveFile ||
            changedObservation.IsGeneratedLibrary ||
            changedObservation.AffectsGlobalScope ||
            IsOnDirectedCycle(plan.Graph, changedPath))
        {
            return null;
        }

        var dependents = plan.Graph.GetDependents(changedPath);
        var stableExportSurface = false;
        if (dependents.Count != 0)
        {
            var previousFile = previousResult.Files.FirstOrDefault(file =>
                PathComparer.Equals(file.FilePath, changedPath));
            if (previousFile is null ||
                !StableExportSurface.TryBuild(previousFile.Source, previousFile.Syntax, out var previousSurface) ||
                !StableExportSurface.TryBuild(nextModule.Source, nextModule.Syntax, out var nextSurface) ||
                !StringSequenceEqual(
                    previousSurface.Select(static item => item.Signature),
                    nextSurface.Select(static item => item.Signature)))
            {
                return null;
            }

            stableExportSurface = true;
        }

        var closure = new HashSet<string>(PathComparer) { changedPath };
        var queue = new Queue<string>();
        queue.Enqueue(changedPath);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var dependency in plan.Graph.GetDependencies(current))
            {
                if (closure.Add(dependency))
                {
                    queue.Enqueue(dependency);
                }
            }
        }

        var snapshotPaths = new HashSet<string>(nextSnapshot.ModulePaths, PathComparer);
        var observationsByPath = nextSnapshot.Observation.Graph.Modules.ToDictionary(
            static module => module.Path, PathComparer);
        foreach (var path in closure)
        {
            if (!snapshotPaths.Contains(path) ||
                !nextByPath.ContainsKey(path) ||
                !observationsByPath.TryGetValue(path, out var observation) ||
                !observation.IsExternalModule ||
                observation.IsDeclarationFile ||
                observation.IsJsonFile ||
                observation.IsTypeDirectiveFile ||
                observation.IsGeneratedLibrary)
            {
                return null;
            }
        }

        var checkedPaths = nextSnapshot.ModulePaths
            .Where(closure.Contains)
            .ToArray();
        return new IncrementalLocalReuseCandidate(
            changedPath,
            Array.AsReadOnly(checkedPaths),
            Array.AsReadOnly(checkedPaths),
            stableExportSurface);
    }

    private static bool IsOnDirectedCycle(IncrementalDependencyGraph graph, string path)
    {
        var visited = new HashSet<string>(PathComparer);
        var queue = new Queue<string>();
        foreach (var dependency in graph.GetDependencies(path))
        {
            if (visited.Add(dependency))
            {
                queue.Enqueue(dependency);
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (PathComparer.Equals(current, path))
            {
                return true;
            }

            foreach (var dependency in graph.GetDependencies(current))
            {
                if (visited.Add(dependency))
                {
                    queue.Enqueue(dependency);
                }
            }
        }

        return false;
    }

    private static bool AreImportsSafeForLinkOnlyDependencies(
        string changedPath,
        SourceFileSyntax syntax,
        SnapshotObservation observation,
        IReadOnlyDictionary<string, IncrementalParsedModule> nextByPath,
        IReadOnlySet<string>? checkedTargets = null)
    {
        var moduleObservation = observation.Graph.Modules.FirstOrDefault(module =>
            PathComparer.Equals(module.Path, changedPath));
        if (moduleObservation is null || moduleObservation.ImportTypeReferences.Count != 0)
        {
            return false;
        }

        var mappedEdges = 0;
        foreach (var statement in syntax.Statements)
        {
            switch (statement)
            {
                case ImportDeclarationSyntax import:
                    if (import.HasParseError ||
                        import.IsDeferred ||
                        import.ImportAttributes is not null)
                    {
                        return false;
                    }

                    var matchingEdges = moduleObservation.Edges
                        .Where(edge => edge.SpanStart >= import.Span.Start && edge.SpanStart < import.Span.End)
                        .ToArray();
                    if (matchingEdges.Length != 1)
                    {
                        return false;
                    }

                    var edge = matchingEdges[0];
                    mappedEdges++;
                    if (edge.Kind is not ("import-value" or "import-type-only") ||
                        string.IsNullOrWhiteSpace(edge.ResolvedPath))
                    {
                        return false;
                    }

                    if (checkedTargets?.Contains(edge.ResolvedPath) == true)
                    {
                        break;
                    }

                    if (import.DefaultImport is not null ||
                        import.NamespaceImport is not null ||
                        !nextByPath.TryGetValue(edge.ResolvedPath, out var targetModule) ||
                        !StableExportSurface.TryBuild(targetModule.Source, targetModule.Syntax, out var targetSurface))
                    {
                        return false;
                    }

                    var safeExportNames = targetSurface
                        .Select(static item => item.Name)
                        .ToHashSet(StringComparer.Ordinal);
                    foreach (var specifier in import.NamedImports)
                    {
                        if (!safeExportNames.Contains(specifier.ImportedName.Value))
                        {
                            return false;
                        }
                    }

                    break;
                case ExportDeclarationSyntax export:
                    if (export.HasParseError)
                    {
                        return false;
                    }

                    if (export.ModuleSpecifier is null)
                    {
                        break;
                    }

                    var matchingExportEdges = moduleObservation.Edges
                        .Where(edge => edge.SpanStart >= export.Span.Start && edge.SpanStart < export.Span.End)
                        .ToArray();
                    if (matchingExportEdges.Length != 1)
                    {
                        return false;
                    }

                    var exportEdge = matchingExportEdges[0];
                    mappedEdges++;
                    if (exportEdge.Kind is not ("reexport-value" or "reexport-type-only") ||
                        string.IsNullOrWhiteSpace(exportEdge.ResolvedPath) ||
                        checkedTargets?.Contains(exportEdge.ResolvedPath) != true)
                    {
                        return false;
                    }

                    break;
                case ImportEqualsDeclarationSyntax:
                    return false;
            }
        }

        return mappedEdges == moduleObservation.Edges.Count &&
               moduleObservation.Edges.All(static edge =>
                   edge.Kind is "import-value" or "import-type-only" or "reexport-value" or "reexport-type-only");
    }

    private static bool StringSequenceEqual(IEnumerable<string> left, IEnumerable<string> right)
    {
        using var leftEnumerator = left.GetEnumerator();
        using var rightEnumerator = right.GetEnumerator();
        while (true)
        {
            var leftHasValue = leftEnumerator.MoveNext();
            var rightHasValue = rightEnumerator.MoveNext();
            if (leftHasValue != rightHasValue)
            {
                return false;
            }

            if (!leftHasValue)
            {
                return true;
            }

            if (!string.Equals(leftEnumerator.Current, rightEnumerator.Current, StringComparison.Ordinal))
            {
                return false;
            }
        }
    }
}

internal sealed record StableExportSurfaceEntry(string Name, string Signature);

/// <summary>
/// A deliberately small syntactic export contract. An entry is admitted only when its complete
/// externally visible type is written with self-contained primitive/literal type syntax and the
/// declaration has a body plus a stable explicit signature. Local helper declarations therefore
/// cannot silently alter an importer's view while the changed module's body is rechecked.
/// </summary>
internal static class StableExportSurface
{
    internal static bool TryBuild(
        SourceText source,
        SourceFileSyntax syntax,
        out IReadOnlyList<StableExportSurfaceEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(syntax);

        var declaredNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var statement in syntax.Statements)
        {
            if (!TryCollectDeclaredNames(statement, declaredNames))
            {
                entries = Array.Empty<StableExportSurfaceEntry>();
                return false;
            }
        }

        var surfaces = new List<StableExportSurfaceEntry>();
        var exportedNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var statement in syntax.Statements)
        {
            switch (statement)
            {
                case FunctionDeclarationSyntax function
                    when (function.Modifiers & SyntaxModifiers.Export) != 0:
                    exportedNames.Add(function.Name.Value);
                    break;
                case VariableStatementSyntax variable
                    when (variable.Modifiers & SyntaxModifiers.Export) != 0:
                    foreach (var declaration in variable.DeclarationList.Declarations)
                    {
                        if (declaration.Name is IdentifierNameSyntax identifier)
                        {
                            exportedNames.Add(identifier.Value);
                        }
                    }

                    break;
            }
        }

        foreach (var statement in syntax.Statements)
        {
            switch (statement)
            {
                case ExportDeclarationSyntax:
                case ExportAssignmentSyntax:
                case NamespaceExportDeclarationSyntax:
                    entries = Array.Empty<StableExportSurfaceEntry>();
                    return false;
                case FunctionDeclarationSyntax function
                    when (function.Modifiers & SyntaxModifiers.Export) != 0:
                    if (!TryBuildFunctionSurface(source, function, out var functionSurface))
                    {
                        entries = Array.Empty<StableExportSurfaceEntry>();
                        return false;
                    }

                    surfaces.Add(functionSurface);
                    break;
                case ExpressionStatementSyntax expressionStatement
                    when IsTopLevelExpandoMutation(expressionStatement.Expression, exportedNames):
                    entries = Array.Empty<StableExportSurfaceEntry>();
                    return false;
                case VariableStatementSyntax variable
                    when (variable.Modifiers & SyntaxModifiers.Export) != 0:
                    if (!TryBuildVariableSurfaces(source, variable, surfaces))
                    {
                        entries = Array.Empty<StableExportSurfaceEntry>();
                        return false;
                    }

                    break;
                case InterfaceDeclarationSyntax interfaceDeclaration
                    when (interfaceDeclaration.Modifiers & SyntaxModifiers.Export) != 0:
                case TypeAliasDeclarationSyntax typeAlias
                    when (typeAlias.Modifiers & SyntaxModifiers.Export) != 0:
                case ClassDeclarationSyntax classDeclaration
                    when (classDeclaration.Modifiers & SyntaxModifiers.Export) != 0:
                case EnumDeclarationSyntax enumDeclaration
                    when (enumDeclaration.Modifiers & SyntaxModifiers.Export) != 0:
                case ImportEqualsDeclarationSyntax importEquals
                    when (importEquals.Modifiers & SyntaxModifiers.Export) != 0:
                case ModuleDeclarationSyntax moduleDeclaration
                    when (moduleDeclaration.Modifiers & SyntaxModifiers.Export) != 0:
                    entries = Array.Empty<StableExportSurfaceEntry>();
                    return false;
                default:
                    break;
            }
        }

        entries = Array.AsReadOnly(surfaces.ToArray());
        return true;
    }

    private static bool TryCollectDeclaredNames(StatementSyntax statement, HashSet<string> names)
    {
        switch (statement)
        {
            case ImportDeclarationSyntax import:
                if (import.DefaultImport is not null && !names.Add(import.DefaultImport.Value))
                {
                    return false;
                }

                if (import.NamespaceImport is not null && !names.Add(import.NamespaceImport.Value))
                {
                    return false;
                }

                foreach (var specifier in import.NamedImports)
                {
                    if (!names.Add(specifier.LocalName.Value))
                    {
                        return false;
                    }
                }

                return true;
            case ImportEqualsDeclarationSyntax importEquals:
                return names.Add(importEquals.Name.Value);
            case VariableStatementSyntax variable:
                foreach (var declaration in variable.DeclarationList.Declarations)
                {
                    if (declaration.Name is not IdentifierNameSyntax identifier)
                    {
                        return false;
                    }

                    if (!names.Add(identifier.Value))
                    {
                        return false;
                    }
                }

                return true;
            case FunctionDeclarationSyntax { Name: { } name }:
                return names.Add(name.Value);
            case ClassDeclarationSyntax { Name: { } classDeclaration }:
                return names.Add(classDeclaration.Value);
            case InterfaceDeclarationSyntax interfaceDeclaration:
                return names.Add(interfaceDeclaration.Name.Value);
            case TypeAliasDeclarationSyntax typeAlias:
                return names.Add(typeAlias.Name.Value);
            case EnumDeclarationSyntax enumDeclaration:
                return names.Add(enumDeclaration.Name.Value);
            default:
                return true;
        }
    }

    private static bool TryBuildFunctionSurface(
        SourceText source,
        FunctionDeclarationSyntax function,
        out StableExportSurfaceEntry entry)
    {
        entry = null!;
        if (function.HasDecorators ||
            function.Body is null ||
            function.ReturnType is null ||
            function.IsGenerator ||
            function.TypeParameters.Count != 0 ||
            (function.Modifiers & (SyntaxModifiers.Default | SyntaxModifiers.Declare | SyntaxModifiers.Async)) != 0 ||
            !IsSelfContainedStableType(function.ReturnType))
        {
            return false;
        }

        foreach (var parameter in function.Parameters)
        {
            if (parameter.Type is null ||
                parameter.Modifiers != SyntaxModifiers.None ||
                string.Equals(parameter.Name.Value, "this", StringComparison.Ordinal) ||
                !IsSelfContainedStableType(parameter.Type))
            {
                return false;
            }
        }

        var signatureLength = function.Body.Span.Start - function.Span.Start;
        if (signatureLength <= 0)
        {
            return false;
        }

        entry = new StableExportSurfaceEntry(
            function.Name.Value,
            source.ToString(function.Span.Start, signatureLength));
        return true;
    }

    private static bool TryBuildVariableSurfaces(
        SourceText source,
        VariableStatementSyntax variable,
        List<StableExportSurfaceEntry> surfaces)
    {
        if (variable.HasDecorators ||
            (variable.Modifiers & (SyntaxModifiers.Default | SyntaxModifiers.Declare)) != 0 ||
            variable.DeclarationList.IsUsing ||
            variable.DeclarationList.IsAwaitUsing ||
            variable.DeclarationList.DeclarationKind is not (SyntaxKind.ConstKeyword or SyntaxKind.LetKeyword))
        {
            return false;
        }

        var kind = variable.DeclarationList.DeclarationKind == SyntaxKind.ConstKeyword ? "const " : "let ";
        foreach (var declaration in variable.DeclarationList.Declarations)
        {
            if (declaration.Name is not IdentifierNameSyntax identifier ||
                declaration.Type is null ||
                declaration.HasExclamation ||
                IsFunctionExpressionHostInitializer(declaration.Initializer) ||
                !IsSelfContainedStableType(declaration.Type))
            {
                return false;
            }

            var signatureLength = declaration.Type.Span.End - identifier.Span.Start;
            if (signatureLength <= 0)
            {
                return false;
            }

            surfaces.Add(new StableExportSurfaceEntry(
                identifier.Value,
                kind + source.ToString(identifier.Span.Start, signatureLength)));
        }

        return variable.DeclarationList.Declarations.Count != 0;
    }

    private static bool IsTopLevelExpandoMutation(
        ExpressionSyntax expression,
        IReadOnlySet<string> exportedNames)
    {
        if (expression is not AssignmentExpressionSyntax assignment)
        {
            return false;
        }

        var left = UnwrapParentheses(assignment.Left);
        var target = left switch
        {
            PropertyAccessExpressionSyntax access => access.Expression,
            ElementAccessExpressionSyntax element => element.Expression,
            _ => null,
        };
        return target is not null &&
               UnwrapParentheses(target) is IdentifierExpressionSyntax identifier &&
               exportedNames.Contains(identifier.Value);
    }

    private static bool IsFunctionExpressionHostInitializer(ExpressionSyntax? initializer) =>
        initializer is not null &&
        UnwrapParentheses(initializer) is ArrowFunctionSyntax or FunctionExpressionSyntax;

    private static ExpressionSyntax UnwrapParentheses(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
        {
            expression = parenthesized.Expression;
        }

        return expression;
    }

    private static bool IsSelfContainedStableType(TypeSyntax type) => type switch
    {
        KeywordTypeSyntax => true,
        FunctionTypeSyntax functionType =>
            !functionType.IsConstructor &&
            !functionType.IsAbstract &&
            functionType.TypeParameters.Count == 0 &&
            functionType.ReturnType is { } functionReturnType &&
            IsSelfContainedStableType(functionReturnType) &&
            functionType.Parameters.All(static parameter =>
                parameter.Type is { } parameterType &&
                parameter.Modifiers == SyntaxModifiers.None &&
                parameter.Initializer is null &&
                parameter.Name is IdentifierNameSyntax identifier &&
                !string.Equals(identifier.Value, "this", StringComparison.Ordinal) &&
                IsSelfContainedStableType(parameterType)),
        LiteralTypeSyntax { Literal: LiteralExpressionSyntax } => true,
        ArrayTypeSyntax array => IsSelfContainedStableType(array.ElementType),
        TupleTypeSyntax tuple => tuple.Elements.All(IsSelfContainedStableType),
        UnionTypeSyntax union => union.Types.All(IsSelfContainedStableType),
        IntersectionTypeSyntax intersection => intersection.Types.All(IsSelfContainedStableType),
        ParenthesizedTypeSyntax parenthesized => IsSelfContainedStableType(parenthesized.Type),
        OptionalTypeSyntax optional => IsSelfContainedStableType(optional.Type),
        RestTypeSyntax rest => IsSelfContainedStableType(rest.Type),
        NamedTupleMemberSyntax named => IsSelfContainedStableType(named.Type),
        TypeOperatorSyntax { OperatorToken: SyntaxKind.ReadonlyKeyword } typeOperator =>
            IsSelfContainedStableType(typeOperator.Type),
        _ => false,
    };
}
