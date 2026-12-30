using System.Runtime.CompilerServices;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

[Collection("SerializedStress")]
public sealed class SemanticProgramContextRetentionTests
{
    private const int RetiredGenerationCount = 24;

    private const string SharedSource = """
        class Base {
          protected marker: number = 1;
        }

        class Leaf extends Base {
          protected marker: number = 2;
        }

        declare const sharedValue: Target;
        """;

    [Fact]
    public void RetainedSharedSyntaxReleasesOldProgramsWhileActiveQueriesRemainValid()
    {
        var source = SourceText.FromString(SharedSource, "shared.ts");
        var parseDiagnostics = new DiagnosticBag();
        var syntax = Parser.ParseSourceFile(source, parseDiagnostics);
        Assert.Empty(parseDiagnostics.Diagnostics);

        var retired = new List<WeakReference>();
        for (var generation = 0; generation < RetiredGenerationCount; generation++)
        {
            retired.AddRange(CreateAndRetireGeneration(source, syntax, generation));
        }

        var active = CreateProgram(source, syntax, RetiredGenerationCount);
        Assert.True(
            CollectAll(retired.ToArray()),
            $"Retired semantic program graphs remained alive: {CountAlive(retired)}/" +
            $"{retired.Count} references. Shared syntax: {syntax.GetType().Name}.");

        var sharedValueType = FindSharedValueType(syntax);
        var resolved = active.SharedModule.Checker!.Resolver.ResolveType(sharedValueType);
        Assert.Equal("string", TypeRelations.Materialize(resolved).DisplayName);

        var baseSymbol = Assert.IsType<ClassSymbol>(active.SharedModule.Types["Base"]);
        var leafSymbol = Assert.IsType<ClassSymbol>(active.SharedModule.Types["Leaf"]);
        Assert.True(TypeRelations.IsClassDerivedFrom(leafSymbol, baseSymbol));
        var baseType = Assert.IsType<ObjectType>(baseSymbol.Type);
        var property = Assert.Single(baseType.Properties, static candidate => candidate.Name == "marker");
        Assert.Same(baseSymbol, TypeRelations.GetDeclaringClassSymbol(baseType, property));

        GC.KeepAlive(source);
        GC.KeepAlive(syntax);
        GC.KeepAlive(active);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] CreateAndRetireGeneration(
        SourceText sharedSource,
        SourceFileSyntax sharedSyntax,
        int generation)
    {
        var program = CreateProgram(sharedSource, sharedSyntax, generation);
        return
        [
            new WeakReference(program.Context),
            new WeakReference(program.Context.ProgramContext),
            new WeakReference(program.SharedModule),
            new WeakReference(program.SharedModule.Checker!),
            new WeakReference(program.SharedModule.Checker!.Resolver),
            new WeakReference(program.SharedModule.Diagnostics),
            new WeakReference(program.CompanionModule),
            new WeakReference(program.CompanionModule.Checker!),
            new WeakReference(program.CompanionModule.Diagnostics),
        ];
    }

    private static Program CreateProgram(
        SourceText sharedSource,
        SourceFileSyntax sharedSyntax,
        int generation)
    {
        var companionSource = SourceText.FromString(
            "type Target = string;\n",
            $"companion-{generation}.d.ts");
        var companionDiagnostics = new DiagnosticBag();
        var companionSyntax = Parser.ParseSourceFile(companionSource, companionDiagnostics);
        Assert.Empty(companionDiagnostics.Diagnostics);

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
            sharedSource.FilePath,
            sharedSource,
            sharedSyntax,
            new DiagnosticBag());
        var companionModule = new SourceModule(
            companionSource.FilePath,
            companionSource,
            companionSyntax,
            new DiagnosticBag());
        var context = new ModuleLinkContext([sharedModule, companionModule], options);
        var libraries = new BundledLibraryLoader(options);
        context.BindModules(libraries);

        _ = sharedModule.Checker!.Check();
        _ = companionModule.Checker!.Check();
        Assert.Empty(sharedModule.Diagnostics.Diagnostics);
        Assert.Empty(companionModule.Diagnostics.Diagnostics);

        var sharedValueType = FindSharedValueType(sharedSyntax);
        Assert.True(
            context.ProgramContext.TryGetDeclarationTypeResolver(sharedValueType, out var registeredResolver));
        Assert.Same(sharedModule.Checker.Resolver, registeredResolver);

        var baseSymbol = Assert.IsType<ClassSymbol>(sharedModule.Types["Base"]);
        _ = baseSymbol.Type;
        var member = Assert.Single(baseSymbol.Declaration.Members);
        Assert.True(context.ProgramContext.TryGetDeclaringClass(member, out var declaringClass));
        Assert.Same(baseSymbol, declaringClass);
        Assert.Null(SemanticProgramContext.Current);

        return new Program(sharedModule, companionModule, context);
    }

    private static TypeReferenceSyntax FindSharedValueType(SourceFileSyntax syntax)
    {
        var statement = Assert.Single(
            syntax.Statements,
            static candidate => candidate is VariableStatementSyntax);
        var declaration = Assert.Single(
            Assert.IsType<VariableStatementSyntax>(statement).DeclarationList.Declarations);
        return Assert.IsType<TypeReferenceSyntax>(declaration.Type);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CollectAll(WeakReference[] references)
    {
        for (var attempt = 0; attempt < 12; attempt++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            if (references.All(static reference => !reference.IsAlive))
            {
                return true;
            }
        }

        return references.All(static reference => !reference.IsAlive);
    }

    private static int CountAlive(IEnumerable<WeakReference> references) =>
        references.Count(static reference => reference.IsAlive);

    private sealed record Program(
        SourceModule SharedModule,
        SourceModule CompanionModule,
        ModuleLinkContext Context);
}
