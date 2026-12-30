namespace TypeScriptCS.Tests;

public sealed class ArrayWeakIntersectionRegressionTests
{
    [Fact]
    public void ArrayAndTupleIntersectionsRelateWeakOptionalObjectMembers()
    {
        const string source = """
            interface VNode { n: number }
            declare const array: VNode[];
            declare const readonlyArray: readonly VNode[];
            declare const tuple: [VNode];
            declare const strings: string[];
            declare const tupleUndefined: [undefined];

            const optionalMissing: VNode[] & { hasOnce?: boolean } = array;
            const readonlyOptionalMissing: readonly VNode[] & { hasOnce?: boolean } = readonlyArray;
            const tupleOptionalMissing: [VNode] & { hasOnce?: boolean } = tuple;
            const compatibleLength: VNode[] & { length?: number } = array;
            const compatiblePush: VNode[] & { push?: (...items: VNode[]) => number } = array;
            const readonlyMissingMember: readonly VNode[] & { push?: number } = readonlyArray;
            const numericOptional: string[] & { 0?: number } = strings;
            const tupleOptionalUndefined: [undefined] & { 0?: number } = tupleUndefined;
            const compatibleObjectPrototype: string[] & { toString?: () => string } = strings;

            void optionalMissing;
            void readonlyOptionalMissing;
            void tupleOptionalMissing;
            void compatibleLength;
            void compatiblePush;
            void readonlyMissingMember;
            void numericOptional;
            void tupleOptionalUndefined;
            void compatibleObjectPrototype;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void RendererStyleIntersectionWriteKeepsNonNullNarrowing()
    {
        const string source = """
            interface VNode { n: number }
            interface Wrapper { dynamicChildren: (VNode[] & { hasOnce?: boolean }) | null }
            declare let n2: Wrapper;
            declare const EMPTY_ARR: readonly never[];

            function patch() {
              if (n2.dynamicChildren) {
                if (n2.dynamicChildren === (EMPTY_ARR as any)) {
                  n2.dynamicChildren = [];
                }
                n2.dynamicChildren.hasOnce = true;
              }
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void WeakIntersectionStillRejectsIncompatibleOrMissingMembers()
    {
        const string source = """
            interface VNode { n: number }
            declare const array: VNode[];
            declare const strings: string[];
            declare const tupleString: [string];

            const incompatiblePush: VNode[] & { push?: number } = array;
            const incompatibleLength: VNode[] & { length?: string } = array;
            const missingRequired: VNode[] & { hasOnce: boolean } = array;
            const directWeak: { hasOnce?: boolean } = array;
            const incompatibleTupleIndex: [string] & { 0?: number } = tupleString;
            const incompatibleObjectPrototype: string[] & { toString?: number } = strings;
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);

        Assert.Equal(6, diagnostics.Count);
        Assert.All(diagnostics.Take(3), static diagnostic => Assert.Equal(2322, diagnostic.Code));
        Assert.Contains(diagnostics[3].Code, new[] { 2322, 2559 });
        Assert.All(diagnostics.Skip(4), static diagnostic => Assert.Equal(2322, diagnostic.Code));
        Assert.Contains("push?: number", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("length?: string", diagnostics[1].Message, StringComparison.Ordinal);
        Assert.Contains("hasOnce: boolean", diagnostics[2].Message, StringComparison.Ordinal);
        Assert.Contains("0?: number", diagnostics[4].Message, StringComparison.Ordinal);
        Assert.Contains("toString?: number", diagnostics[5].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TargetIntersectionStateDoesNotLeakIntoNestedWeakRelations()
    {
        const string source = """
            interface Weak { a?: number }
            interface Other { b: number }
            declare const array: Other[];
            declare const object: { p: Other };

            const nestedArray: Weak[] & { extra?: boolean } = array;
            const nestedProperty: { p: Weak } & { extra?: boolean } = object;
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(source);

        Assert.Equal(2, diagnostics.Count);
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
        Assert.All(
            diagnostics,
            static diagnostic => Assert.Contains("no properties in common", diagnostic.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void TargetIntersectionStatePropagatesThroughSignatureRelations()
    {
        const string source = """
            interface Weak { a?: number }
            interface Other { b: number }
            interface CallableWeak { (): Weak }
            interface CallableOther { (): Other }
            interface ConstructWeak { new (): Weak }
            interface ConstructOther { new (): Other }
            declare const fn: () => Other;
            declare const nestedFn: () => { p: Other };
            declare const ctor: new () => Other;
            declare const weakParam: (x: Weak) => void;
            declare const callable: CallableOther;
            declare const constructable: ConstructOther;

            const returnWeak: (() => Weak) & { extra?: boolean } = fn;
            const returnNested: (() => { p: Weak }) & { extra?: boolean } = nestedFn;
            const constructWeak: (new () => Weak) & { extra?: boolean } = ctor;
            const parameterFromWeak: ((x: Other) => void) & { extra?: boolean } = weakParam;
            const callableResult: CallableWeak & { extra?: boolean } = callable;
            const constructResult: ConstructWeak & { extra?: boolean } = constructable;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));

        const string negative = """
            interface Weak { a?: number }
            interface Other { b: number }
            declare const otherParam: (x: Other) => void;
            const parameterFromOther: ((x: Weak) => void) & { extra?: boolean } = otherParam;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(negative));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("Property 'b' is missing", diagnostic.Message, StringComparison.Ordinal);
    }
}
