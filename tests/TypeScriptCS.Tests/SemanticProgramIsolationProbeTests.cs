using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Session;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class SemanticProgramIsolationProbeTests
{
    private const string ResolverProbeSource = "declare const value: Target;\n";

    private const string ClassMemberProbeSource = """
        class Box {
          marker: string = "";
        }
        """;

    private const string InheritanceProbeSource = """
        class Base {}
        class Mid extends Base {}
        class Leaf extends Mid {}
        class DirectLeaf extends Base {}
        """;

    // The shared source has no declarations for Target or Base. Each program supplies
    // Target through its own ambient declaration module in the full-pipeline probes.
    private const string SharedProgramSource = """
        declare module "probe" {
          export var ambientValue: Target;
        }

        namespace Probe {
          var value: Target = null as any;
          var text: string = value;
        }

        class Base {
          protected marker: string = "";
        }
        class Mid extends Base {}
        class Leaf extends Mid {}
        class DirectLeaf extends Base {}
        """;

    [Fact]
    public void DeclarationTypeResolvers_SharedTypeSyntax_KeepPerProgramBindings()
    {
        var shared = ParseSource(ResolverProbeSource, "resolver-shared.ts");
        var targetType = FindTypedVariableType(shared.Syntax);
        var programA = CreateResolverProgram(shared, PrimitiveType.String);
        var programB = CreateResolverProgram(shared, PrimitiveType.Number);

        var actual = new List<string>();
        programA.Resolver.RegisterDeclarationTypeResolver(targetType);
        actual.Add($"aBeforeB={DisplayName(programA.Resolver.ResolveType(targetType))}");

        programB.Resolver.RegisterDeclarationTypeResolver(targetType);
        actual.Add($"aAfterB={DisplayName(programA.Resolver.ResolveType(targetType))}");
        actual.Add($"bAfterB={DisplayName(programB.Resolver.ResolveType(targetType))}");

        // A -> B -> A interleaving must not let either registration overwrite the other
        // program's binding for this TypeSyntax node.
        programA.Resolver.RegisterDeclarationTypeResolver(targetType);
        actual.Add($"aAfterReRegister={DisplayName(programA.Resolver.ResolveType(targetType))}");
        actual.Add($"bAfterReRegister={DisplayName(programB.Resolver.ResolveType(targetType))}");

        AssertProbe(
            string.Join(
                "; ",
                "aBeforeB=string",
                "aAfterB=string",
                "bAfterB=number",
                "aAfterReRegister=string",
                "bAfterReRegister=number"),
            actual);
        Assert.Empty(programA.Diagnostics.Diagnostics);
        Assert.Empty(programB.Diagnostics.Diagnostics);
    }

    [Fact]
    public void DeclaringClassByMember_SharedClassSyntax_KeepsPerProgramDeclaringClass()
    {
        var shared = ParseSource(ClassMemberProbeSource, "class-shared.ts");
        var declaration = Assert.IsType<ClassDeclarationSyntax>(Assert.Single(shared.Syntax.Statements));

        var programA = CreateEmptyResolverProgram(shared);
        var boxA = new ClassSymbol("Box", declaration, programA.Resolver);
        var typeA = Assert.IsType<ObjectType>(boxA.Type);
        var memberA = Assert.Single(typeA.Properties, static property => property.Name == "marker");

        var programB = CreateEmptyResolverProgram(shared);
        var boxB = new ClassSymbol("Box", declaration, programB.Resolver);
        var typeB = Assert.IsType<ObjectType>(boxB.Type);
        var memberB = Assert.Single(typeB.Properties, static property => property.Name == "marker");

        var declaringA = TypeRelations.GetDeclaringClassSymbol(typeA, memberA);
        var declaringB = TypeRelations.GetDeclaringClassSymbol(typeB, memberB);

        var actual = new[]
        {
            $"sharedMemberSyntax={ReferenceEquals(memberA.Declaration, memberB.Declaration)}",
            $"aDeclaringIsA={ReferenceEquals(declaringA, boxA)}",
            $"aDeclaringLeakedB={ReferenceEquals(declaringA, boxB)}",
            $"bDeclaringIsB={ReferenceEquals(declaringB, boxB)}",
        };

        AssertProbe(
            string.Join(
                "; ",
                "sharedMemberSyntax=True",
                "aDeclaringIsA=True",
                "aDeclaringLeakedB=False",
                "bDeclaringIsB=True"),
            actual);
    }

    [Fact]
    public void ClassesBySource_SharedSourceText_KeepsInheritanceAndCrossProgramResolutionSeparate()
    {
        var shared = ParseSource(InheritanceProbeSource, "inheritance-shared.ts");

        var programA = CreateEmptyResolverProgram(shared);
        var baseA = CreateClass(shared.Syntax, "Base", programA.Resolver);
        var midA = CreateClass(shared.Syntax, "Mid", programA.Resolver);
        var leafA = CreateClass(shared.Syntax, "Leaf", programA.Resolver);
        var directLeafA = CreateClass(shared.Syntax, "DirectLeaf", programA.Resolver);
        MaterializeClasses(baseA, midA, leafA, directLeafA);

        var beforeSecondProgram = TypeRelations.IsClassDerivedFrom(leafA, baseA);

        var programB = CreateEmptyResolverProgram(shared);
        var baseB = CreateClass(shared.Syntax, "Base", programB.Resolver);
        var midB = CreateClass(shared.Syntax, "Mid", programB.Resolver);
        var leafB = CreateClass(shared.Syntax, "Leaf", programB.Resolver);
        var directLeafB = CreateClass(shared.Syntax, "DirectLeaf", programB.Resolver);
        MaterializeClasses(baseB, midB, leafB, directLeafB);

        var actual = new[]
        {
            $"beforeSecondProgram={beforeSecondProgram}",
            $"aLeafToABase={TypeRelations.IsClassDerivedFrom(leafA, baseA)}",
            $"bLeafToBBase={TypeRelations.IsClassDerivedFrom(leafB, baseB)}",
            $"aLeafToBBase={TypeRelations.IsClassDerivedFrom(leafA, baseB)}",
            $"aDirectToABase={TypeRelations.IsClassDerivedFrom(directLeafA, baseA)}",
            $"aDirectToBBase={TypeRelations.IsClassDerivedFrom(directLeafA, baseB)}",
            $"bDirectToABase={TypeRelations.IsClassDerivedFrom(directLeafB, baseA)}",
        };

        AssertProbe(
            string.Join(
                "; ",
                "beforeSecondProgram=True",
                "aLeafToABase=True",
                "bLeafToBBase=True",
                "aLeafToBBase=False",
                "aDirectToABase=True",
                "aDirectToBBase=False",
                "bDirectToABase=False"),
            actual);
    }

    [Fact]
    public void FullProgramBindingAndInterleavedChecks_KeepSharedAstStateIsolated()
    {
        var root = Path.Combine(Path.GetTempPath(), "typescriptcs-semantic-isolation-probe", "interleaved");
        var sharedPath = Path.Combine(root, "shared.ts");
        var shared = ParseSource(SharedProgramSource, sharedPath);
        var programA = CreateFullProgram(shared, root, "a-companion.d.ts", "type Target = string;\n");
        var programB = CreateFullProgram(shared, root, "b-companion.d.ts", "type Target = number;\n");

        // Bind both programs before either checks so both DeclarationTypeResolvers entries
        // are live while program A checks the shared AST.
        programA.Bind();
        programB.Bind();
        _ = programA.CheckShared();
        var aAmbientType = programA.CheckAmbientValueType();

        var baseA = GetClass(programA, "Base");
        var midA = GetClass(programA, "Mid");
        var leafA = GetClass(programA, "Leaf");
        var directLeafA = GetClass(programA, "DirectLeaf");
        MaterializeClasses(baseA, midA, leafA, directLeafA);
        var baseTypeA = Assert.IsType<ObjectType>(baseA.Type);
        var markerA = Assert.Single(baseTypeA.Properties, static property => property.Name == "marker");
        var beforeSecondCheck = TypeRelations.IsClassDerivedFrom(leafA, baseA);

        _ = programB.CheckShared();
        var bAmbientType = programB.CheckAmbientValueType();

        var baseB = GetClass(programB, "Base");
        var midB = GetClass(programB, "Mid");
        var leafB = GetClass(programB, "Leaf");
        var directLeafB = GetClass(programB, "DirectLeaf");
        MaterializeClasses(baseB, midB, leafB, directLeafB);
        var baseTypeB = Assert.IsType<ObjectType>(baseB.Type);
        var markerB = Assert.Single(baseTypeB.Properties, static property => property.Name == "marker");

        var declaringA = TypeRelations.GetDeclaringClassSymbol(baseTypeA, markerA);
        var declaringB = TypeRelations.GetDeclaringClassSymbol(baseTypeB, markerB);
        var actual = new[]
        {
            $"sharedMemberSyntax={ReferenceEquals(markerA.Declaration, markerB.Declaration)}",
            $"beforeSecondCheck={beforeSecondCheck}",
            $"aDiagnostics={FormatCodes(programA.SharedModule.Diagnostics)}",
            $"bDiagnostics={FormatCodes(programB.SharedModule.Diagnostics)}",
            $"aAmbientType={aAmbientType}",
            $"bAmbientType={bAmbientType}",
            $"aDeclaringIsA={ReferenceEquals(declaringA, baseA)}",
            $"aDeclaringLeakedB={ReferenceEquals(declaringA, baseB)}",
            $"bDeclaringIsB={ReferenceEquals(declaringB, baseB)}",
            $"aLeafToBase={TypeRelations.IsClassDerivedFrom(leafA, baseA)}",
            $"bLeafToBase={TypeRelations.IsClassDerivedFrom(leafB, baseB)}",
            $"aLeafToBBase={TypeRelations.IsClassDerivedFrom(leafA, baseB)}",
            $"aDirectToABase={TypeRelations.IsClassDerivedFrom(directLeafA, baseA)}",
            $"aDirectToBBase={TypeRelations.IsClassDerivedFrom(directLeafA, baseB)}",
            $"bDirectToABase={TypeRelations.IsClassDerivedFrom(directLeafB, baseA)}",
        };

        AssertProbe(
            string.Join(
                "; ",
                "sharedMemberSyntax=True",
                "beforeSecondCheck=True",
                "aDiagnostics=none",
                "bDiagnostics=2322",
                "aAmbientType=string",
                "bAmbientType=number",
                "aDeclaringIsA=True",
                "aDeclaringLeakedB=False",
                "bDeclaringIsB=True",
                "aLeafToBase=True",
                "bLeafToBase=True",
                "aLeafToBBase=False",
                "aDirectToABase=True",
                "aDirectToBBase=False",
                "bDirectToABase=False"),
            actual);
    }

    [Fact]
    public async Task ConcurrentProgramsSharingSyntax_KeepSemanticStateIsolated()
    {
        const int rounds = 12;
        const string expected =
            "a=none;b=2322;aAmbient=string;bAmbient=number;aDeclaringOwn=True;bDeclaringOwn=True;aInherits=True;bInherits=True;crossAToB=False;crossBToA=False";
        var actual = new string[rounds];

        for (var round = 0; round < rounds; round++)
        {
            var root = Path.Combine(
                Path.GetTempPath(),
                "typescriptcs-semantic-isolation-probe",
                $"concurrent-{round}");
            var sharedPath = Path.Combine(root, "shared.ts");
            var shared = ParseSource(SharedProgramSource, sharedPath);
            var programA = CreateFullProgram(shared, root, "a-companion.d.ts", "type Target = string;\n");
            var programB = CreateFullProgram(shared, root, "b-companion.d.ts", "type Target = number;\n");

            using var barrier = new Barrier(2);
            var taskA = Task.Run(() => BindAndCheck(programA, barrier));
            var taskB = Task.Run(() => BindAndCheck(programB, barrier));
            var ambientTypes = await Task.WhenAll(taskA, taskB);

            var baseA = GetClass(programA, "Base");
            var leafA = GetClass(programA, "Leaf");
            var directLeafA = GetClass(programA, "DirectLeaf");
            var baseTypeA = Assert.IsType<ObjectType>(baseA.Type);
            var markerA = Assert.Single(baseTypeA.Properties, static property => property.Name == "marker");

            var baseB = GetClass(programB, "Base");
            var leafB = GetClass(programB, "Leaf");
            var directLeafB = GetClass(programB, "DirectLeaf");
            var baseTypeB = Assert.IsType<ObjectType>(baseB.Type);
            var markerB = Assert.Single(baseTypeB.Properties, static property => property.Name == "marker");

            actual[round] = string.Join(
                ';',
                $"a={FormatCodes(programA.SharedModule.Diagnostics)}",
                $"b={FormatCodes(programB.SharedModule.Diagnostics)}",
                $"aAmbient={ambientTypes[0]}",
                $"bAmbient={ambientTypes[1]}",
                $"aDeclaringOwn={ReferenceEquals(TypeRelations.GetDeclaringClassSymbol(baseTypeA, markerA), baseA)}",
                $"bDeclaringOwn={ReferenceEquals(TypeRelations.GetDeclaringClassSymbol(baseTypeB, markerB), baseB)}",
                $"aInherits={TypeRelations.IsClassDerivedFrom(leafA, baseA)}",
                $"bInherits={TypeRelations.IsClassDerivedFrom(leafB, baseB)}",
                $"crossAToB={TypeRelations.IsClassDerivedFrom(directLeafA, baseB)}",
                $"crossBToA={TypeRelations.IsClassDerivedFrom(directLeafB, baseA)}");
        }

        var observed = string.Join(
            " | ",
            actual.Distinct(StringComparer.Ordinal).OrderBy(static line => line, StringComparer.Ordinal));
        Assert.True(
            actual.All(line => string.Equals(line, expected, StringComparison.Ordinal)),
            $"Expected all {rounds} rounds:{Environment.NewLine}{expected}{Environment.NewLine}Observed:{Environment.NewLine}{observed}");
    }

    [Fact]
    public void OldSnapshotLeaseAndResultRemainIsolatedWhenSecondProgramSharesSyntax()
    {
        using var project = TemporaryProject.Create(
            """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "strict": true,
                "noEmit": true,
                "skipLibCheck": true,
                "types": []
              },
              "files": ["globals.d.ts", "main.ts"]
            }
            """,
            ("globals.d.ts", "type Target = string;\n"),
            ("main.ts", SharedProgramSource));

        using var snapshot = ProjectSnapshot.Create(project.Directory);
        using var lease = snapshot.AcquireLease();
        snapshot.Dispose();
        Assert.True(snapshot.IsDisposeRequested);
        Assert.False(snapshot.IsDisposed);

        var baselineResult = lease.Snapshot.CompileSnapshot(emit: false);
        Assert.Empty(baselineResult.Diagnostics);
        var baselineDiagnostics = DiagnosticSignature(baselineResult.Diagnostics);
        var oldFile = Assert.Single(
            baselineResult.Files,
            static file => file.Source.FilePath.EndsWith("main.ts", StringComparison.OrdinalIgnoreCase));

        var oldBase = Assert.IsType<ClassSymbol>(oldFile.Semantics.Types["Base"]);
        var oldMid = Assert.IsType<ClassSymbol>(oldFile.Semantics.Types["Mid"]);
        var oldLeaf = Assert.IsType<ClassSymbol>(oldFile.Semantics.Types["Leaf"]);
        var oldDirectLeaf = Assert.IsType<ClassSymbol>(oldFile.Semantics.Types["DirectLeaf"]);
        MaterializeClasses(oldBase, oldMid, oldLeaf, oldDirectLeaf);
        var oldBaseType = Assert.IsType<ObjectType>(oldBase.Type);
        var oldMarker = Assert.Single(oldBaseType.Properties, static property => property.Name == "marker");
        var oldResolver = oldBase.Resolver;
        var ambientTargetType = FindAmbientModuleVariableType(oldFile.Syntax);
        var oldTarget = DisplayName(oldResolver.ResolveType(ambientTargetType));
        var beforeInheritance = TypeRelations.IsClassDerivedFrom(oldLeaf, oldBase);

        var sharedForSecondProgram = new ParsedSource(oldFile.Source, oldFile.Syntax);
        var second = CreateFullProgram(
            sharedForSecondProgram,
            Path.GetDirectoryName(oldFile.Source.FilePath)!,
            "second-globals.d.ts",
            "type Target = number;\n");
        second.Bind();
        _ = second.CheckShared();
        var secondTarget = second.CheckAmbientValueType();

        var secondBase = GetClass(second, "Base");
        var secondBaseType = Assert.IsType<ObjectType>(secondBase.Type);
        var secondMarker = Assert.Single(secondBaseType.Properties, static property => property.Name == "marker");

        var oldTargetAfterSecond = DisplayName(oldResolver.ResolveType(ambientTargetType));
        var oldDeclaringClassAfterSecond = TypeRelations.GetDeclaringClassSymbol(oldBaseType, oldMarker);
        var recompiled = lease.Snapshot.CompileSnapshot(emit: false);
        var actual = new[]
        {
            $"beforeInheritance={beforeInheritance}",
            $"oldTargetBeforeSecond={oldTarget}",
            $"secondTarget={secondTarget}",
            $"oldResolverAfterSecond={oldTargetAfterSecond}",
            $"oldDeclaringClassIsOldBase={ReferenceEquals(oldDeclaringClassAfterSecond, oldBase)}",
            $"oldDeclaringClassIsSecondBase={ReferenceEquals(oldDeclaringClassAfterSecond, secondBase)}",
            $"oldInheritanceAfterSecond={TypeRelations.IsClassDerivedFrom(oldLeaf, oldBase)}",
            $"oldCrossProgramDirect={TypeRelations.IsClassDerivedFrom(oldDirectLeaf, secondBase)}",
            $"leaseRecompileMatchesBaseline={string.Equals(DiagnosticSignature(recompiled.Diagnostics), baselineDiagnostics, StringComparison.Ordinal)}",
            $"oldResultStillClean={!baselineResult.HasErrors}",
        };

        AssertProbe(
            string.Join(
                "; ",
                "beforeInheritance=True",
                "oldTargetBeforeSecond=string",
                "secondTarget=number",
                "oldResolverAfterSecond=string",
                "oldDeclaringClassIsOldBase=True",
                "oldDeclaringClassIsSecondBase=False",
                "oldInheritanceAfterSecond=True",
                "oldCrossProgramDirect=False",
                "leaseRecompileMatchesBaseline=True",
                "oldResultStillClean=True"),
            actual);

        Assert.False(snapshot.IsDisposed);
        lease.Dispose();
        Assert.True(snapshot.IsDisposed);
    }

    private static ParsedSource ParseSource(string text, string filePath)
    {
        var diagnostics = new DiagnosticBag();
        var source = SourceText.FromString(text, filePath);
        var syntax = Parser.ParseSourceFile(source, diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        return new ParsedSource(source, syntax);
    }

    private static ResolverProgram CreateResolverProgram(ParsedSource shared, TsType targetType)
    {
        var diagnostics = new DiagnosticBag();
        var types = new Dictionary<string, TypeSymbol>(StringComparer.Ordinal)
        {
            ["Target"] = new FixedTypeSymbol("Target", targetType),
        };
        var resolver = new TypeResolver(
            shared.Source,
            diagnostics,
            types,
            new Dictionary<string, ValueSymbol>(StringComparer.Ordinal))
        {
            RouteDiagnosticsBySource = true,
        };
        return new ResolverProgram(resolver, diagnostics);
    }

    private static ResolverProgram CreateEmptyResolverProgram(ParsedSource shared)
    {
        var diagnostics = new DiagnosticBag();
        var resolver = new TypeResolver(
            shared.Source,
            diagnostics,
            new Dictionary<string, TypeSymbol>(StringComparer.Ordinal),
            new Dictionary<string, ValueSymbol>(StringComparer.Ordinal));
        return new ResolverProgram(resolver, diagnostics);
    }

    private static TypeReferenceSyntax FindTypedVariableType(SourceFileSyntax syntax)
    {
        var statement = Assert.IsType<VariableStatementSyntax>(Assert.Single(syntax.Statements));
        var declaration = Assert.Single(statement.DeclarationList.Declarations);
        return Assert.IsType<TypeReferenceSyntax>(declaration.Type);
    }

    private static TypeReferenceSyntax FindAmbientModuleVariableType(SourceFileSyntax syntax)
    {
        var module = Assert.IsType<ModuleDeclarationSyntax>(
            Assert.Single(
                syntax.Statements,
                static statement => statement is ModuleDeclarationSyntax
                {
                    Name: LiteralExpressionSyntax { CookedValue: "probe" },
                }));
        var block = Assert.IsType<ModuleBlockSyntax>(module.ModuleBlock);
        var variable = Assert.IsType<VariableStatementSyntax>(block.Statements[0]);
        var declaration = Assert.Single(variable.DeclarationList.Declarations);
        return Assert.IsType<TypeReferenceSyntax>(declaration.Type);
    }

    private static ClassSymbol CreateClass(SourceFileSyntax syntax, string name, TypeResolver resolver)
    {
        var declaration = Assert.IsType<ClassDeclarationSyntax>(
            Assert.Single(
                syntax.Statements,
                statement => statement is ClassDeclarationSyntax candidate && candidate.Name?.Value == name));
        return new ClassSymbol(name, declaration, resolver);
    }

    private static void MaterializeClasses(params ClassSymbol[] symbols)
    {
        foreach (var symbol in symbols)
        {
            _ = symbol.Type;
        }
    }

    private static FullProgram CreateFullProgram(
        ParsedSource shared,
        string directory,
        string companionFileName,
        string companionText)
    {
        var companionPath = Path.Combine(directory, companionFileName);
        var companion = ParseSource(companionText, companionPath);
        var options = new CompilerOptions
        {
            Target = "es2022",
            Module = "esnext",
            ModuleResolution = "bundler",
            Strict = true,
            NoLib = true,
            NoEmit = true,
            SkipLibCheck = true,
        };
        var sharedModule = new SourceModule(
            shared.Source.FilePath,
            shared.Source,
            shared.Syntax,
            new DiagnosticBag());
        var companionModule = new SourceModule(
            companionPath,
            companion.Source,
            companion.Syntax,
            new DiagnosticBag());
        var context = new ModuleLinkContext([sharedModule, companionModule], options);
        var libraries = new BundledLibraryLoader(options);
        return new FullProgram(sharedModule, companionModule, context, libraries);
    }

    private static string BindAndCheck(FullProgram program, Barrier barrier)
    {
        try
        {
            program.Bind();
        }
        catch
        {
            barrier.RemoveParticipant();
            throw;
        }

        barrier.SignalAndWait();
        _ = program.CheckShared();
        MaterializeClasses(
            GetClass(program, "Base"),
            GetClass(program, "Mid"),
            GetClass(program, "Leaf"),
            GetClass(program, "DirectLeaf"));
        return program.CheckAmbientValueType();
    }

    private static ClassSymbol GetClass(FullProgram program, string name) =>
        Assert.IsType<ClassSymbol>(program.SharedModule.Types[name]);

    private static string DisplayName(TsType type) => TypeRelations.Materialize(type).DisplayName;

    private static void AssertProbe(string expected, IEnumerable<string> actual)
    {
        var observed = string.Join("; ", actual);
        Assert.True(
            string.Equals(expected, observed, StringComparison.Ordinal),
            $"Expected: {expected}{Environment.NewLine}Actual:   {observed}");
    }

    private static string FormatCodes(DiagnosticBag diagnostics) => diagnostics.Diagnostics.Count == 0
        ? "none"
        : string.Join(
            ',',
            diagnostics.Diagnostics.Select(static diagnostic => diagnostic.Code).OrderBy(static code => code));

    private static string DiagnosticSignature(IEnumerable<Diagnostic> diagnostics) =>
        string.Join(
            '|',
            diagnostics
                .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
                .ThenBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Code)
                .Select(static diagnostic =>
                    $"{Path.GetFileName(diagnostic.FilePath)}:{diagnostic.Span.Start}:{diagnostic.Code}:{diagnostic.Message}"));

    private readonly record struct ParsedSource(SourceText Source, SourceFileSyntax Syntax);

    private sealed record ResolverProgram(TypeResolver Resolver, DiagnosticBag Diagnostics);

    private sealed class FixedTypeSymbol(string name, TsType type) : TypeSymbol(name, default)
    {
        public override TsType Type { get; } = type;
    }

    private sealed class FullProgram(
        SourceModule sharedModule,
        SourceModule companionModule,
        ModuleLinkContext context,
        BundledLibraryLoader libraries)
    {
        public SourceModule SharedModule { get; } = sharedModule;

        public SourceModule CompanionModule { get; } = companionModule;

        public ModuleLinkContext Context { get; } = context;

        public BundledLibraryLoader Libraries { get; } = libraries;

        public void Bind() => Context.BindModules(Libraries);

        public SemanticModel CheckShared() => SharedModule.Checker!.Check();

        public string CheckAmbientValueType()
        {
            var ambientModule = Assert.IsType<SourceModule>(Context.GetAmbientModule("probe"));
            _ = ambientModule.Checker!.Check();
            return DisplayName(ambientModule.Values["ambientValue"].Type);
        }
    }

    private sealed class TemporaryProject(string directory) : IDisposable
    {
        public string Directory { get; } = directory;

        public static TemporaryProject Create(string config, params (string Path, string Content)[] files)
        {
            var directory = Path.Combine(
                Path.GetTempPath(),
                "typescriptcs-semantic-isolation-probe",
                Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var (relativePath, content) in files)
            {
                var fullPath = Path.Combine(directory, relativePath);
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllText(fullPath, content);
            }

            return new TemporaryProject(directory);
        }

        public void Dispose()
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
    }
}
