using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class SemanticProgramContextTests
{
    private const string ProtectedInheritanceSource = """
        class Root {
          protected p = 1;
        }
        class Middle extends Root {
        }
        class Derived extends Middle {
          protected p = 2;
        }
        declare const derived: Derived;
        const rootFromDerived: Root = derived;
        """;

    private const string StrictFunctionSource = """
        declare const narrow: (value: "literal") => void;
        const wide: (value: string) => void = narrow;
        """;

    [Fact]
    public void DeclarationTypeResolverRegistrationIsLocalToItsProgramContext()
    {
        var source = SourceText.FromString("declare let value: Local;\n", "shared.ts");
        var parseDiagnostics = new DiagnosticBag();
        var syntax = Parser.ParseSourceFile(source, parseDiagnostics);
        Assert.Empty(parseDiagnostics.Diagnostics);
        var statement = Assert.IsType<VariableStatementSyntax>(syntax.Statements[0]);
        var declarationType = Assert.IsType<TypeReferenceSyntax>(
            statement.DeclarationList.Declarations[0].Type);

        var resolverA = CreateResolver(source, PrimitiveType.String);
        var resolverB = CreateResolver(source, PrimitiveType.Number);
        resolverA.RouteDiagnosticsBySource = true;
        resolverB.RegisterDeclarationTypeResolver(declarationType);

        Assert.Null(SemanticProgramContext.Current);
        Assert.Equal("string", resolverA.ResolveType(declarationType).DisplayName);
        Assert.Null(SemanticProgramContext.Current);
        Assert.Equal("number", resolverB.ResolveType(declarationType).DisplayName);
        Assert.Null(SemanticProgramContext.Current);
    }

    [Fact]
    public void StandaloneCheckersOwnIndependentProgramContexts()
    {
        var syntax = ParseShared(ProtectedInheritanceSource, out _);
        var checkerA = new Checker(syntax, new DiagnosticBag());
        var checkerB = new Checker(syntax, new DiagnosticBag());

        Assert.NotSame(checkerA.ProgramContext, checkerB.ProgramContext);
        Assert.Same(checkerA.ProgramContext, checkerA.Resolver.ProgramContext);
        Assert.Same(checkerB.ProgramContext, checkerB.Resolver.ProgramContext);
        Assert.Null(SemanticProgramContext.Current);

        _ = checkerA.Check();
        Assert.Null(SemanticProgramContext.Current);
        _ = checkerB.Check();
        Assert.Null(SemanticProgramContext.Current);
    }

    [Fact]
    public void ModuleProgramAndLibraryLoaderCheckersShareOneContext()
    {
        var syntax = ParseShared(ProtectedInheritanceSource, out var source);
        var options = new CompilerOptions
        {
            Strict = true,
            SkipLibCheck = true,
            NoLib = true,
            NoEmit = true,
        };
        var module = CreateModule(source, syntax);
        var context = new ModuleLinkContext([module], options);
        var libraries = new BundledLibraryLoader(options);

        context.BindModules(libraries);

        Assert.Null(SemanticProgramContext.Current);
        Assert.Same(context.ProgramContext, libraries.ProgramContext);
        Assert.Same(context.ProgramContext, module.Checker!.ProgramContext);
        Assert.Same(context.ProgramContext, module.Checker.Resolver.ProgramContext);
    }

    [Fact]
    public void SharedSyntaxProgramsKeepClassTablesAndDerivationIsolated()
    {
        var syntax = ParseShared(ProtectedInheritanceSource, out var source);
        var options = new CompilerOptions
        {
            Strict = true,
            SkipLibCheck = true,
            NoLib = true,
            NoEmit = true,
        };
        var moduleA = CreateModule(source, syntax);
        var moduleB = CreateModule(source, syntax);
        var contextA = new ModuleLinkContext([moduleA], options);
        var contextB = new ModuleLinkContext([moduleB], options);
        contextB.BindModules(libraries: null);
        contextA.BindModules(libraries: null);

        // Keep the first program's semantic result alive while the second program checks.
        var modelB = moduleB.Checker.Check();
        var modelA = moduleA.Checker.Check();

        Assert.Empty(moduleB.Diagnostics.Diagnostics);
        Assert.Empty(moduleA.Diagnostics.Diagnostics);

        var rootA = Assert.IsType<ClassSymbol>(modelA.Types["Root"]);
        var middleA = Assert.IsType<ClassSymbol>(modelA.Types["Middle"]);
        var derivedA = Assert.IsType<ClassSymbol>(modelA.Types["Derived"]);
        var rootB = Assert.IsType<ClassSymbol>(modelB.Types["Root"]);
        var middleB = Assert.IsType<ClassSymbol>(modelB.Types["Middle"]);
        var derivedB = Assert.IsType<ClassSymbol>(modelB.Types["Derived"]);

        Assert.NotSame(rootA, rootB);
        Assert.True(TypeRelations.IsClassDerivedFrom(middleA, rootA));
        Assert.True(TypeRelations.IsClassDerivedFrom(derivedA, rootA));
        Assert.True(TypeRelations.IsClassDerivedFrom(middleB, rootB));
        Assert.True(TypeRelations.IsClassDerivedFrom(derivedB, rootB));

        var rootTypeA = Assert.IsType<ObjectType>(rootA.Type);
        var rootTypeB = Assert.IsType<ObjectType>(rootB.Type);
        var propertyA = Assert.Single(rootTypeA.Properties, static property => property.Name == "p");
        var propertyB = Assert.Single(rootTypeB.Properties, static property => property.Name == "p");
        Assert.Same(rootA, TypeRelations.GetDeclaringClassSymbol(rootTypeA, propertyA));
        Assert.Same(rootB, TypeRelations.GetDeclaringClassSymbol(rootTypeB, propertyB));
    }

    [Fact]
    public void CrossProgramClassDerivationFailsClosedBeforeClassRegistration()
    {
        const string sourceText = """
            class Base {
            }
            class DirectLeaf extends Base {
            }
            """;
        var syntax = ParseShared(sourceText, out var source);
        var resolverA = CreateEmptyResolver(source);
        var resolverB = CreateEmptyResolver(source);
        var directLeafDeclaration = Assert.IsType<ClassDeclarationSyntax>(
            Assert.Single(
                syntax.Statements,
                static statement => statement is ClassDeclarationSyntax { Name.Value: "DirectLeaf" }));
        var baseDeclaration = Assert.IsType<ClassDeclarationSyntax>(
            Assert.Single(
                syntax.Statements,
                static statement => statement is ClassDeclarationSyntax { Name.Value: "Base" }));
        var directLeafA = new ClassSymbol("DirectLeaf", directLeafDeclaration, resolverA);
        var baseB = new ClassSymbol("Base", baseDeclaration, resolverB);

        Assert.False(TypeRelations.IsClassDerivedFrom(directLeafA, baseB));
        Assert.False(TypeRelations.IsClassDerivedFrom(baseB, directLeafA));
    }

    [Fact]
    public void DirectCheckersSharingSyntaxKeepOldProgramClassIdentity()
    {
        var syntax = ParseShared(ProtectedInheritanceSource, out _);
        var diagnosticsB = new DiagnosticBag();
        var diagnosticsA = new DiagnosticBag();
        var checkerB = new Checker(syntax, diagnosticsB);
        var checkerA = new Checker(syntax, diagnosticsA);

        var modelB = checkerB.Check();
        var modelA = checkerA.Check();

        Assert.Empty(diagnosticsB.Diagnostics);
        Assert.Empty(diagnosticsA.Diagnostics);

        var rootA = Assert.IsType<ClassSymbol>(modelA.Types["Root"]);
        var derivedA = Assert.IsType<ClassSymbol>(modelA.Types["Derived"]);
        var rootB = Assert.IsType<ClassSymbol>(modelB.Types["Root"]);
        var derivedB = Assert.IsType<ClassSymbol>(modelB.Types["Derived"]);

        Assert.True(TypeRelations.IsClassDerivedFrom(derivedA, rootA));
        Assert.True(TypeRelations.IsClassDerivedFrom(derivedB, rootB));
        var rootTypeA = Assert.IsType<ObjectType>(rootA.Type);
        var rootTypeB = Assert.IsType<ObjectType>(rootB.Type);
        var propertyA = Assert.Single(rootTypeA.Properties, static property => property.Name == "p");
        var propertyB = Assert.Single(rootTypeB.Properties, static property => property.Name == "p");
        Assert.Same(rootA, TypeRelations.GetDeclaringClassSymbol(rootTypeA, propertyA));
        Assert.Same(rootB, TypeRelations.GetDeclaringClassSymbol(rootTypeB, propertyB));
    }

    [Fact]
    public void SharedSyntaxCheckersStayIsolatedWhenCheckedInParallel()
    {
        var syntax = ParseShared(ProtectedInheritanceSource, out _);
        const int count = 8;
        var checkers = new Checker[count];
        var diagnostics = new DiagnosticBag[count];
        for (var index = 0; index < count; index++)
        {
            diagnostics[index] = new DiagnosticBag();
            checkers[index] = new Checker(syntax, diagnostics[index]);
        }

        var models = new SemanticModel[count];
        Parallel.For(0, count, index => models[index] = checkers[index].Check());

        for (var index = 0; index < count; index++)
        {
            Assert.Empty(diagnostics[index].Diagnostics);
            var root = Assert.IsType<ClassSymbol>(models[index].Types["Root"]);
            var derived = Assert.IsType<ClassSymbol>(models[index].Types["Derived"]);
            Assert.True(TypeRelations.IsClassDerivedFrom(derived, root));
            var rootType = Assert.IsType<ObjectType>(root.Type);
            var property = Assert.Single(rootType.Properties, static property => property.Name == "p");
            Assert.Same(root, TypeRelations.GetDeclaringClassSymbol(rootType, property));
        }
    }

    [Fact]
    public void SharedSyntaxProgramsKeepStrictFunctionTypesOptionsIsolated()
    {
        var syntax = ParseShared(StrictFunctionSource, out var source);
        var looseOptions = new CompilerOptions
        {
            Strict = false,
            SkipLibCheck = true,
            NoLib = true,
            NoEmit = true,
        };
        var strictOptions = new CompilerOptions
        {
            Strict = true,
            SkipLibCheck = true,
            NoLib = true,
            NoEmit = true,
        };
        var looseModule = CreateModule(source, syntax);
        var strictModule = CreateModule(source, syntax);
        var looseContext = new ModuleLinkContext([looseModule], looseOptions);
        var strictContext = new ModuleLinkContext([strictModule], strictOptions);
        looseContext.BindModules(libraries: null);
        strictContext.BindModules(libraries: null);

        Parallel.Invoke(
            () => looseModule.Checker.Check(),
            () => strictModule.Checker.Check());

        Assert.Empty(looseModule.Diagnostics.Diagnostics);
        var diagnostic = Assert.Single(strictModule.Diagnostics.Diagnostics);
        Assert.Equal(2322, diagnostic.Code);
    }

    private static SourceFileSyntax ParseShared(string text, out SourceText source)
    {
        source = SourceText.FromString(text, "shared.ts");
        var diagnostics = new DiagnosticBag();
        var syntax = Parser.ParseSourceFile(source, diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        return syntax;
    }

    private static SourceModule CreateModule(SourceText source, SourceFileSyntax syntax) =>
        new("shared.ts", source, syntax, new DiagnosticBag())
        {
            ImpliedNodeFormat = ModuleFormat.EsModule,
        };

    private static TypeResolver CreateResolver(SourceText source, TsType localType) =>
        new(
            source,
            new DiagnosticBag(),
            new Dictionary<string, TypeSymbol>(StringComparer.Ordinal)
            {
                ["Local"] = new FixedTypeSymbol("Local", localType),
            },
            new Dictionary<string, ValueSymbol>(StringComparer.Ordinal));

    private static TypeResolver CreateEmptyResolver(SourceText source) =>
        new(
            source,
            new DiagnosticBag(),
            new Dictionary<string, TypeSymbol>(StringComparer.Ordinal),
            new Dictionary<string, ValueSymbol>(StringComparer.Ordinal));

    private sealed class FixedTypeSymbol(string name, TsType type) : TypeSymbol(name, default)
    {
        public override TsType Type { get; } = type;
    }
}
