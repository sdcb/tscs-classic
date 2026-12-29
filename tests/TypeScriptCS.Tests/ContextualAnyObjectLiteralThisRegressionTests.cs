namespace TypeScriptCS.Tests;

public sealed class ContextualAnyObjectLiteralThisRegressionTests
{
    [Fact]
    public void AnyAssertionContextualizesObjectLiteralMethodThis()
    {
        Assert.Empty(Compile("""
            const value = <any>{
              method() {
                return this.missing.deep;
              },
            };
            void value;
            """));
    }

    [Fact]
    public void AnyContextFlowsThroughParenthesizedCombinators()
    {
        Assert.Empty(Compile("""
            declare const cond: boolean;
            const selected = <any>(cond
              ? { m() { return this.x; } }
              : { m() { return this.y; } });
            const items = <any>[{ m() { return this.x; } }];
            const nonNull = <any>({ m() { return this.x; } }!);
            void selected;
            void items;
            void nonNull;
            """));
    }

    [Fact]
    public void AnyContextDoesNotLeakIntoNestedObjectLiteralProperties()
    {
        var diagnostic = Assert.Single(Compile("""
            const value = <any>{
              nested: {
                m() {
                  return this.missing;
                },
              },
            };
            void value;
            """));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Contains("Property 'missing' does not exist", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UncontextualizedObjectLiteralKeepsItsOwnThisType()
    {
        var diagnostic = Assert.Single(Compile("""
            const value = {
              x: 1,
              m() {
                return this.missing;
              },
            };
            void value;
            """));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Contains("Property 'missing' does not exist", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ThisTypeContextStillSuppliesObjectLiteralMethodThis()
    {
        var diagnostics = Compile("""
            interface State {
              secret: string;
            }
            const annotated: { get(): string } & ThisType<State> = {
              get() { return this.secret; },
            };
            const asserted = <{ get(): string } & ThisType<State>>{
              get() { return this.missing; },
            };
            void annotated;
            void asserted;
            """);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2339, diagnostic.Code);
        Assert.Contains("type 'State'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ThisTypeAnyStillSuppliesDirectAndNestedObjectLiteralMethodThis()
    {
        Assert.Empty(Compile("""
            const direct = <{ method(): string } & ThisType<any>>{
              method() {
                return this.missing.deep;
              },
            };
            const nested = <{ nested: { method(): string } } & ThisType<any>>{
              nested: {
                method() {
                  return this.missing.deep;
                },
              },
            };
            void direct;
            void nested;
            """));
    }

    [Fact]
    public void ExplicitThisParameterOverridesObjectLiteralContext()
    {
        var diagnostics = Compile("""
            const valid = <any>{
              m(this: { tag: string }) {
                return this.tag.length;
              },
            };
            const invalid = <any>{
              m(this: { tag: string }) {
                return this.missing;
              },
            };
            void valid;
            void invalid;
            """);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2339, diagnostic.Code);
        Assert.Contains("type '{ tag: string; }'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ArrowInsideObjectLiteralMethodCapturesOuterThis()
    {
        var diagnostics = Compile("""
            const valid = <any>{
              m() {
                return () => this.x;
              },
            };
            const invalid = <any>{
              m(this: { x: number }) {
                return () => this.missing;
              },
            };
            void valid;
            void invalid;
            """);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2339, diagnostic.Code);
        Assert.Contains("type '{ x: number; }'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NestedRegularFunctionKeepsItsOwnThis()
    {
        var diagnostics = Compile("""
            const valid = <any>{
              m() {
                return function () {
                  return this.x;
                };
              },
            };
            const own = <any>{
              m() {
                return function (this: { own: number }) {
                  return this.own;
                };
              },
            };
            const invalid = <any>{
              m() {
                return function (this: { own: number }) {
                  return this.missing;
                };
              },
            };
            void valid;
            void own;
            void invalid;
            """);
        Assert.Equal(
            new[]
            {
                (4, 14, 2683),
                (18, 19, 2339),
            },
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Contains("type '{ own: number; }'", diagnostics[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnyAssertionDoesNotContextualizeFunctionExpressionThis()
    {
        var diagnostics = Compile("""
            const implicit = <any>function () {
              return this.x;
            };
            const explicit = <any>function (this: { x: number }) {
              return this.x;
            };
            const invalid = <any>function (this: { x: number }) {
              return this.missing;
            };
            void implicit;
            void explicit;
            void invalid;
            """);
        Assert.Equal(
            new[]
            {
                (2, 10, 2683),
                (8, 15, 2339),
            },
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Contains("type '{ x: number; }'", diagnostics[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TsExpectErrorDirectivesTrackContextualAnyThisDiagnostics()
    {
        var diagnostics = Compile("""
            const consumed = <any>{
              toReversed(self: unknown[]) {
                // @ts-expect-error user code may run in es2016+
                return self.toReversed()
              },
              toSorted(self: unknown[]) {
                // @ts-expect-error user code may run in es2016+
                return self.toSorted()
              },
              toSpliced(self: unknown[]) {
                // @ts-expect-error user code may run in es2016+
                return self.toSpliced()
              },
              unused() {
                // @ts-expect-error contextual object-literal this is any
                return this.missing()
              },
            };
            void consumed;
            """, target: "es2016");
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((15, 5, 2578), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Unused '@ts-expect-error' directive.", diagnostic.Message);
    }

    private static (int Line, int Column, int Code, string Message)[] Compile(
        string source,
        string target = "es2022") =>
        TestCompiler.CompileDiagnosticsWithPositions(source, target: target);
}
