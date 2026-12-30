namespace TypeScriptCS.Tests;

// Regression coverage for pinned typescript-go 89d5d5b
// internal/checker/checker.go inferTypeArguments and
// internal/checker/inference.go inferFromTypes / inferFromObjectTypes.
public sealed class FlatReceiverInferenceRegressionTests
{
    [Fact]
    public void FlatInfersArrayReceiverAndPreservesHonoIterationPatterns()
    {
        const string source = """
            type JSXNode = { type: string };
            type SignalChild = { value: unknown };
            type Child =
              | string
              | Promise<string>
              | number
              | JSXNode
              | null
              | undefined
              | boolean
              | SignalChild
              | Child[];
            declare const children: Child[];
            const resolveChildEarly = (child: Child): string => String(child);
            const flat = children.flat();
            const asChildren: Child[] = flat;
            const mapped = flat.map(resolveChildEarly);
            const mappedInline = children.flat().map((child: Child) => child);

            declare const path: string | string[];
            const paths: string[] = [path].flat();
            for (const p of [path].flat()) {
              const text: string = p;
              void text;
            }

            declare const expected: string | string[];
            const normalized = [expected].flat().map((typ: string) => typ.toLowerCase());
            void asChildren; void mapped; void mappedInline; void paths; void normalized;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void GenericMethodInfersReceiverAndDeclaredDefaults()
    {
        const string source = """
            interface ReceiverHelpers {
              identity<A>(this: A): A;
              withDefault<A, D extends number = 1>(this: A, depth?: D): [A, D];
            }
            declare const receiver: string & ReceiverHelpers;
            const identity = receiver.identity();
            const identityOk: string & ReceiverHelpers = identity;
            const withDefault = receiver.withDefault();
            const withDefaultOk: [string & ReceiverHelpers, 1] = withDefault;
            void identityOk; void withDefaultOk;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void FlatStillRejectsIncompatibleElementAndArrayTargets()
    {
        const string source = """
            type Node = string | Node[];
            declare const nodes: Node[];
            const wrongArray: number[] = nodes.flat();
            const wrongElement: string[] = [1, 2].flat();
            void wrongArray; void wrongElement;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([(3, 7, 2322), (4, 7, 2322)], diagnostics.Select(static item => (item.Line, item.Column, item.Code)).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Contains("not assignable to type", diagnostic.Message));
    }

    [Fact]
    public void ConditionalInferUsesArrayElementsAndKeepsNonArrayBranch()
    {
        const string source = """
            type First<T> = T extends ReadonlyArray<infer U> ? U : T;
            declare const arrayFirst: First<Array<string | number>>;
            declare const nonArrayFirst: First<boolean>;
            const okElement: string | number = arrayFirst;
            const badElement: boolean = arrayFirst;
            const okNonArray: boolean = nonArrayFirst;
            const badNonArray: string = nonArrayFirst;
            void okElement; void badElement; void okNonArray; void badNonArray;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([(5, 7, 2322), (7, 7, 2322)], diagnostics.Select(static item => (item.Line, item.Column, item.Code)).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Contains("not assignable to type", diagnostic.Message));
    }
}
