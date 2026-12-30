using System.Reflection;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Semantic;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class ProjectAnalysisCoreQueryTests
{
    private const string ModelSource = """
        export interface User { id: number; }
        export const userCount: number = 2;
        export function loadUser(user: User): User { return user; }
        """;

    private const string MainSource = """
        import { User, userCount, loadUser } from "./model";
        /*😀*/ const current: User = loadUser({ id: userCount });
        current;
        loadUser;
        user
        function hidden() {
            const localOnly = 1;
            lo
        }
        """;

    [Fact]
    public async Task DefinitionReferencesAndRenameUseCanonicalCrossFileSymbolsAndUtf16Ranges()
    {
        using var workspace = CreateWorkspace("core-def-ref-rename", ModelSource, MainSource);
        var modelPath = workspace.PathOf("src/model.ts");
        var mainPath = workspace.PathOf("src/main.ts");
        var originalModel = File.ReadAllText(modelPath);
        var originalMain = File.ReadAllText(mainPath);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var countUse = PositionOf(MainSource, "userCount", occurrence: 1);
        var definition = await lease.DefinitionAsync(
            new DefinitionRequest(mainPath, countUse.Line, countUse.Character + 2));
        var countDeclaration = PositionOf(ModelSource, "userCount");
        var countLocation = Assert.Single(definition.Locations);
        Assert.Empty(definition.Gaps);
        Assert.Equal(Path.GetFullPath(modelPath), countLocation.FilePath);
        Assert.Equal(
            new QueryRange(countDeclaration.Line, countDeclaration.Character, countDeclaration.Line, countDeclaration.Character + 9),
            countLocation.Range);

        var referencesWithoutDeclaration = await lease.ReferencesAsync(
            new ReferencesRequest(mainPath, countUse.Line, countUse.Character, IncludeDeclaration: false));
        Assert.Empty(referencesWithoutDeclaration.Gaps);
        Assert.Equal(2, referencesWithoutDeclaration.Locations.Count);
        Assert.All(
            referencesWithoutDeclaration.Locations,
            location => Assert.Equal(Path.GetFullPath(mainPath), location.FilePath));

        var referencesWithDeclaration = await lease.ReferencesAsync(
            new ReferencesRequest(mainPath, countUse.Line, countUse.Character, IncludeDeclaration: true));
        Assert.Equal(3, referencesWithDeclaration.Locations.Count);
        Assert.Contains(
            referencesWithDeclaration.Locations,
            location => location.FilePath == Path.GetFullPath(modelPath) &&
                        location.Range == RangeOf(ModelSource, "userCount"));

        var functionUse = PositionOf(MainSource, "loadUser", occurrence: 1);
        var functionDefinition = await lease.DefinitionAsync(
            new DefinitionRequest(mainPath, functionUse.Line, functionUse.Character + 1));
        Assert.Equal(Path.GetFullPath(modelPath), Assert.Single(functionDefinition.Locations).FilePath);
        Assert.Equal(RangeOf(ModelSource, "loadUser"), functionDefinition.Locations[0].Range);
        var functionReferences = await lease.ReferencesAsync(
            new ReferencesRequest(mainPath, functionUse.Line, functionUse.Character + 1, IncludeDeclaration: true));
        Assert.Equal(4, functionReferences.Locations.Count);
        Assert.Equal(
            3,
            functionReferences.Locations.Count(location => location.FilePath == Path.GetFullPath(mainPath)));

        var rename = await lease.RenameAsync(
            new RenameRequest(mainPath, countUse.Line, countUse.Character + 1, "totalUsers"));
        Assert.Empty(rename.Gaps);
        Assert.Equal(3, rename.Edits.Count);
        Assert.All(rename.Edits, edit => Assert.Equal("totalUsers", edit.NewText));
        Assert.Contains(rename.Edits, edit => edit.FilePath == Path.GetFullPath(modelPath) && edit.Range == RangeOf(ModelSource, "userCount"));
        Assert.Equal(2, rename.Edits.Count(edit => edit.FilePath == Path.GetFullPath(mainPath)));
        Assert.Equal(originalModel, File.ReadAllText(modelPath));
        Assert.Equal(originalMain, File.ReadAllText(mainPath));

        var badName = await lease.RenameAsync(
            new RenameRequest(mainPath, countUse.Line, countUse.Character, "not valid"));
        Assert.Empty(badName.Edits);
        Assert.Contains(badName.Gaps, gap => gap.Kind == QueryGapKind.InvalidNewName);
        var keywordName = await lease.RenameAsync(
            new RenameRequest(mainPath, countUse.Line, countUse.Character, "class"));
        Assert.Empty(keywordName.Edits);
        Assert.Contains(keywordName.Gaps, gap => gap.Kind == QueryGapKind.InvalidNewName);
        Assert.True(analysis.GetDiagnostics().GapCount > 0);
    }

    [Fact]
    public async Task TypeDefinitionResolvesRecordedClassInterfaceAndTypeReferenceTargets()
    {
        using var workspace = CreateWorkspace("core-type-definition", ModelSource, MainSource);
        var modelPath = workspace.PathOf("src/model.ts");
        var mainPath = workspace.PathOf("src/main.ts");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var currentUse = PositionOf(MainSource, "current", occurrence: 1);
        var fromValue = await lease.TypeDefinitionAsync(
            new TypeDefinitionRequest(mainPath, currentUse.Line, currentUse.Character + 1));
        Assert.Empty(fromValue.Gaps);
        var userDeclaration = Assert.Single(fromValue.Locations);
        Assert.Equal(Path.GetFullPath(modelPath), userDeclaration.FilePath);
        Assert.Equal(RangeOf(ModelSource, "User"), userDeclaration.Range);

        var userReference = PositionOf(MainSource, "User", occurrence: 2);
        var fromTypeReference = await lease.TypeDefinitionAsync(
            new TypeDefinitionRequest(mainPath, userReference.Line, userReference.Character + 1));
        Assert.Equal(userDeclaration, Assert.Single(fromTypeReference.Locations));

        var userReferences = await lease.ReferencesAsync(
            new ReferencesRequest(mainPath, userReference.Line, userReference.Character + 1, IncludeDeclaration: true));
        Assert.Empty(userReferences.Gaps);
        Assert.Equal(5, userReferences.Locations.Count);
        Assert.Equal(3, userReferences.Locations.Count(location => location.FilePath == Path.GetFullPath(modelPath)));

        var localName = PositionOf(MainSource, "localOnly");
        var localDefinition = await lease.DefinitionAsync(
            new DefinitionRequest(mainPath, localName.Line, localName.Character + 2));
        Assert.Equal(RangeOf(MainSource, "localOnly"), Assert.Single(localDefinition.Locations).Range);

        var functionUse = PositionOf(MainSource, "loadUser", occurrence: 1);
        var unsupportedTypeDefinition = await lease.TypeDefinitionAsync(
            new TypeDefinitionRequest(mainPath, functionUse.Line, functionUse.Character + 1));
        Assert.Empty(unsupportedTypeDefinition.Locations);
        Assert.Contains(
            unsupportedTypeDefinition.Gaps,
            gap => gap.Kind == QueryGapKind.TypeDefinitionUnavailable);

        var invalid = await lease.TypeDefinitionAsync(
            new TypeDefinitionRequest(mainPath, 999, 0));
        Assert.Empty(invalid.Locations);
        Assert.Contains(invalid.Gaps, gap => gap.Kind == QueryGapKind.InvalidPosition);
    }

    [Fact]
    public async Task ClassValueAndTypeOccurrencesShareOneCanonicalSymbolOrdinal()
    {
        const string source = """
            export class Widget { value = 1; }
            const instance: Widget = new Widget();
            instance;
            """;
        using var workspace = new TemporaryWorkspace("core-class-ordinal");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", source);
        var path = workspace.PathOf("src/main.ts");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var constructorUse = PositionOf(source, "Widget", occurrence: 2);
        var references = await lease.ReferencesAsync(
            new ReferencesRequest(path, constructorUse.Line, constructorUse.Character + 1, IncludeDeclaration: true));
        Assert.Empty(references.Gaps);
        Assert.Equal(3, references.Locations.Count);
        Assert.Equal(RangeOf(source, "Widget"), references.Locations[0].Range);

        var typeUse = PositionOf(source, "Widget", occurrence: 1);
        var definition = await lease.DefinitionAsync(
            new DefinitionRequest(path, typeUse.Line, typeUse.Character + 1));
        Assert.Equal(RangeOf(source, "Widget"), Assert.Single(definition.Locations).Range);

        var instanceUse = PositionOf(source, "instance", occurrence: 1);
        var typeDefinition = await lease.TypeDefinitionAsync(
            new TypeDefinitionRequest(path, instanceUse.Line, instanceUse.Character + 1));
        Assert.Equal(RangeOf(source, "Widget"), Assert.Single(typeDefinition.Locations).Range);

        var rename = await lease.RenameAsync(
            new RenameRequest(path, typeUse.Line, typeUse.Character + 1, "Control"));
        Assert.Empty(rename.Gaps);
        Assert.Equal(3, rename.Edits.Count);
        Assert.Equal(source, File.ReadAllText(path));
    }

    [Fact]
    public async Task AliasedImportUsesLocalIdentityForReferencesAndRenameButCanonicalDefinitionTarget()
    {
        using var workspace = new TemporaryWorkspace("core-import-alias");
        workspace.Write("tsconfig.json", CreateConfig("src/model.ts", "src/main.ts"));
        const string model = "export const shared: number = 1;\n";
        const string main = "import { shared as aliasedShared } from \"./model\";\naliasedShared;\n";
        workspace.Write("src/model.ts", model);
        workspace.Write("src/main.ts", main);
        var modelPath = workspace.PathOf("src/model.ts");
        var mainPath = workspace.PathOf("src/main.ts");
        var aliasUse = PositionOf(main, "aliasedShared", occurrence: 1);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var definition = await lease.DefinitionAsync(
            new DefinitionRequest(mainPath, aliasUse.Line, aliasUse.Character + 1));
        var target = Assert.Single(definition.Locations);
        Assert.Equal(Path.GetFullPath(modelPath), target.FilePath);
        Assert.Equal(RangeOf(model, "shared"), target.Range);

        var references = await lease.ReferencesAsync(
            new ReferencesRequest(mainPath, aliasUse.Line, aliasUse.Character + 1, IncludeDeclaration: true));
        Assert.Empty(references.Gaps);
        Assert.Collection(
            references.Locations,
            location => AssertLocation(location, mainPath, main, "aliasedShared", occurrence: 0),
            location => AssertLocation(location, mainPath, main, "aliasedShared", occurrence: 1));

        var rename = await lease.RenameAsync(
            new RenameRequest(mainPath, aliasUse.Line, aliasUse.Character + 1, "renamedAlias"));
        Assert.Empty(rename.Gaps);
        Assert.Equal(2, rename.Edits.Count);
        Assert.All(rename.Edits, edit => Assert.Equal(Path.GetFullPath(mainPath), edit.FilePath));
        Assert.Equal(model, File.ReadAllText(modelPath));
        Assert.Equal(main, File.ReadAllText(mainPath));
    }

    [Fact]
    public async Task MemberQueriesUseOwnerAndMemberOrdinalForDefinitionReferencesRenameAndCompletion()
    {
        const string source = """
            class Counter {
                count: number = 0;
                increment(step: number): number {
                    this.count += step;
                    return this.count;
                }
            }
            const counter = new Counter();
            counter.increment(2);
            const first = counter.count;
            const second = counter.count;
            """;
        using var workspace = new TemporaryWorkspace("core-member");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", source);
        var path = workspace.PathOf("src/main.ts");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var firstDot = PositionOf(source, ".count", occurrence: 0);
        var firstRead = firstDot with { Character = firstDot.Character + 1 };
        var declaration = PositionOf(source, "count", occurrence: 0);
        var definition = await lease.DefinitionAsync(
            new DefinitionRequest(path, firstRead.Line, firstRead.Character + 1));
        Assert.Equal(
            new QueryRange(declaration.Line, declaration.Character, declaration.Line, declaration.Character + 5),
            Assert.Single(definition.Locations).Range);

        var references = await lease.ReferencesAsync(
            new ReferencesRequest(path, firstRead.Line, firstRead.Character + 1, IncludeDeclaration: true));
        Assert.Empty(references.Gaps);
        Assert.Equal(5, references.Locations.Count);

        var rename = await lease.RenameAsync(
            new RenameRequest(path, firstRead.Line, firstRead.Character + 1, "total"));
        Assert.Empty(rename.Gaps);
        Assert.Equal(5, rename.Edits.Count);
        Assert.All(rename.Edits, edit => Assert.Equal("total", edit.NewText));
        Assert.Equal(source, File.ReadAllText(path));

        var completion = await lease.CompletionAsync(
            new CompletionRequest(path, firstRead.Line, firstRead.Character));
        Assert.Equal(new[] { "count", "increment" }, completion.Items.Select(static item => item.Label).ToArray());
        Assert.Equal(
            new[] { CompletionItemKind.Property, CompletionItemKind.Method },
            completion.Items.Select(static item => item.Kind).ToArray());
        Assert.Equal(new QueryRange(firstRead.Line, firstRead.Character, firstRead.Line, firstRead.Character + 5), completion.Items[0].Range);
    }

    [Fact]
    public async Task HoverCoversParameterDeclarationAndResolvedMemberAccessWithoutChangingCoreQueries()
    {
        const string source = """
            class Counter {
                count: number = 0;
            }
            class LabelBox {
                count: string = "";
            }
            function read(tally: Counter, input: string): string {
                const current = tally.count;
                const box = new LabelBox();
                const label = box.count;
                return input + current + label;
            }
            """;
        using var workspace = new TemporaryWorkspace("core-hover-gaps");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", source);
        var path = workspace.PathOf("src/main.ts");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var parameterDeclaration = PositionOf(source, "input", occurrence: 0);
        var parameterDeclarationHover = await lease.HoverAsync(
            new HoverRequest(path, parameterDeclaration.Line, parameterDeclaration.Character + 1));
        Assert.NotNull(parameterDeclarationHover);
        Assert.Equal(
            new HoverRange(
                parameterDeclaration.Line,
                parameterDeclaration.Character,
                parameterDeclaration.Line,
                parameterDeclaration.Character + "input".Length),
            parameterDeclarationHover.Range);
        Assert.Equal("input: string", parameterDeclarationHover.PlainText);

        var parameterUse = PositionOf(source, "input", occurrence: 1);
        var parameterUseHover = await lease.HoverAsync(
            new HoverRequest(path, parameterUse.Line, parameterUse.Character + 1));
        Assert.NotNull(parameterUseHover);
        Assert.Equal(
            new HoverRange(
                parameterUse.Line,
                parameterUse.Character,
                parameterUse.Line,
                parameterUse.Character + "input".Length),
            parameterUseHover.Range);
        Assert.Equal("input: string", parameterUseHover.PlainText);

        var currentDeclaration = PositionOf(source, "current");
        var currentHover = await lease.HoverAsync(
            new HoverRequest(path, currentDeclaration.Line, currentDeclaration.Character + 1));
        Assert.NotNull(currentHover);
        Assert.Equal("current: number", currentHover.PlainText);

        var counterCount = PositionOf(source, "count", occurrence: 2);
        var counterCountHover = await lease.HoverAsync(
            new HoverRequest(path, counterCount.Line, counterCount.Character + 1));
        Assert.NotNull(counterCountHover);
        Assert.Equal(
            new HoverRange(
                counterCount.Line,
                counterCount.Character,
                counterCount.Line,
                counterCount.Character + "count".Length),
            counterCountHover.Range);
        Assert.Equal("count: number", counterCountHover.PlainText);

        var boxCount = PositionOf(source, "count", occurrence: 3);
        var boxCountHover = await lease.HoverAsync(
            new HoverRequest(path, boxCount.Line, boxCount.Character + 1));
        Assert.NotNull(boxCountHover);
        Assert.Equal(
            new HoverRange(
                boxCount.Line,
                boxCount.Character,
                boxCount.Line,
                boxCount.Character + "count".Length),
            boxCountHover.Range);
        Assert.Equal("count: string", boxCountHover.PlainText);

        var definition = await lease.DefinitionAsync(
            new DefinitionRequest(path, counterCount.Line, counterCount.Character + 1));
        Assert.Empty(definition.Gaps);
        AssertLocation(Assert.Single(definition.Locations), path, source, "count", occurrence: 0);

        var references = await lease.ReferencesAsync(
            new ReferencesRequest(
                path,
                counterCount.Line,
                counterCount.Character + 1,
                IncludeDeclaration: true));
        Assert.Empty(references.Gaps);
        Assert.Collection(
            references.Locations,
            location => AssertLocation(location, path, source, "count", occurrence: 0),
            location => AssertLocation(location, path, source, "count", occurrence: 2));

        var rename = await lease.RenameAsync(
            new RenameRequest(path, counterCount.Line, counterCount.Character + 1, "totalCount"));
        Assert.Empty(rename.Gaps);
        Assert.Collection(
            rename.Edits,
            edit =>
            {
                Assert.Equal(Path.GetFullPath(path), edit.FilePath);
                Assert.Equal(RangeOf(source, "count", occurrence: 0), edit.Range);
                Assert.Equal("totalCount", edit.NewText);
            },
            edit =>
            {
                Assert.Equal(Path.GetFullPath(path), edit.FilePath);
                Assert.Equal(RangeOf(source, "count", occurrence: 2), edit.Range);
                Assert.Equal("totalCount", edit.NewText);
            });
        Assert.Equal(source, File.ReadAllText(path));

        var completion = await lease.CompletionAsync(
            new CompletionRequest(path, counterCount.Line, counterCount.Character));
        var item = Assert.Single(completion.Items);
        Assert.Equal("count", item.Label);
        Assert.Equal(CompletionItemKind.Property, item.Kind);
        Assert.Equal(
            new QueryRange(
                counterCount.Line,
                counterCount.Character,
                counterCount.Line,
                counterCount.Character + "count".Length),
            item.Range);
    }

    [Fact]
    public async Task ExportAliasKeepsPublicNameOutOfLocalReferencesAndRename()
    {
        const string source = """
            const foo = 1;
            export { foo as bar };
            foo;
            """;
        using var workspace = new TemporaryWorkspace("core-export-alias");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", source);
        var path = workspace.PathOf("src/main.ts");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var use = PositionOf(source, "foo", occurrence: 2);
        var references = await lease.ReferencesAsync(
            new ReferencesRequest(path, use.Line, use.Character + 1, IncludeDeclaration: true));
        Assert.Empty(references.Gaps);
        Assert.Equal(3, references.Locations.Count);
        Assert.Equal(RangeOf(source, "foo", occurrence: 0), references.Locations[0].Range);
        Assert.Equal(RangeOf(source, "foo", occurrence: 1), references.Locations[1].Range);
        Assert.Equal(RangeOf(source, "foo", occurrence: 2), references.Locations[2].Range);
        Assert.DoesNotContain(references.Locations, location => location.Range == RangeOf(source, "bar"));

        var rename = await lease.RenameAsync(
            new RenameRequest(path, use.Line, use.Character + 1, "renamedFoo"));
        Assert.Empty(rename.Gaps);
        Assert.Equal(3, rename.Edits.Count);
        Assert.DoesNotContain(rename.Edits, edit => edit.Range == RangeOf(source, "bar"));
        Assert.Equal(source, File.ReadAllText(path));

        var barPosition = PositionOf(source, "bar");
        var barReferences = await lease.ReferencesAsync(
            new ReferencesRequest(path, barPosition.Line, barPosition.Character + 1, IncludeDeclaration: true));
        Assert.Empty(barReferences.Locations);
        Assert.Contains(barReferences.Gaps, gap => gap.Kind == QueryGapKind.UnsupportedConstruct);
        var barRename = await lease.RenameAsync(
            new RenameRequest(path, barPosition.Line, barPosition.Character + 1, "renamedBar"));
        Assert.Empty(barRename.Edits);
        Assert.Contains(barRename.Gaps, gap => gap.Kind == QueryGapKind.UnsupportedConstruct);
    }

    [Fact]
    public async Task NamespaceImportFailsClosedWithExplicitUnsupportedGap()
    {
        using var workspace = new TemporaryWorkspace("core-namespace-gap");
        workspace.Write("tsconfig.json", CreateConfig("src/model.ts", "src/main.ts"));
        const string model = "export const shared: number = 1;\n";
        const string main = "import * as ns from \"./model\";\nconst ordinary: number = 1;\nordinary;\nmissingName;\nns.shared;\n";
        workspace.Write("src/model.ts", model);
        workspace.Write("src/main.ts", main);
        var mainPath = workspace.PathOf("src/main.ts");
        var memberUse = PositionOf(main, "shared");
        var nsUse = PositionOf(main, "ns", occurrence: 1);
        var ordinaryUse = PositionOf(main, "ordinary", occurrence: 1);
        var missingUse = PositionOf(main, "missingName");

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();
        var references = await lease.ReferencesAsync(
            new ReferencesRequest(mainPath, memberUse.Line, memberUse.Character + 1, IncludeDeclaration: true));
        Assert.Empty(references.Locations);
        Assert.Contains(references.Gaps, gap => gap.Kind == QueryGapKind.UnsupportedConstruct);

        var rename = await lease.RenameAsync(
            new RenameRequest(mainPath, nsUse.Line, nsUse.Character + 1, "renamedNs"));
        Assert.Empty(rename.Edits);
        Assert.Contains(rename.Gaps, gap => gap.Kind == QueryGapKind.UnsupportedConstruct);

        var definition = await lease.DefinitionAsync(
            new DefinitionRequest(mainPath, memberUse.Line, memberUse.Character + 1));
        Assert.Empty(definition.Locations);
        Assert.Contains(definition.Gaps, gap => gap.Kind == QueryGapKind.UnsupportedConstruct);

        var typeDefinition = await lease.TypeDefinitionAsync(
            new TypeDefinitionRequest(mainPath, memberUse.Line, memberUse.Character + 1));
        Assert.Empty(typeDefinition.Locations);
        Assert.Contains(typeDefinition.Gaps, gap => gap.Kind == QueryGapKind.UnsupportedConstruct);

        var ordinaryDefinition = await lease.DefinitionAsync(
            new DefinitionRequest(mainPath, ordinaryUse.Line, ordinaryUse.Character + 1));
        Assert.Empty(ordinaryDefinition.Gaps);
        Assert.Equal(RangeOf(main, "ordinary"), Assert.Single(ordinaryDefinition.Locations).Range);

        var missingDefinition = await lease.DefinitionAsync(
            new DefinitionRequest(mainPath, missingUse.Line, missingUse.Character + 1));
        Assert.Empty(missingDefinition.Locations);
        Assert.Contains(missingDefinition.Gaps, gap => gap.Kind == QueryGapKind.NoSymbol);
        Assert.True(analysis.GetDiagnostics().GapCount > 0);
    }

    [Fact]
    public async Task RunningReferencesScanObservesCancellationAndSubsequentDefinitionRecovers()
    {
        var source = new System.Text.StringBuilder("const value: number = 0;\n");
        for (var index = 0; index < 600; index++)
        {
            source.Append("value;\n");
        }

        using var workspace = new TemporaryWorkspace("core-running-cancel");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", source.ToString());
        var path = workspace.PathOf("src/main.ts");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();
        using var cancellation = new CancellationTokenSource();
        using var release = new ManualResetEventSlim(false);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var midScanCheckpoints = 0;

        void Observe(int index)
        {
            if (index == 0 || Interlocked.Increment(ref midScanCheckpoints) != 1)
            {
                return;
            }

            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException("Reference scan cancellation checkpoint was not released.");
            }
        }

        using (SemanticQueryCancellationObserver.Use(Observe))
        {
            var query = Task.Run(() => lease.ReferencesAsync(
                new ReferencesRequest(path, Line: 1, Character: 1, IncludeDeclaration: false),
                cancellation.Token));
            try
            {
                var winner = await Task.WhenAny(entered.Task, query);
                Assert.Same(entered.Task, winner);
                Assert.False(
                    query.IsCompleted,
                    "Reference scan completed before reaching the cancellation checkpoint.");

                cancellation.Cancel();
                Assert.False(
                    query.IsCompleted,
                    "Reference scan completed while the cancellation checkpoint was held.");
            }
            finally
            {
                release.Set();
            }

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query);
            Assert.Equal(1, Volatile.Read(ref midScanCheckpoints));
        }

        var diagnostics = analysis.GetDiagnostics();
        Assert.Equal(0, diagnostics.ActiveQueryCount);
        Assert.Equal(1, diagnostics.PeakConcurrentQueryCount);
        var definition = await lease.DefinitionAsync(new DefinitionRequest(path, Line: 1, Character: 1));
        Assert.Single(definition.Locations);
        Assert.Equal(new QueryRange(0, 6, 0, 11), definition.Locations[0].Range);
    }

    [Fact]
    public async Task CompletionReturnsScopedIdentifiersAndRecordsRemainingScopeGaps()
    {
        using var workspace = CreateWorkspace("core-completion", ModelSource, MainSource);
        var mainPath = workspace.PathOf("src/main.ts");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var importedPrefix = PositionOf(MainSource, "user\n") with
        {
            Character = PositionOf(MainSource, "user\n").Character + 4,
        };
        var imported = await lease.CompletionAsync(
            new CompletionRequest(mainPath, importedPrefix.Line, importedPrefix.Character));
        var importedItem = Assert.Single(imported.Items);
        Assert.Equal("userCount", importedItem.Label);
        Assert.Equal(CompletionItemKind.Constant, importedItem.Kind);
        Assert.Equal(new QueryRange(importedPrefix.Line, 0, importedPrefix.Line, 4), importedItem.Range);
        Assert.Contains(imported.Gaps, gap => gap.Kind == QueryGapKind.LocalScopeUnsupported);

        var localPrefix = PositionOf(MainSource, "lo", occurrence: 4) with
        {
            Character = PositionOf(MainSource, "lo", occurrence: 4).Character + 2,
        };
        var local = await lease.CompletionAsync(
            new CompletionRequest(mainPath, localPrefix.Line, localPrefix.Character));
        Assert.Equal(new[] { "loadUser", "localOnly" }, local.Items.Select(static item => item.Label).ToArray());
        Assert.Equal(
            new[] { CompletionItemKind.Function, CompletionItemKind.Constant },
            local.Items.Select(static item => item.Kind).ToArray());
        Assert.All(
            local.Items,
            item => Assert.Equal(
                new QueryRange(localPrefix.Line, localPrefix.Character - 2, localPrefix.Line, localPrefix.Character),
                item.Range));
        Assert.Contains(local.Gaps, gap => gap.Kind == QueryGapKind.LocalScopeUnsupported);
        Assert.True(analysis.GetDiagnostics().GapCount >= 2);
    }

    [Fact]
    public async Task CompletionCoversEmptyMemberAccessLexicalScopesAndQueryOnlySyntaxRecovery()
    {
        const string source = """
            interface Shape { alpha: number; beta(): string; }
            function inspect(input: Shape) {
                const localName = 1;
                input.;
                localName;
            }
            localName;
            """;
        using var workspace = new TemporaryWorkspace("core-completion-scope-member");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", source);
        var path = workspace.PathOf("src/main.ts");
        var lines = source.Split('\n');
        var memberLine = Array.FindIndex(lines, static line => line.Trim() == "input.;");
        var localLine = Array.FindIndex(lines, static line => line.Trim() == "localName;");
        var outsideLine = Array.FindLastIndex(lines, static line => line.Trim() == "localName;");

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        Assert.Contains(analysis.Diagnostics, static diagnostic => diagnostic.Code == 1003);
        Assert.DoesNotContain(analysis.Diagnostics, static diagnostic => diagnostic.Code is 2304 or 2339);

        var member = await lease.CompletionAsync(new CompletionRequest(
            path,
            memberLine,
            lines[memberLine].IndexOf('.') + 1));
        Assert.Equal(new[] { "alpha", "beta" }, member.Items.Select(static item => item.Label).ToArray());
        Assert.Equal(
            new[] { CompletionItemKind.Property, CompletionItemKind.Method },
            member.Items.Select(static item => item.Kind).ToArray());
        Assert.All(
            member.Items,
            item => Assert.Equal(new QueryRange(memberLine, 10, memberLine, 10), item.Range));

        var localStart = lines[localLine].IndexOf("localName", StringComparison.Ordinal);
        var local = await lease.CompletionAsync(new CompletionRequest(path, localLine, localStart + 3));
        var localItem = Assert.Single(local.Items);
        Assert.Equal("localName", localItem.Label);
        Assert.Equal(CompletionItemKind.Constant, localItem.Kind);

        var outsideStart = lines[outsideLine].IndexOf("localName", StringComparison.Ordinal);
        var outside = await lease.CompletionAsync(new CompletionRequest(path, outsideLine, outsideStart + 3));
        Assert.DoesNotContain(outside.Items, static item => item.Label == "localName");
    }

    [Fact]
    public async Task CompletionRecoveryPreservesEmptyMemberObjectAndArrayReceivers()
    {
        const string source = """
            interface Shape {
                alpha: number;
                beta(): string;
            }
            function inspect(shape: Shape, items: number[]) {
                shape.;
                items.;
            }
            """;
        using var workspace = new TemporaryWorkspace("core-completion-empty-member-receivers");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", source);
        var path = workspace.PathOf("src/main.ts");
        var lines = source.Split('\n');
        var shapeLine = Array.FindIndex(lines, static line => line.Trim() == "shape.;");
        var itemsLine = Array.FindIndex(lines, static line => line.Trim() == "items.;");

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        Assert.Contains(analysis.Diagnostics, static diagnostic => diagnostic.Code == 1003);
        Assert.DoesNotContain(analysis.Diagnostics, static diagnostic => diagnostic.Code is 2304 or 2339);

        var shape = await lease.CompletionAsync(new CompletionRequest(
            path, shapeLine, lines[shapeLine].IndexOf('.') + 1));
        Assert.Equal(new[] { "alpha", "beta" }, shape.Items.Select(static item => item.Label).ToArray());

        var items = await lease.CompletionAsync(new CompletionRequest(
            path, itemsLine, lines[itemsLine].IndexOf('.') + 1));
        Assert.Equal(new[] { "length" }, items.Items.Select(static item => item.Label).ToArray());
    }

    [Fact]
    public async Task CompletionRecoveryIsGenerationLocalConcurrentAndMatchesAdjacentColdSnapshot()
    {
        const string modelV1 = """
            export interface Account {
                id: number;
                name: string;
                active: boolean;
            }
            """;
        const string modelV2 = """
            export interface Account {
                id: number;
                name: string;
                active: boolean;
                nickname: string;
            }
            """;
        const string mainSource = """
            import { Account } from "./model";
            function inspect(account: Account) {
                account.;
            }
            """;
        using var workspace = new TemporaryWorkspace("core-completion-recovery-generations");
        workspace.Write("tsconfig.json", CreateConfig("src/model.ts", "src/main.ts"));
        workspace.Write("src/model.ts", modelV1);
        workspace.Write("src/main.ts", mainSource);
        var mainPath = workspace.PathOf("src/main.ts");
        var completionLine = Array.FindIndex(mainSource.Split('\n'), static line => line.Trim() == "account.;");
        var request = new CompletionRequest(
            mainPath,
            completionLine,
            mainSource.Split('\n')[completionLine].IndexOf('.') + 1);

        using var oldSnapshot = ProjectSnapshot.Create(workspace.Root);
        using var oldAnalysis = await ProjectAnalysis.CreateAsync(oldSnapshot);
        using var oldLease = oldAnalysis.AcquireLease();

        workspace.Write("src/model.ts", modelV2);
        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/model.ts", modelV2);
        using var newSnapshot = oldSnapshot.Update(overlay);
        using var newAnalysis = await ProjectAnalysis.CreateAsync(newSnapshot);
        using var newLease = newAnalysis.AcquireLease();
        using var coldSnapshot = ProjectSnapshot.Create(workspace.Root);
        using var coldAnalysis = await ProjectAnalysis.CreateAsync(coldSnapshot);
        using var coldLease = coldAnalysis.AcquireLease();

        oldAnalysis.Dispose();
        var oldCompletion = await oldLease.CompletionAsync(request);
        Assert.Equal(
            new[] { "active", "id", "name" },
            oldCompletion.Items.Select(static item => item.Label).ToArray());

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            newLease.CompletionAsync(request, cancelled.Token));

        var adjacentResults = await Task.WhenAll(
            newLease.CompletionAsync(request),
            newLease.CompletionAsync(request),
            coldLease.CompletionAsync(request));
        var expected = new[] { "active", "id", "name", "nickname" };
        Assert.All(
            adjacentResults,
            result => Assert.Equal(expected, result.Items.Select(static item => item.Label).ToArray()));
    }

    [Fact]
    public async Task CompletionRecoveryHonorsUserDeclaredEmptyObjectPrototypeKeys()
    {
        await AssertRecoveredEmptyMemberCompletesZedAsync("object-property", """
            interface Object {
                "": { zed: number };
            }
            interface Shape {}
            declare const shape: Shape;
            const recovered = shape.;
            recovered.;
            """);
        await AssertRecoveredEmptyMemberCompletesZedAsync("object-getter", """
            interface Object {
                get "": { zed: number };
            }
            interface Shape {}
            declare const shape: Shape;
            const recovered = shape.;
            recovered.;
            """);
        await AssertRecoveredEmptyMemberCompletesZedAsync("object-computed", """
            const EMPTY = "";
            interface Object {
                [EMPTY]: { zed: number };
            }
            interface Shape {}
            declare const shape: Shape;
            const recovered = shape.;
            recovered.;
            """);
        await AssertRecoveredEmptyMemberCompletesZedAsync("object-inherited", """
            interface EmptyBase {
                "": { zed: number };
            }
            interface Object extends EmptyBase {}
            interface Shape {}
            declare const shape: Shape;
            const recovered = shape.;
            recovered.;
            """);
        await AssertRecoveredEmptyMemberCompletesZedAsync("shape-own-getter", """
            interface Shape {
                get "": { zed: number };
            }
            declare const shape: Shape;
            const recovered = shape.;
            recovered.;
            """);
        await AssertRecoveredEmptyMemberCompletesZedAsync("mapped-own", """
            type Empty = { "": { zed: number } };
            type Copy<T> = { [K in keyof T]: T[K] };
            declare const shape: Copy<Empty>;
            const recovered = shape.;
            recovered.;
            """);
    }

    [Fact]
    public async Task CompletionRecoveryHonorsFunctionCallableAndNewableEmptyPrototypeKeys()
    {
        await AssertRecoveredEmptyMemberCompletesZedAsync("function-callable-object", """
            interface Function {
                "": { zed: number };
            }
            interface Callable { (): void; }
            declare const shape: Callable;
            const recovered = shape.;
            recovered.;
            """);
        await AssertRecoveredEmptyMemberCompletesZedAsync("callable-function", """
            interface CallableFunction {
                "": { zed: number };
            }
            interface Callable { (): void; }
            declare const shape: Callable;
            const recovered = shape.;
            recovered.;
            """);
        await AssertRecoveredEmptyMemberCompletesZedAsync("newable-function", """
            interface NewableFunction {
                "": { zed: number };
            }
            interface Newable { new (): object; }
            declare const shape: Newable;
            const recovered = shape.;
            recovered.;
            """);
    }

    [Fact]
    public async Task CompletionRecoveryHonorsEmptyPrototypeKeysAcrossFilesAndGlobalAugmentation()
    {
        await AssertRecoveredEmptyMemberCompletesZedAsync("other-script", """
            interface Shape {}
            declare const shape: Shape;
            const recovered = shape.;
            recovered.;
            """, ("src/globals.d.ts", """
            interface Object {
                "": { zed: number };
            }
            """));
        await AssertRecoveredEmptyMemberCompletesZedAsync("declare-global", """
            export {};
            declare global {
                interface Object {
                    get "": { zed: number };
                }
            }
            interface Shape {}
            declare const shape: Shape;
            const recovered = shape.;
            recovered.;
            """);
    }

    [Fact]
    public async Task CompletionRecoveryHonorsLineContinuationDecodedEmptyPrototypeKeys()
    {
        const string prefix = "interface Object {\n    \"\\\n\": { zed: number };\n}\n";
        const string suffix = "interface Shape {}\ndeclare const shape: Shape;\nconst recovered = shape.;\nrecovered.;\n";
        await AssertRecoveredEmptyMemberCompletesZedAsync("line-continuation-lf", prefix + suffix);

        const string crlfPrefix = "interface Object {\r\n    \"\\\r\n\": { zed: number };\r\n}\r\n";
        const string crlfSuffix = "interface Shape {}\r\ndeclare const shape: Shape;\r\nconst recovered = shape.;\r\nrecovered.;\r\n";
        await AssertRecoveredEmptyMemberCompletesZedAsync("line-continuation-crlf", crlfPrefix + crlfSuffix);

        const string getter = "interface Object {\n    get \"\\\n\": { zed: number };\n}\ninterface Shape {}\ndeclare const shape: Shape;\nconst recovered = shape.;\nrecovered.;\n";
        await AssertRecoveredEmptyMemberCompletesZedAsync("line-continuation-getter", getter);
    }

    [Fact]
    public async Task QueryIndexRecoveryDoesNotLeakBinderDiagnosticsFromCleanModules()
    {
        using var workspace = new TemporaryWorkspace("core-completion-recovery-diagnostics");
        workspace.Write("tsconfig.json", CreateConfig("src/broken.ts", "src/main.ts"));
        workspace.Write("src/broken.ts", "const broken = ;\n");
        workspace.Write("src/main.ts", "type Clash = string;\ntype Clash = number;\n");
        var brokenPath = Path.GetFullPath(workspace.PathOf("src/broken.ts"));
        var cleanPath = Path.GetFullPath(workspace.PathOf("src/main.ts"));

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);

        Assert.Contains(analysis.Diagnostics, diagnostic => Path.GetFullPath(diagnostic.FilePath) == brokenPath);
        Assert.DoesNotContain(analysis.Diagnostics, diagnostic => Path.GetFullPath(diagnostic.FilePath) == cleanPath);
        Assert.DoesNotContain(analysis.Diagnostics, static diagnostic => diagnostic.Code == 2300);
    }

    [Fact]
    public async Task CompletionRespectsCommentsLiteralsFunctionScopedVarAndBlockShadowing()
    {
        const string source = """
            function outer(param: string) {
                { var hoisted = 2; }
                hoisted;
                later;
                const later = 3;
                type LocalType = string;
                LocalType;
                param;
                const shadowed = 1;
                {
                    const shadowed = 2;
                    shadowed;
                }
                shadowed;
                // al
                /* block al */
                const text = "al";
                const template = `al`;
                const expression = `x ${al}`;
                const regex = /al/;
            }
            const alpha = 1;
            hoisted;
            """;
        using var workspace = new TemporaryWorkspace("core-completion-lexical-boundaries");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", source);
        var path = workspace.PathOf("src/main.ts");
        var lines = source.Split('\n');

        static int LineOf(string[] lines, string trimmed, int occurrence = 0)
        {
            var found = 0;
            for (var index = 0; index < lines.Length; index++)
            {
                if (lines[index].Trim() != trimmed)
                {
                    continue;
                }

                if (found == occurrence)
                {
                    return index;
                }

                found++;
            }

            throw new InvalidOperationException($"Line '{trimmed}' occurrence {occurrence} was not found.");
        }

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var hoistedLine = LineOf(lines, "hoisted;");
        var hoisted = await lease.CompletionAsync(new CompletionRequest(path, hoistedLine, lines[hoistedLine].IndexOf("hoisted") + 3));
        Assert.Contains(hoisted.Items, static item => item.Label == "hoisted");
        var outsideHoistedLine = LineOf(lines, "hoisted;", 1);
        var outsideHoisted = await lease.CompletionAsync(new CompletionRequest(path, outsideHoistedLine, lines[outsideHoistedLine].IndexOf("hoisted") + 3));
        Assert.DoesNotContain(outsideHoisted.Items, static item => item.Label == "hoisted");

        var laterLine = LineOf(lines, "later;");
        var later = await lease.CompletionAsync(new CompletionRequest(path, laterLine, lines[laterLine].IndexOf("later") + 3));
        Assert.Contains(later.Items, static item => item.Label == "later");

        var localTypeLine = LineOf(lines, "LocalType;");
        var localType = await lease.CompletionAsync(new CompletionRequest(path, localTypeLine, lines[localTypeLine].IndexOf("LocalType") + 2));
        Assert.Contains(localType.Items, static item => item.Label == "LocalType");

        var paramLine = LineOf(lines, "param;");
        var parameter = await lease.CompletionAsync(new CompletionRequest(path, paramLine, lines[paramLine].IndexOf("param") + 2));
        Assert.Contains(parameter.Items, static item => item.Label == "param");

        var innerShadowLine = LineOf(lines, "shadowed;", 0);
        var innerShadow = await lease.CompletionAsync(new CompletionRequest(path, innerShadowLine, lines[innerShadowLine].IndexOf("shadowed") + 3));
        Assert.Equal("shadowed: 2", Assert.Single(innerShadow.Items).Detail);
        var outerShadowLine = LineOf(lines, "shadowed;", 1);
        var outerShadow = await lease.CompletionAsync(new CompletionRequest(path, outerShadowLine, lines[outerShadowLine].IndexOf("shadowed") + 3));
        Assert.Equal("shadowed: 1", Assert.Single(outerShadow.Items).Detail);

        var commentLine = LineOf(lines, "// al");
        Assert.Empty((await lease.CompletionAsync(new CompletionRequest(path, commentLine, lines[commentLine].Length))).Items);
        var blockCommentLine = LineOf(lines, "/* block al */");
        Assert.Empty((await lease.CompletionAsync(new CompletionRequest(path, blockCommentLine, lines[blockCommentLine].IndexOf("al", StringComparison.Ordinal) + 2))).Items);
        var stringLine = LineOf(lines, "const text = \"al\";");
        Assert.Empty((await lease.CompletionAsync(new CompletionRequest(path, stringLine, lines[stringLine].IndexOf("\"al\"", StringComparison.Ordinal) + 3))).Items);
        var templateLine = LineOf(lines, "const template = `al`;");
        Assert.Empty((await lease.CompletionAsync(new CompletionRequest(path, templateLine, lines[templateLine].IndexOf("`al`", StringComparison.Ordinal) + 3))).Items);
        var regexLine = LineOf(lines, "const regex = /al/;");
        Assert.Empty((await lease.CompletionAsync(new CompletionRequest(path, regexLine, lines[regexLine].IndexOf("/al/", StringComparison.Ordinal) + 3))).Items);

        var expressionLine = LineOf(lines, "const expression = `x ${al}`;");
        var expression = await lease.CompletionAsync(new CompletionRequest(path, expressionLine, lines[expressionLine].IndexOf("al}", StringComparison.Ordinal) + 2));
        Assert.Contains(expression.Items, static item => item.Label == "alpha");
    }

    [Fact]
    public async Task RunningCompletionScanObservesCancellationAndSubsequentCompletionRecovers()
    {
        var source = new System.Text.StringBuilder();
        for (var index = 0; index < 600; index++)
        {
            source.Append("const completionValue").Append(index).Append(" = ").Append(index).Append(";\n");
        }
        source.Append("completion");

        using var workspace = new TemporaryWorkspace("core-completion-cancel");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", source.ToString());
        var path = workspace.PathOf("src/main.ts");
        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();
        using var cancellation = new CancellationTokenSource();
        using var release = new ManualResetEventSlim(false);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var midScanCheckpoints = 0;

        void Observe(int index)
        {
            if (index == 0 || Interlocked.Increment(ref midScanCheckpoints) != 1)
            {
                return;
            }

            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException("Completion scan cancellation checkpoint was not released.");
            }
        }

        using (SemanticQueryCancellationObserver.Use(Observe))
        {
            var query = Task.Run(() => lease.CompletionAsync(
                new CompletionRequest(path, Line: 600, Character: 10),
                cancellation.Token));
            try
            {
                var winner = await Task.WhenAny(entered.Task, query);
                Assert.Same(entered.Task, winner);
                Assert.False(query.IsCompleted, "Completion scan finished before its cancellation checkpoint.");
                cancellation.Cancel();
                Assert.False(query.IsCompleted, "Completion scan finished while its checkpoint was held.");
            }
            finally
            {
                release.Set();
            }

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query);
            Assert.Equal(1, Volatile.Read(ref midScanCheckpoints));
        }

        var afterCancel = await lease.CompletionAsync(new CompletionRequest(path, Line: 600, Character: 10));
        Assert.Equal(600, afterCancel.Items.Count);
        Assert.Equal(0, analysis.GetDiagnostics().ActiveQueryCount);
        Assert.Equal(1, analysis.GetDiagnostics().PeakConcurrentQueryCount);
    }

    [Fact]
    public async Task SignatureHelpReportsCallContextsOverloadsGenericsAndActiveParameter()
    {
        const string source = """
            function add(left: number, right: number): number { return left + right; }
            function outer(a: number, b: string, c: boolean): boolean { return c; }
            function inner(x: number, y: number): number { return x + y; }
            function overloaded(value: string): number;
            function overloaded(value: number, strict: boolean): string;
            function overloaded(value: string | number, strict?: boolean): string | number { return strict ? String(value) : value; }
            function identity<T extends string>(value: T, repeat: number): T { return value; }
            function configure(cfg: { a: number; b: number }): void {}
            function choose(first: number, second = fir, firstLater: string): void {}
            add(1, ;
            outer((1 + 2), "a,b", true);
            outer(inner(1, 2), "a,b", true);
            add(1, 2);
            configure({ a: 1, b: 2 });
            overloaded(1, ;
            identity<string>("ok", ;
            const noCall = 1;
            const arrowDefault = (arrowFirst: number, arrowSecond = ar) => arrowFirst;
            """;
        using var workspace = new TemporaryWorkspace("core-signature-contexts");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        workspace.Write("src/main.ts", source);
        var path = workspace.PathOf("src/main.ts");
        var lines = source.Split('\n');

        static int LineOf(string[] lines, string trimmed, int occurrence = 0)
        {
            var found = 0;
            for (var index = 0; index < lines.Length; index++)
            {
                if (lines[index].Trim() != trimmed)
                {
                    continue;
                }

                if (found == occurrence)
                {
                    return index;
                }

                found++;
            }

            throw new InvalidOperationException($"Line '{trimmed}' occurrence {occurrence} was not found.");
        }

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var unfinishedAddLine = LineOf(lines, "add(1, ;");
        var unfinishedAdd = await lease.SignatureHelpAsync(new SignatureHelpRequest(
            path,
            unfinishedAddLine,
            lines[unfinishedAddLine].IndexOf(';')));
        Assert.Empty(unfinishedAdd.Gaps);
        Assert.Equal(0, unfinishedAdd.ActiveSignature);
        Assert.Equal(1, unfinishedAdd.ActiveParameter);
        var addSignature = Assert.Single(unfinishedAdd.Signatures);
        Assert.Contains("add(left: number, right: number)", addSignature.Label);
        Assert.Equal(new[] { "left", "right" }, addSignature.Parameters.Select(static p => p.Label).ToArray());

        var outerLine = LineOf(lines, "outer((1 + 2), \"a,b\", true);");
        var outer = await lease.SignatureHelpAsync(new SignatureHelpRequest(
            path,
            outerLine,
            lines[outerLine].IndexOf("true", StringComparison.Ordinal) + 4));
        Assert.Equal(2, outer.ActiveParameter);
        Assert.Contains("outer(a: number, b: string, c: boolean)", Assert.Single(outer.Signatures).Label);
        var outerStringArg = await lease.SignatureHelpAsync(new SignatureHelpRequest(
            path,
            outerLine,
            lines[outerLine].IndexOf("\"a,b\"", StringComparison.Ordinal) + 3));
        Assert.Equal(1, outerStringArg.ActiveParameter);

        var chainLine = LineOf(lines, "outer(inner(1, 2), \"a,b\", true);");
        var inner = await lease.SignatureHelpAsync(new SignatureHelpRequest(
            path,
            chainLine,
            lines[chainLine].LastIndexOf('2') + 1));
        Assert.Equal(1, inner.ActiveParameter);
        Assert.Contains("inner(x: number, y: number)", Assert.Single(inner.Signatures).Label);
        var outerAfterInner = await lease.SignatureHelpAsync(new SignatureHelpRequest(
            path,
            chainLine,
            lines[chainLine].IndexOf("\"a,b\"", StringComparison.Ordinal) + 1));
        Assert.Equal(1, outerAfterInner.ActiveParameter);
        Assert.Contains("outer(a: number, b: string, c: boolean)", Assert.Single(outerAfterInner.Signatures).Label);

        var innerClosePosition = lines[chainLine].IndexOf(')') + 1;
        var outerAtInnerClose = await lease.SignatureHelpAsync(new SignatureHelpRequest(
            path,
            chainLine,
            innerClosePosition));
        Assert.Equal(0, outerAtInnerClose.ActiveParameter);
        Assert.Contains("outer(a: number, b: string, c: boolean)", Assert.Single(outerAtInnerClose.Signatures).Label);

        var completeAddLine = LineOf(lines, "add(1, 2);");
        var afterCompleteAdd = await lease.SignatureHelpAsync(new SignatureHelpRequest(
            path,
            completeAddLine,
            lines[completeAddLine].LastIndexOf(')') + 1));
        Assert.Empty(afterCompleteAdd.Signatures);
        Assert.Contains(afterCompleteAdd.Gaps, static gap => gap.Kind == QueryGapKind.NoSymbol);

        var configureLine = LineOf(lines, "configure({ a: 1, b: 2 });");
        var objectCommaPosition = lines[configureLine].IndexOf(',') + 1;
        var typedObjectComma = await lease.SignatureHelpAsync(new SignatureHelpRequest(
            path,
            configureLine,
            objectCommaPosition,
            TriggerCharacter: ",",
            IsRetrigger: false,
            RestrictToSyntacticOwners: true));
        Assert.Empty(typedObjectComma.Signatures);
        Assert.Contains(typedObjectComma.Gaps, static gap => gap.Kind == QueryGapKind.UnsupportedConstruct);
        var manualObjectComma = await lease.SignatureHelpAsync(new SignatureHelpRequest(
            path,
            configureLine,
            objectCommaPosition));
        Assert.Contains("configure(cfg:", Assert.Single(manualObjectComma.Signatures).Label);

        var overloadLine = LineOf(lines, "overloaded(1, ;");
        var overloaded = await lease.SignatureHelpAsync(new SignatureHelpRequest(
            path,
            overloadLine,
            lines[overloadLine].IndexOf(';')));
        Assert.Equal(1, overloaded.ActiveSignature);
        Assert.Equal(1, overloaded.ActiveParameter);
        Assert.Equal(2, overloaded.Signatures.Count);
        Assert.Contains("overloaded(value: number, strict: boolean)", overloaded.Signatures[1].Label);

        var genericLine = LineOf(lines, "identity<string>(\"ok\", ;");
        var generic = await lease.SignatureHelpAsync(new SignatureHelpRequest(
            path,
            genericLine,
            lines[genericLine].IndexOf(';')));
        Assert.Equal(1, generic.ActiveParameter);
        var genericSignature = Assert.Single(generic.Signatures);
        Assert.Contains("identity<T extends string>(value: T, repeat: number)", genericSignature.Label);
        Assert.Equal(new[] { "value", "repeat" }, genericSignature.Parameters.Select(static p => p.Label).ToArray());

        var noCallLine = LineOf(lines, "const noCall = 1;");
        var noCall = await lease.SignatureHelpAsync(new SignatureHelpRequest(
            path,
            noCallLine,
            lines[noCallLine].LastIndexOf('1') + 1));
        Assert.Empty(noCall.Signatures);
        Assert.Contains(noCall.Gaps, static gap => gap.Kind == QueryGapKind.NoSymbol);

        var chooseLine = LineOf(lines, "function choose(first: number, second = fir, firstLater: string): void {}");
        var chooseCompletion = await lease.CompletionAsync(new CompletionRequest(
            path,
            chooseLine,
            lines[chooseLine].IndexOf("fir,", StringComparison.Ordinal) + 3));
        Assert.Contains(chooseCompletion.Items, static item => item.Label == "first");
        Assert.DoesNotContain(chooseCompletion.Items, static item => item.Label == "second");
        Assert.DoesNotContain(chooseCompletion.Items, static item => item.Label == "firstLater");

        var arrowLine = LineOf(lines, "const arrowDefault = (arrowFirst: number, arrowSecond = ar) => arrowFirst;");
        var arrowCompletion = await lease.CompletionAsync(new CompletionRequest(
            path,
            arrowLine,
            lines[arrowLine].IndexOf("ar)", StringComparison.Ordinal) + 2));
        Assert.Contains(arrowCompletion.Items, static item => item.Label == "arrowFirst");
        Assert.DoesNotContain(arrowCompletion.Items, static item => item.Label == "arrowSecond");

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lease.SignatureHelpAsync(
            new SignatureHelpRequest(path, unfinishedAddLine, lines[unfinishedAddLine].IndexOf(';')),
            cancelled.Token));
    }

    [Fact]
    public async Task ReExportAliasSyntaxFailsClosedForReferencesAndRename()
    {
        using var workspace = new TemporaryWorkspace("core-reexport-gap");
        workspace.Write("tsconfig.json", CreateConfig("src/model.ts", "src/barrel.ts", "src/main.ts"));
        const string model = "export const value: number = 1;\n";
        const string barrel = "export { value } from \"./model\";\n";
        const string main = "import { value } from \"./barrel\";\nvalue;\n";
        workspace.Write("src/model.ts", model);
        workspace.Write("src/barrel.ts", barrel);
        workspace.Write("src/main.ts", main);
        var modelPath = workspace.PathOf("src/model.ts");
        var mainPath = workspace.PathOf("src/main.ts");
        var use = PositionOf(main, "value", occurrence: 1);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();
        var definition = await lease.DefinitionAsync(new DefinitionRequest(mainPath, use.Line, use.Character + 1));
        Assert.Empty(definition.Gaps);
        Assert.Equal(Path.GetFullPath(modelPath), Assert.Single(definition.Locations).FilePath);

        var references = await lease.ReferencesAsync(
            new ReferencesRequest(mainPath, use.Line, use.Character + 1, IncludeDeclaration: true));
        Assert.Empty(references.Locations);
        Assert.Contains(references.Gaps, gap => gap.Kind == QueryGapKind.UnsupportedConstruct);

        var rename = await lease.RenameAsync(
            new RenameRequest(mainPath, use.Line, use.Character + 1, "renamed"));
        Assert.Empty(rename.Edits);
        Assert.Contains(rename.Gaps, gap => gap.Kind == QueryGapKind.UnsupportedConstruct);
    }

    [Fact]
    public async Task QueryLeasesRemainGenerationLocalAndSerializeAllQueryKinds()
    {
        using var workspace = new TemporaryWorkspace("core-generation");
        workspace.Write("tsconfig.json", CreateConfig("src/main.ts"));
        const string oldSource = "export const value: number = 1;\nvalue;\n";
        const string newSource = "export const value: string = 'next';\nvalue;\n";
        workspace.Write("src/main.ts", oldSource);
        var path = workspace.PathOf("src/main.ts");
        using var oldSnapshot = ProjectSnapshot.Create(workspace.Root);
        var overlay = FileOverlay.Create(workspace.Root).WithFile("src/main.ts", newSource);
        using var newSnapshot = oldSnapshot.Update(overlay);
        using var oldAnalysis = await ProjectAnalysis.CreateAsync(oldSnapshot);
        using var newAnalysis = await ProjectAnalysis.CreateAsync(newSnapshot);
        using var oldLease = oldAnalysis.AcquireLease();
        using var newLease = newAnalysis.AcquireLease();

        var oldUse = PositionOf(oldSource, "value", occurrence: 1);
        var newUse = PositionOf(newSource, "value", occurrence: 1);
        File.WriteAllText(path, "export const value: boolean = false;\nvalue;\n");

        var oldDefinition = await oldLease.DefinitionAsync(new DefinitionRequest(path, oldUse.Line, oldUse.Character));
        var newDefinition = await newLease.DefinitionAsync(new DefinitionRequest(path, newUse.Line, newUse.Character));
        Assert.Equal(RangeOf(oldSource, "value"), Assert.Single(oldDefinition.Locations).Range);
        Assert.Equal(RangeOf(newSource, "value"), Assert.Single(newDefinition.Locations).Range);

        var gateField = typeof(ProjectAnalysis).GetField(
            "_queryGate",
            BindingFlags.Instance | BindingFlags.NonPublic);
        var gate = Assert.IsType<SemaphoreSlim>(gateField!.GetValue(oldAnalysis));
        Assert.True(await gate.WaitAsync(TimeSpan.FromSeconds(5)));
        var gateHeld = true;
        try
        {
            var blocked = oldLease.DefinitionAsync(new DefinitionRequest(path, oldUse.Line, oldUse.Character));
            using var cancellation = new CancellationTokenSource();
            var cancelled = oldLease.CompletionAsync(
                new CompletionRequest(path, newUse.Line, newUse.Character),
                cancellation.Token);
            Assert.False(blocked.IsCompleted);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
            gate.Release();
            gateHeld = false;
            Assert.Equal(RangeOf(oldSource, "value"), Assert.Single((await blocked).Locations).Range);
            var newDefinitionAfterGate = await newLease.DefinitionAsync(
                new DefinitionRequest(path, newUse.Line, newUse.Character));
            Assert.Equal(RangeOf(newSource, "value"), Assert.Single(newDefinitionAfterGate.Locations).Range);
        }
        finally
        {
            if (gateHeld)
            {
                gate.Release();
            }
        }

        Assert.Equal(1, oldAnalysis.GetDiagnostics().PeakConcurrentQueryCount);
        Assert.Equal(0, oldAnalysis.GetDiagnostics().ActiveQueryCount);
        Assert.Equal(2, oldAnalysis.GetDiagnostics().CompletedQueryCount);
    }

    [Fact]
    public async Task PublicExportAliasReferencesAndRenameFailClosedAcrossLocalAndImportedIdentities()
    {
        using var workspace = new TemporaryWorkspace("core-public-export-alias");
        workspace.Write("tsconfig.json", CreateConfig("src/model.ts", "src/consumer.ts"));
        const string model = """
            export const original = 7;
            export const doubled = original * 2;
            export function greet(name: string): string { return `hi ${name}`; }
            export { original as publicOriginal };
            """;
        const string consumer = """
            import { original as localOriginal, publicOriginal, publicOriginal as localPublic, greet as localGreet } from "./model";
            export const combined = localOriginal + publicOriginal + localPublic;
            export const greeting = localGreet("world");
            """;
        workspace.Write("src/model.ts", model);
        workspace.Write("src/consumer.ts", consumer);
        var modelPath = workspace.PathOf("src/model.ts");
        var consumerPath = workspace.PathOf("src/consumer.ts");

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        // Local rename keeps the public alias spelling and updates only the local identity
        // plus aliased import specifiers of the original export.
        var localPosition = PositionOf(model, "original");
        var localReferences = await lease.ReferencesAsync(
            new ReferencesRequest(modelPath, localPosition.Line, localPosition.Character + 1, IncludeDeclaration: true));
        Assert.Empty(localReferences.Gaps);
        Assert.Equal(4, localReferences.Locations.Count);
        Assert.DoesNotContain(localReferences.Locations, location =>
            location.Range == RangeOf(model, "publicOriginal"));
        Assert.DoesNotContain(localReferences.Locations, location =>
            location.FilePath == Path.GetFullPath(consumerPath) &&
            (location.Range == RangeOf(consumer, "publicOriginal", 0) ||
             location.Range == RangeOf(consumer, "publicOriginal", 1) ||
             location.Range == RangeOf(consumer, "publicOriginal", 2)));

        var localRename = await lease.RenameAsync(
            new RenameRequest(modelPath, localPosition.Line, localPosition.Character + 1, "renamedOriginal"));
        Assert.Empty(localRename.Gaps);
        Assert.Equal(4, localRename.Edits.Count);
        Assert.Contains(localRename.Edits, edit => edit.FilePath == Path.GetFullPath(modelPath) && edit.Range == RangeOf(model, "original", 0));
        Assert.Contains(localRename.Edits, edit => edit.FilePath == Path.GetFullPath(modelPath) && edit.Range == RangeOf(model, "original", 1));
        Assert.Contains(localRename.Edits, edit => edit.FilePath == Path.GetFullPath(modelPath) && edit.Range == RangeOf(model, "original", 2));
        Assert.Contains(localRename.Edits, edit => edit.FilePath == Path.GetFullPath(consumerPath) && edit.Range == RangeOf(consumer, "original", 0));
        Assert.DoesNotContain(localRename.Edits, edit => edit.Range == RangeOf(model, "publicOriginal"));

        var renamedModel = ApplyRenameEdits(
            model,
            localRename.Edits.Where(edit => edit.FilePath == Path.GetFullPath(modelPath)));
        var renamedConsumer = ApplyRenameEdits(
            consumer,
            localRename.Edits.Where(edit => edit.FilePath == Path.GetFullPath(consumerPath)));
        Assert.Contains("export { renamedOriginal as publicOriginal }", renamedModel, StringComparison.Ordinal);
        Assert.Contains("publicOriginal", renamedConsumer, StringComparison.Ordinal);
        using (var renamedWorkspace = new TemporaryWorkspace("core-public-export-alias-applied"))
        {
            renamedWorkspace.Write("tsconfig.json", CreateConfig("src/model.ts", "src/consumer.ts"));
            renamedWorkspace.Write("src/model.ts", renamedModel);
            renamedWorkspace.Write("src/consumer.ts", renamedConsumer);
            using var renamedSnapshot = ProjectSnapshot.Create(renamedWorkspace.Root);
            using var renamedAnalysis = await ProjectAnalysis.CreateAsync(renamedSnapshot);
            Assert.DoesNotContain(renamedAnalysis.Diagnostics, diagnostic => diagnostic.Code == 2305);
        }

        var publicAliasPositions = new (string Label, string Path, (int Line, int Character) Position)[]
        {
            ("public alias token", modelPath, PositionOf(model, "publicOriginal")),
            ("public import token", consumerPath, PositionOf(consumer, "publicOriginal", 0)),
            ("aliased public imported token", consumerPath, PositionOf(consumer, "publicOriginal", 1)),
            ("public alias use", consumerPath, PositionOf(consumer, "publicOriginal", 2)),
            ("local alias import", consumerPath, PositionOf(consumer, "localPublic", 0)),
            ("local alias use", consumerPath, PositionOf(consumer, "localPublic", 1)),
        };
        foreach (var (label, path, position) in publicAliasPositions)
        {
            var references = await lease.ReferencesAsync(
                new ReferencesRequest(path, position.Line, position.Character, IncludeDeclaration: true));
            Assert.Empty(references.Locations);
            Assert.Contains(
                references.Gaps,
                gap => gap.Kind == QueryGapKind.UnsupportedConstruct);

            var rename = await lease.RenameAsync(
                new RenameRequest(path, position.Line, position.Character, "renamedAlias"));
            Assert.Empty(rename.Edits);
            Assert.Contains(
                rename.Gaps,
                gap => gap.Kind == QueryGapKind.UnsupportedConstruct);
        }

        // The alias syntax disables only the participating symbols; unrelated imports
        // keep their existing local-alias behavior.
        var greetUse = PositionOf(consumer, "localGreet", 1);
        var greetReferences = await lease.ReferencesAsync(
            new ReferencesRequest(consumerPath, greetUse.Line, greetUse.Character + 1, IncludeDeclaration: true));
        Assert.Empty(greetReferences.Gaps);
        Assert.Equal(2, greetReferences.Locations.Count);
        var greetRename = await lease.RenameAsync(
            new RenameRequest(consumerPath, greetUse.Line, greetUse.Character + 1, "renamedGreet"));
        Assert.Empty(greetRename.Gaps);
        Assert.Equal(2, greetRename.Edits.Count);

        Assert.Equal(model, File.ReadAllText(modelPath));
        Assert.Equal(consumer, File.ReadAllText(consumerPath));
    }

    [Fact]
    public async Task OverriddenInheritedMembersFailClosedForReferencesAndRename()
    {
        using var workspace = new TemporaryWorkspace("core-override-members");
        workspace.Write("tsconfig.json", CreateConfig("src/base.ts", "src/derived.ts", "src/use.ts"));
        const string baseSource = """
            export interface Base { baseOnly: number; shared: string; }
            export class BaseClass { baseField: number = 1; common(): string { return "base"; } }
            """;
        const string derivedSource = """
            import { Base, BaseClass } from "./base";
            export interface Middle extends Base { ownMiddle: boolean; shared: string; }
            export interface Leaf extends Middle { leafOnly: boolean; }
            export declare const leaf: Leaf;
            export class SubClass extends BaseClass { common(): string { return "sub"; } }
            export declare const sub: SubClass;
            """;
        const string use = """
            import { leaf, sub } from "./derived";
            export const a = leaf.shared;
            export const b = leaf.baseOnly;
            export const c = sub.common();
            """;
        workspace.Write("src/base.ts", baseSource);
        workspace.Write("src/derived.ts", derivedSource);
        workspace.Write("src/use.ts", use);
        var basePath = workspace.PathOf("src/base.ts");
        var derivedPath = workspace.PathOf("src/derived.ts");
        var usePath = workspace.PathOf("src/use.ts");

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var overridePositions = new (string Label, string Path, (int Line, int Character) Position)[]
        {
            ("base shared declaration", basePath, PositionOf(baseSource, "shared")),
            ("baseclass method declaration", basePath, PositionOf(baseSource, "common")),
            ("middle shared declaration", derivedPath, PositionOf(derivedSource, "shared", 0)),
            ("leaf inherited override use", usePath, PositionOf(use, "shared")),
            ("subclass method declaration", derivedPath, PositionOf(derivedSource, "common", 0)),
            ("subclass method use", usePath, PositionOf(use, "common")),
        };
        foreach (var (label, path, position) in overridePositions)
        {
            var references = await lease.ReferencesAsync(
                new ReferencesRequest(path, position.Line, position.Character, IncludeDeclaration: true));
            Assert.Empty(references.Locations);
            Assert.Contains(
                references.Gaps,
                gap => gap.Kind == QueryGapKind.UnsupportedConstruct);

            var rename = await lease.RenameAsync(
                new RenameRequest(path, position.Line, position.Character, "renamedMember"));
            Assert.Empty(rename.Edits);
            Assert.Contains(
                rename.Gaps,
                gap => gap.Kind == QueryGapKind.UnsupportedConstruct);
        }

        // A non-overridden inherited member remains available through the same path.
        var baseOnlyUse = PositionOf(use, "baseOnly");
        var baseOnlyReferences = await lease.ReferencesAsync(
            new ReferencesRequest(usePath, baseOnlyUse.Line, baseOnlyUse.Character + 1, IncludeDeclaration: true));
        Assert.Empty(baseOnlyReferences.Gaps);
        Assert.NotEmpty(baseOnlyReferences.Locations);
        Assert.Equal(baseSource, File.ReadAllText(workspace.PathOf("src/base.ts")));
        Assert.Equal(derivedSource, File.ReadAllText(derivedPath));
        Assert.Equal(use, File.ReadAllText(usePath));
    }

    [Fact]
    public async Task JsDocTypedParameterHoverFailsClosedWhileTsxHoverRemainsAvailable()
    {
        using var workspace = new TemporaryWorkspace("core-jsdoc-param");
        workspace.Write("tsconfig.json", """
            {
              "compilerOptions": {
                "target": "es2022",
                "module": "esnext",
                "moduleResolution": "bundler",
                "lib": ["es2022"],
                "types": [],
                "strict": true,
                "noEmit": true,
                "allowJs": true,
                "checkJs": true,
                "jsx": "preserve"
              },
              "files": ["src/types.d.ts", "src/plain.js", "src/typed.ts", "src/view.tsx"]
            }
            """);
        const string types = "export interface Shape { label: string; size?: number; }\n";
        const string plain = """
            /** @typedef {import("./types").Shape} Shape */
            /** @param {Shape} input */
            export function describeShape(input) { return input.label; }

            /** @param {string} a */
            export function mixed(a, b) { return a + b; }

            export function untyped(x) { return x; }

            /** @param {{ x: string, z: number }} opts */
            export function destructured({ x, z }) { return x + z; }
            """;
        const string typed = "export function tsPlain(p: string) { return p; }\n";
        const string view = """
            import { describeShape } from "./plain";
            interface Props { title: string; }
            export function View(props: Props) { const local = props.title; return <div>{local}</div>; }
            """;
        workspace.Write("src/types.d.ts", types);
        workspace.Write("src/plain.js", plain);
        workspace.Write("src/typed.ts", typed);
        workspace.Write("src/view.tsx", view);
        var jsPath = workspace.PathOf("src/plain.js");
        var tsPath = workspace.PathOf("src/typed.ts");
        var tsxPath = workspace.PathOf("src/view.tsx");

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();

        var parameterDeclaration = PositionOf(plain, "input", 1);
        var parameterUse = PositionOf(plain, "input", 2);
        var declarationHover = await lease.HoverAsync(
            new HoverRequest(jsPath, parameterDeclaration.Line, parameterDeclaration.Character + 1));
        var useHover = await lease.HoverAsync(
            new HoverRequest(jsPath, parameterUse.Line, parameterUse.Character + 1));
        Assert.Null(declarationHover);
        Assert.Null(useHover);

        var mixedSignature = PositionOf(plain, "mixed(a, b)");
        var mixedA = mixedSignature with { Character = mixedSignature.Character + "mixed(".Length };
        var mixedB = mixedA with { Character = mixedA.Character + 3 };
        Assert.Null(await lease.HoverAsync(new HoverRequest(jsPath, mixedA.Line, mixedA.Character)));
        var mixedBHover = await lease.HoverAsync(new HoverRequest(jsPath, mixedB.Line, mixedB.Character));
        Assert.NotNull(mixedBHover);
        Assert.Equal("b: any", mixedBHover.PlainText);
        Assert.Equal(new HoverRange(mixedB.Line, mixedB.Character, mixedB.Line, mixedB.Character + 1), mixedBHover.Range);

        var untypedSignature = PositionOf(plain, "untyped(x)");
        var untypedX = untypedSignature with { Character = untypedSignature.Character + "untyped(".Length };
        var untypedHover = await lease.HoverAsync(new HoverRequest(jsPath, untypedX.Line, untypedX.Character));
        Assert.NotNull(untypedHover);
        Assert.Equal("x: any", untypedHover.PlainText);

        var destructuredSignature = PositionOf(plain, "destructured({ x, z })");
        var destructuredX = destructuredSignature with
        {
            Character = destructuredSignature.Character + "destructured({ ".Length,
        };
        var destructuredZ = destructuredX with { Character = destructuredX.Character + 3 };
        var destructuredZUse = PositionOf(plain, "return x + z") with
        {
            Character = PositionOf(plain, "return x + z").Character + "return x + ".Length,
        };
        Assert.Null(await lease.HoverAsync(new HoverRequest(jsPath, destructuredX.Line, destructuredX.Character)));
        Assert.Null(await lease.HoverAsync(new HoverRequest(jsPath, destructuredZ.Line, destructuredZ.Character)));
        Assert.Null(await lease.HoverAsync(new HoverRequest(jsPath, destructuredZUse.Line, destructuredZUse.Character)));

        var tsParameter = PositionOf(typed, "p: string");
        var tsHover = await lease.HoverAsync(new HoverRequest(tsPath, tsParameter.Line, tsParameter.Character));
        Assert.NotNull(tsHover);
        Assert.Equal("p: string", tsHover.PlainText);

        var titleUse = PositionOf(view, "title", 1);
        var tsxHover = await lease.HoverAsync(
            new HoverRequest(tsxPath, titleUse.Line, titleUse.Character + 1));
        Assert.NotNull(tsxHover);
        Assert.Contains("string", tsxHover.PlainText, StringComparison.Ordinal);
        var expectedRange = RangeOf(view, "title", 1);
        Assert.Equal(
            new HoverRange(expectedRange.StartLine, expectedRange.StartCharacter, expectedRange.EndLine, expectedRange.EndCharacter),
            tsxHover.Range);
    }

    [Fact]
    public async Task NamespaceImportAliasHoverUsesModuleSpecifierInsteadOfAbsolutePath()
    {
        using (var workspace = new TemporaryWorkspace("core-import-equals-hover"))
        {
            workspace.Write("tsconfig.json", """
                {
                  "compilerOptions": {
                    "target": "es2022",
                    "module": "nodenext",
                    "moduleResolution": "nodenext",
                    "lib": ["es2022"],
                    "types": [],
                    "strict": true,
                    "noEmit": true
                  },
                  "files": ["src/lib.ts", "src/main.ts"]
                }
                """);
            workspace.Write("src/lib.ts", "export const eqValue: number = 5;\n");
            const string main = """
                import eq = require("./lib");
                export const eqUse = eq.eqValue;
                """;
            workspace.Write("src/main.ts", main);
            var mainPath = workspace.PathOf("src/main.ts");

            using var snapshot = ProjectSnapshot.Create(workspace.Root);
            using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
            using var lease = analysis.AcquireLease();
            var eqUse = PositionOf(main, "eq.eqValue");
            var hover = await lease.HoverAsync(new HoverRequest(mainPath, eqUse.Line, eqUse.Character + 1));
            Assert.NotNull(hover);
            Assert.Equal("import eq = require(\"./lib\")", hover.PlainText);
            Assert.Equal(new HoverRange(eqUse.Line, eqUse.Character, eqUse.Line, eqUse.Character + 2), hover.Range);
            Assert.DoesNotContain(workspace.Root, hover.PlainText, StringComparison.OrdinalIgnoreCase);
        }

        using (var workspace = new TemporaryWorkspace("core-namespace-import-hover"))
        {
            workspace.Write("tsconfig.json", CreateConfig("src/nsmodel.ts", "src/nsmain.ts"));
            workspace.Write("src/nsmodel.ts", "export const sharedNsValue: number = 3;\n");
            const string main = """
                import * as nsAlias from "./nsmodel";
                export const nsUse = nsAlias.sharedNsValue;
                """;
            workspace.Write("src/nsmain.ts", main);
            var mainPath = workspace.PathOf("src/nsmain.ts");

            using var snapshot = ProjectSnapshot.Create(workspace.Root);
            using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
            using var lease = analysis.AcquireLease();
            var aliasUse = PositionOf(main, "nsAlias.sharedNsValue");
            var hover = await lease.HoverAsync(new HoverRequest(mainPath, aliasUse.Line, aliasUse.Character + 1));
            Assert.NotNull(hover);
            Assert.Equal("import nsAlias", hover.PlainText);
            Assert.Equal(new HoverRange(aliasUse.Line, aliasUse.Character, aliasUse.Line, aliasUse.Character + 7), hover.Range);
            Assert.DoesNotContain(workspace.Root, hover.PlainText, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static async Task AssertRecoveredEmptyMemberCompletesZedAsync(
        string label,
        string mainSource,
        params (string Path, string Source)[] extraFiles)
    {
        using var workspace = new TemporaryWorkspace($"core-completion-recovery-{label}");
        var paths = extraFiles.Select(static file => file.Path).Append("src/main.ts").ToArray();
        workspace.Write("tsconfig.json", CreateConfig(paths));
        foreach (var file in extraFiles)
        {
            workspace.Write(file.Path, file.Source);
        }

        workspace.Write("src/main.ts", mainSource);
        var mainPath = workspace.PathOf("src/main.ts");
        var lines = mainSource.Split('\n');
        var completionLine = Array.FindLastIndex(lines, static line => line.Trim() == "recovered.;");
        var request = new CompletionRequest(
            mainPath,
            completionLine,
            lines[completionLine].IndexOf('.') + 1);

        using var snapshot = ProjectSnapshot.Create(workspace.Root);
        using var analysis = await ProjectAnalysis.CreateAsync(snapshot);
        using var lease = analysis.AcquireLease();
        var completion = await lease.CompletionAsync(request);
        var labels = completion.Items.Select(static item => item.Label).ToArray();
        Assert.True(
            labels.SequenceEqual(["zed"]),
            $"{label}: expected completion 'zed', got [{string.Join(", ", labels)}].");
    }

    private static TemporaryWorkspace CreateWorkspace(string label, string model, string main)
    {
        var workspace = new TemporaryWorkspace(label);
        workspace.Write("tsconfig.json", CreateConfig("src/model.ts", "src/main.ts"));
        workspace.Write("src/model.ts", model);
        workspace.Write("src/main.ts", main);
        return workspace;
    }

    private static string CreateConfig(params string[] files) => $$"""
        {
          "compilerOptions": {
            "target": "es2022",
            "module": "esnext",
            "moduleResolution": "bundler",
            "lib": ["es2022"],
            "types": [],
            "strict": true,
            "noEmit": true
          },
          "files": [{{string.Join(",", files.Select(static file => $"\"{file}\""))}}]
        }
        """;

    private static string ApplyRenameEdits(string source, IEnumerable<RenameEdit> edits)
    {
        var lineStarts = new List<int> { 0 };
        for (var index = 0; index < source.Length; index++)
        {
            if (source[index] == '\n')
            {
                lineStarts.Add(index + 1);
            }
        }

        var resolved = edits
            .Select(edit =>
            {
                var start = lineStarts[edit.Range.StartLine] + edit.Range.StartCharacter;
                var end = lineStarts[edit.Range.EndLine] + edit.Range.EndCharacter;
                return (Start: start, End: end, edit.NewText);
            })
            .OrderByDescending(edit => edit.Start)
            .ToArray();
        var updated = source;
        foreach (var edit in resolved)
        {
            updated = updated[..edit.Start] + edit.NewText + updated[edit.End..];
        }

        return updated;
    }

    private static (int Line, int Character) PositionOf(string source, string value, int occurrence = 0)
    {
        var index = -1;
        for (var current = 0; current <= occurrence; current++)
        {
            index = source.IndexOf(value, index + 1, StringComparison.Ordinal);
            Assert.True(index >= 0, $"Could not find occurrence {occurrence} of '{value}'.");
        }

        var line = 0;
        var lineStart = 0;
        for (var position = 0; position < index; position++)
        {
            if (source[position] == '\n')
            {
                line++;
                lineStart = position + 1;
            }
        }

        return (line, index - lineStart);
    }

    private static QueryRange RangeOf(string source, string value, int occurrence = 0)
    {
        var position = PositionOf(source, value, occurrence);
        return new QueryRange(position.Line, position.Character, position.Line, position.Character + value.Length);
    }

    private static void AssertLocation(
        QueryLocation location,
        string expectedPath,
        string source,
        string value,
        int occurrence)
    {
        Assert.Equal(Path.GetFullPath(expectedPath), location.FilePath);
        Assert.Equal(RangeOf(source, value, occurrence), location.Range);
    }

    private sealed class TemporaryWorkspace : IDisposable
    {
        public TemporaryWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "typescriptcs-core-query",
                label + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string PathOf(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public void Write(string relativePath, string content)
        {
            var path = PathOf(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
