using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class VueControlFlowClusterRegressionTests
{
    [Fact]
    public void NestedUnionAliasDiscriminantNarrowsOuterProperty()
    {
        const string source = """
            enum Kind { SIMPLE, COMPOUND, ARRAY }
            interface A { type: Kind.SIMPLE; a: number }
            interface B { type: Kind.COMPOUND; b: string }
            interface C { type: Kind.ARRAY; c: boolean }
            type AB = A | B
            type All = C | AB
            interface Holder { value: All }
            function read(h: Holder): number {
              if (h.value.type === Kind.SIMPLE) return h.value.a
              return 0
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void NestedUnionAliasStillRejectsOppositeMember()
    {
        const string source = """
            enum Kind { SIMPLE, COMPOUND, ARRAY }
            interface A { type: Kind.SIMPLE; a: number }
            interface B { type: Kind.COMPOUND; b: string }
            interface C { type: Kind.ARRAY; c: boolean }
            type AB = A | B
            type All = C | AB
            interface Holder { value: All }
            function read(h: Holder): string {
              if (h.value.type === Kind.SIMPLE) return h.value.b
              return ''
            }
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'b' does not exist on type 'A'.", diagnostic.Message);
    }

    [Fact]
    public void IndexedTypeGuardComposesWithEarlierDiscriminantNarrowing()
    {
        const string source = """
            enum Kind { ELEMENT, COMMENT }
            interface Component { type: Kind.ELEMENT; component: true }
            interface Plain { type: Kind.ELEMENT; plain: true }
            interface SlotNode { type: Kind.ELEMENT; slot: true }
            interface Template { type: Kind.ELEMENT; template: true }
            type ElementNode = Component | Plain | SlotNode | Template
            interface Comment { type: Kind.COMMENT }
            type Child = ElementNode | Comment
            declare function isSlot(x: Child): x is SlotNode
            function first(xs: Child[]): Component | Plain | Template | null {
              return xs.length === 1 && xs[0].type === Kind.ELEMENT && !isSlot(xs[0])
                ? xs[0]
                : null
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void IndexedTypeGuardDoesNotHideUnguardedSlotMember()
    {
        const string source = """
            enum Kind { ELEMENT, COMMENT }
            interface Component { type: Kind.ELEMENT; component: true }
            interface Plain { type: Kind.ELEMENT; plain: true }
            interface SlotNode { type: Kind.ELEMENT; slot: true }
            interface Template { type: Kind.ELEMENT; template: true }
            type ElementNode = Component | Plain | SlotNode | Template
            interface Comment { type: Kind.COMMENT }
            type Child = ElementNode | Comment
            function first(xs: Child[]): Component | Plain | Template | null {
              return xs.length === 1 && xs[0].type === Kind.ELEMENT ? xs[0] : null
            }
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains(
            "Type 'ElementNode' is not assignable to type 'Component | Plain | Template | null'.",
            diagnostic.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void PartialUnionPropertyNarrowingKeepsMissingPropertyDiagnostics()
    {
        const string source = """
            interface X { a?: number }
            interface Y { b: string }
            function check(u: X | Y): void {
              if (u.a !== undefined) u.a.toFixed()
            }
            """;

        Assert.Equal([2339, 2339], Codes(TestCompiler.CompileDiagnostics(source)));
    }

    [Fact]
    public void AliasedEnumDiscriminantConditionNarrowsNullableUnion()
    {
        const string source = """
            enum Kind { ATTRIBUTE, DIRECTIVE }
            interface Attr { type: Kind.ATTRIBUTE; value: string }
            interface Dir { type: Kind.DIRECTIVE; exp?: string }
            declare function findProp(): Attr | Dir | undefined
            function write(): void {
              const keyProp = findProp()
              const isDirKey = keyProp && keyProp.type === Kind.DIRECTIVE
              if (isDirKey) keyProp.exp = 'x'
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void AliasedEnumDiscriminantConditionKeepsFalseBranchDiagnostics()
    {
        const string source = """
            enum Kind { ATTRIBUTE, DIRECTIVE }
            interface Attr { type: Kind.ATTRIBUTE; value: string }
            interface Dir { type: Kind.DIRECTIVE; exp?: string }
            declare function findProp(): Attr | Dir | undefined
            function write(): void {
              const keyProp = findProp()
              const isDirKey = keyProp && keyProp.type === Kind.DIRECTIVE
              if (!isDirKey) keyProp.exp = 'x'
            }
            """;

        Assert.Equal([18048, 2339], Codes(TestCompiler.CompileDiagnostics(source)));
    }

    [Fact]
    public void UnionTupleIndexNarrowingPersistsInGuardedBranches()
    {
        const string source = """
            type Mods = Partial<Record<string, boolean>>
            const EMPTY: { readonly [key: string]: any } = {}
            type Entry = [object] | [object, any] | [object, any, any] | [object, any, any, Mods]
            function modifiers(entries: Entry[], i: number): Mods {
              const entry = entries[i]
              const value = entry[3] === undefined ? EMPTY : entry[3]
              if (entry[3] !== undefined) {
                const direct: Mods = entry[3]
                void direct
              }
              const binding: { modifiers: Mods } = { modifiers: value }
              return binding.modifiers
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void UnionTupleIndexNarrowingDoesNotEscapeOrEraseElementType()
    {
        const string source = """
            type Mods = Partial<Record<string, boolean>>
            type Entry = [object] | [object, any] | [object, any, any] | [object, any, any, Mods]
            function inspect(entries: Entry[], i: number): void {
              const entry = entries[i]
              const outside: Mods = entry[3]
              if (entry[3] !== undefined) {
                const wrong: number = entry[3].flag
              }
            }
            """;

        Assert.Equal(
            [(5, 2322), (7, 2322)],
            TestCompiler.CompileDiagnosticsWithLineCode(source).Select(static d => (d.Line, d.Code)));
    }

    [Fact]
    public void ImportedUniqueSymbolComparisonNarrowsElseBranch()
    {
        var diagnostics = CompileProject(
            ("defs.ts", """
                export enum T { V = 0, C = 1 }
                export const M: unique symbol = Symbol()
                export const S: unique symbol = Symbol()
                export interface Call { type: T.C; callee: string | symbol }
                export interface VNode { type: T.V }
                export interface Slot extends Call { callee: typeof S }
                export interface Memo extends Call { callee: typeof M; payload: number }
                export type Block = VNode | Slot
                """),
            ("index.ts", """
                import { T, M, type Block, type Memo, type Slot, type VNode } from './defs'
                export function unwrap(node: Block | Memo): VNode | Slot {
                  if (node.type === T.C && node.callee === M) return { type: T.V }
                  return node
                }
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void ImportedUniqueSymbolComparisonStillRejectsWrongTrueBranch()
    {
        var diagnostics = CompileProject(
            ("defs.ts", """
                export enum T { V = 0, C = 1 }
                export const M: unique symbol = Symbol()
                export const S: unique symbol = Symbol()
                export interface Call { type: T.C; callee: string | symbol }
                export interface VNode { type: T.V }
                export interface Slot extends Call { callee: typeof S }
                export interface Memo extends Call { callee: typeof M; payload: number }
                export type Block = VNode | Slot
                """),
            ("index.ts", """
                import { T, M, type Block, type Memo, type Slot, type VNode } from './defs'
                export function unwrap(node: Block | Memo): VNode | Slot {
                  if (node.type === T.C && node.callee === M) return node
                  return node
                }
                """));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("Memo", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WideOverlappingDescendantPropertiesDoNotFilterNestedUnion()
    {
        const string source = """
            interface A { y: string | number }
            interface B { y: string | boolean }
            interface C { y: boolean | number }
            type AB = A | B
            type All = C | AB
            interface H { x: All }

            function singleTypeof(h: H): void {
              if (typeof h.x.y === "string") {
                const b: B = h.x
              }
            }

            function unionTypeof(h: H): void {
              if (typeof h.x.y === "string" || typeof h.x.y === "boolean") {
                const b: B = h.x
              }
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal([2322, 2322], Codes(diagnostics));
        Assert.All(
            diagnostics,
            static diagnostic => Assert.Contains("is not assignable to type 'B'", diagnostic.Message, StringComparison.Ordinal));
        Assert.Equal(
            [(10, 2322), (16, 2322)],
            TestCompiler.CompileDiagnosticsWithLineCode(source).Select(static d => (d.Line, d.Code)));
    }

    [Fact]
    public void LiteralDiscriminantDescendantStillNarrowsNestedUnion()
    {
        const string source = """
            interface LA { kind: "a"; a: number }
            interface LB { kind: "b"; b: number }
            interface LC { kind: "c"; c: number }
            interface H { x: LC | LA | LB }
            function narrow(h: H): LA | LB {
              if (h.x.kind === "a" || h.x.kind === "b") return h.x
              return { kind: "a", a: 0 }
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void ContradictorySecondDescendantGuardReachesNeverAndValidPathsStayClean()
    {
        const string source = """
            interface A { kind: "a"; sub: "x"; a: number }
            interface B { kind: "b"; sub: "y"; sub2: string }
            interface C { kind: "c"; sub: "z"; c: boolean }
            type All = A | B | C
            interface H { x: All }
            function invalid(h: H): number {
              if (h.x.kind === "a" && h.x.sub === "y") return h.x.a
              return 0
            }
            function validKindFirst(h: H): number {
              if (h.x.kind === "a" && h.x.sub === "x") return h.x.a
              return 0
            }
            function validSubFirst(h: H): number {
              if (h.x.sub === "x" && h.x.kind === "a") return h.x.a
              return 0
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal([2367, 2339], Codes(diagnostics));
        Assert.Contains("no overlap", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("does not exist on type 'never'", diagnostics[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DescendantContradictionMatrixCoversAliasesOrderEnumAndBoolean()
    {
        const string source = """
            interface A { kind: "a"; sub: "x"; a: number }
            interface B { kind: "b"; sub: "y"; sub2: string }
            interface C { kind: "c"; sub: "z"; c: boolean }
            type AB = A | B
            type Nested = C | AB
            interface HN { x: Nested }
            function nestedInvalid(h: HN): number {
              if (h.x.kind === "a" && h.x.sub === "y") return h.x.a
              return 0
            }
            function nestedValid(h: HN): number {
              if (h.x.kind === "a" && h.x.sub === "x") return h.x.a
              return 0
            }
            function reversedOrder(h: HN): string | null {
              if (h.x.sub === "y" && h.x.kind === "a") return h.x.sub2
              return null
            }
            enum EK { A, B, C }
            enum ES { X, Y, Z }
            interface EA { kind: EK.A; sub: ES.X; a: number }
            interface EB { kind: EK.B; sub: ES.Y; b: string }
            interface EC { kind: EK.C; sub: ES.Z; c: boolean }
            interface EH { x: EA | EB | EC }
            function enumInvalid(h: EH): number {
              if (h.x.kind === EK.A && h.x.sub === ES.Y) return h.x.a
              return 0
            }
            interface BA { flag: true; code: "a"; a: number }
            interface BB { flag: false; code: "b"; b: string }
            interface BC { flag: false; code: "c"; c: boolean }
            interface BH { x: BA | BB | BC }
            function boolInvalid(h: BH): number {
              if (h.x.flag === true && h.x.code === "b") return h.x.a
              return 0
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal([2367, 2339, 2367, 2339, 2367, 2339, 2367, 2339], Codes(diagnostics));
        Assert.Equal(4, diagnostics.Count(static d => d.Code == 2339));
        Assert.All(
            diagnostics.Where(static d => d.Code == 2339),
            static diagnostic => Assert.Contains("does not exist on type 'never'", diagnostic.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void NegatedAliasedEnumConditionKeepsBothUnionMembers()
    {
        const string source = """
            enum Kind { ATTRIBUTE, DIRECTIVE }
            interface Attr { type: Kind.ATTRIBUTE; value: string }
            interface Dir { type: Kind.DIRECTIVE; exp?: string }
            declare function findProp(): Attr | Dir | undefined
            declare function findDefined(): Attr | Dir
            function negatedNonNull(): void {
              const keyProp = findProp()
              const isDirKey = keyProp && keyProp.type === Kind.DIRECTIVE
              if (!isDirKey) keyProp!.value = 'x'
            }
            function negatedNullable(): void {
              const keyProp = findProp()
              const isDirKey = keyProp && keyProp.type === Kind.DIRECTIVE
              if (!isDirKey) keyProp.value = 'x'
            }
            function trueBranch(): void {
              const keyProp = findProp()
              const isDirKey = keyProp && keyProp.type === Kind.DIRECTIVE
              if (isDirKey) keyProp!.exp = 'x'
            }
            function definedNegative(): void {
              const keyProp = findDefined()
              const isDirKey = keyProp.type === Kind.DIRECTIVE
              if (!isDirKey) keyProp.value = 'x'
            }
            function reversedParenthesized(): void {
              const keyProp = findProp()
              const isDirKey = keyProp && (Kind.DIRECTIVE === keyProp.type)
              if (!isDirKey) keyProp.value = 'x'
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal([2339, 18048, 2339, 18048, 2339], Codes(diagnostics));
        Assert.All(
            diagnostics.Where(static d => d.Code == 2339),
            static diagnostic => Assert.Contains("does not exist on type 'Attr | Dir'", diagnostic.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void DescendantNarrowingPreservesIntactAliasDisplay()
    {
        const string source = """
            enum Kind { ELEMENT, COMMENT }
            interface A { type: Kind.ELEMENT; a: true }
            interface B { type: Kind.ELEMENT; b: true }
            interface C { type: Kind.COMMENT; c: true }
            type ElementNode = A | B
            type Child = ElementNode | C
            function direct(xs: Child[]): A | null {
              return xs.length === 1 && xs[0].type === Kind.ELEMENT ? xs[0] : null
            }
            interface E { type: Kind.COMMENT; e: true }
            type Inner = A | B
            type Outer = E | Inner
            function nested(xs: Outer[]): A | null {
              return xs.length === 1 && xs[0].type === Kind.ELEMENT ? xs[0] : null
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal([2322, 2322], Codes(diagnostics));
        Assert.Contains("Type 'ElementNode' is not assignable to type 'A | null'.", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("Type 'Inner' is not assignable to type 'A | null'.", diagnostics[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NonNullAndOptionalChainAliasedConditionsNarrowFalseBranches()
    {
        const string source = """
            enum Kind { ATTRIBUTE, DIRECTIVE }
            interface Attr { type: Kind.ATTRIBUTE; value: string }
            interface Dir { type: Kind.DIRECTIVE; exp?: string }
            type AB = Attr | Dir
            type Reordered = Dir | Attr
            declare function findProp(): AB | undefined
            function nonNullFalse(): void {
              const keyProp = findProp()
              const isDirKey = keyProp && keyProp!.type === Kind.DIRECTIVE
              if (!isDirKey) keyProp!.value = 'x'
            }
            function optionalFalse(): void {
              const keyProp = findProp()
              const isDirKey = keyProp?.type === Kind.DIRECTIVE
              if (!isDirKey) keyProp!.value = 'x'
            }
            function optionalAndFalse(): void {
              const keyProp = findProp()
              const isDirKey = keyProp && keyProp?.type === Kind.DIRECTIVE
              if (!isDirKey) keyProp!.value = 'x'
            }
            function reversedNonNullFalse(): void {
              const keyProp = findProp()
              const isDirKey = keyProp && (Kind.DIRECTIVE === keyProp!.type)
              if (!isDirKey) keyProp!.value = 'x'
            }
            function reorderedOptional(): void {
              const keyProp: Reordered | undefined = findProp()
              const isDirKey = keyProp?.type === Kind.DIRECTIVE
              if (!isDirKey) keyProp!.value = 'x'
            }
            function inlineNonNullFalse(): void {
              const keyProp = findProp()
              if (!(keyProp && keyProp!.type === Kind.DIRECTIVE)) keyProp!.value = 'x'
            }
            function nonNullTrue(): void {
              const keyProp = findProp()
              const isDirKey = keyProp && keyProp!.type === Kind.DIRECTIVE
              if (isDirKey) keyProp!.exp = 'x'
            }
            function optionalTrue(): void {
              const keyProp = findProp()
              const isDirKey = keyProp?.type === Kind.DIRECTIVE
              if (isDirKey) keyProp!.exp = 'x'
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void PlainAndExplicitUndefinedAliasedConditionsStillReportMissingMember()
    {
        const string source = """
            enum Kind { ATTRIBUTE, DIRECTIVE }
            interface Attr { type: Kind.ATTRIBUTE; value: string }
            interface Dir { type: Kind.DIRECTIVE; exp?: string }
            declare function findProp(): Attr | Dir | undefined
            function plainAlias(): void {
              const keyProp = findProp()
              const isDirKey = keyProp && keyProp.type === Kind.DIRECTIVE
              if (!isDirKey) keyProp!.value = 'x'
            }
            function explicitUndefined(): void {
              const keyProp = findProp()
              const isDirKey = keyProp !== undefined && keyProp.type === Kind.DIRECTIVE
              if (!isDirKey) keyProp!.value = 'x'
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);
        Assert.Equal([2339, 2339], Codes(diagnostics));
        Assert.All(
            diagnostics,
            static diagnostic => Assert.Contains("does not exist on type 'Attr | Dir'", diagnostic.Message, StringComparison.Ordinal));
    }

    private static int[] Codes(IReadOnlyList<Diagnostic> diagnostics) =>
        diagnostics.Select(static diagnostic => diagnostic.Code).ToArray();

    private static (int Line, int Column, int Code, string Message)[] CompileProject(
        params (string Path, string Content)[] files)
    {
        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = new Dictionary<string, object?>
            {
                ["target"] = "es2016",
                ["module"] = "esnext",
                ["moduleResolution"] = "bundler",
                ["strict"] = true,
                ["noEmit"] = true,
                ["skipLibCheck"] = true,
            },
            ["files"] = files.Select(static file => file.Path).ToArray(),
        });
        using var project = TemporaryProject.Create(config, files);
        var result = Compiler.CompileProject(ProjectLoader.Load(project.Directory), emit: false);
        return result.Diagnostics
            .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Span.Start)
            .ThenBy(static diagnostic => diagnostic.Code)
            .Select(diagnostic =>
            {
                var file = result.Files.First(candidate => candidate.Source.FilePath == diagnostic.FilePath);
                var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                return (position.Line + 1, position.Character + 1, diagnostic.Code, diagnostic.Message);
            })
            .ToArray();
    }

    private sealed class TemporaryProject(string directory) : IDisposable
    {
        public string Directory { get; } = directory;

        public static TemporaryProject Create(string config, params (string Path, string Content)[] files)
        {
            var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-vue-vflow", Guid.NewGuid().ToString("N"));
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

        public void Dispose() => System.IO.Directory.Delete(Directory, recursive: true);
    }
}
