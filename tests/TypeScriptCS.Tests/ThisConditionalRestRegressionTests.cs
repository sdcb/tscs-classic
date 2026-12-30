namespace TypeScriptCS.Tests;

public sealed class ThisConditionalRestRegressionTests
{
    [Fact]
    public void ConditionalRestDoesNotLeakFalseTs2526ForLegalPolymorphicThis()
    {
        const string source = """
            interface Registry {
              _schema: unknown;
              _meta: unknown;
            }
            type replace<M, S> = M;
            interface Schema<
              out Output = unknown,
              out Input = unknown,
              out Internals extends { output: Output; input: Input } = { output: Output; input: Input },
            > {
              register<R extends Registry>(
                registry: R,
                ...meta: this extends R["_schema"]
                  ? undefined extends R["_meta"]
                    ? [replace<R["_meta"], this>?]
                    : [replace<R["_meta"], this>]
                  : ["Incompatible schema"]
              ): this;
            }
            interface Child extends Schema {}
            declare const value: Schema<string>;

            interface ConditionalRest<R extends { a: unknown }> {
              method(...args: this extends R["a"] ? [this] : [never]): void;
            }
            interface InferRest {
              method(...args: unknown extends infer U ? [this] : [this]): void;
            }
            interface NestedGeneric<T> {
              method(...args: T extends infer U ? [Array<this>] : [this]): void;
            }
            class ClassConditional<R extends { a: unknown }> {
              method(...args: this extends R["a"] ? Array<this> : [never]): void {}
            }
            interface CallbackProperty<R extends { a: unknown }> {
              callback: (...args: this extends R["a"] ? [this] : [never]) => void;
            }
            interface ConditionalCall<R extends { a: unknown }> {
              (...args: this extends R["a"] ? [this] : [never]): void;
            }
            const ClassExpression = class<R extends { a: unknown }> {
              method(...args: this extends R["a"] ? [this] : [never]): void {}
            };
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));
    }

    [Fact]
    public void ConditionalRestStillReportsIllegalStandaloneThis()
    {
        var cases = new (string Source, (int Line, int Column, int Code)[] Expected)[]
        {
            (
                "type Alias = { m(...args: this extends object ? string : [this]): void; };",
                [(1, 27, 2526), (1, 59, 2526)]),
            (
                "const ExprStatic = class { static m(...args: this extends object ? [this] : [never]) {} };",
                [(1, 46, 2526), (1, 69, 2526)]),
            (
                "function fn(...args: this extends object ? [this] : [never]) {}",
                [(1, 22, 2526), (1, 45, 2526)]),
            (
                "class Ctor { constructor(...args: this extends object ? [this] : [never]) {} }",
                [(1, 35, 2526), (1, 58, 2526)]),
            (
                "const obj = { m(...args: this extends object ? [this] : [never]) {} };",
                [(1, 26, 2526), (1, 49, 2526)]),
            (
                "const arrow = (...args: this extends object ? [this] : [never]) => {};",
                [(1, 25, 2526), (1, 48, 2526)]),
            (
                "class C { static { const f = (...args: unknown extends infer U ? unknown extends infer V ? [this] : [never] : [never]) => {}; } }",
                [(1, 93, 2526)]),
            (
                "class C { @(((...args: unknown extends infer U ? unknown extends infer V ? [this] : [never] : [never]) => 0) as any) m() {} }",
                [(1, 77, 2526)]),
            (
                "class C { @(((...args: unknown extends infer U ? unknown extends infer V ? [this] : [never] : [never]) => 0) as any) p = 1; }",
                [(1, 77, 2526)]),
            (
                "class C { @(((...args: unknown extends infer U ? unknown extends infer V ? [this] : [never] : [never]) => 0) as any) get p() { return 1; } }",
                [(1, 77, 2526)]),
            (
                "class C { [([0, ((...args: unknown extends infer U ? unknown extends infer V ? [this] : [never] : [never]) => 0)] as any)]() {} }",
                [(1, 81, 2526)]),
            (
                "interface I { [([0, ((...args: unknown extends infer U ? unknown extends infer V ? [this] : [never] : [never]) => 0)] as any)]: void; }",
                [(1, 85, 2526)]),
        };

        foreach (var (source, expected) in cases)
        {
            var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
            Assert.Equal(
                expected,
                diagnostics
                    .Where(static diagnostic => diagnostic.Code == 2526)
                    .Select(static diagnostic =>
                        (diagnostic.Line, diagnostic.Column, diagnostic.Code))
                    .ToArray());
        }
    }

    [Fact]
    public void NestedInterfaceComputedNameKeepsOuterInterfaceThis()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            interface I {
              m(): {
                [([0, ((...args: unknown extends infer U
                  ? unknown extends infer V ? [this] : [never]
                  : [never]) => 0)] as any)]: number;
              };
            }
            """, strict: true);

        Assert.DoesNotContain(diagnostics, static diagnostic => diagnostic.Code == 2526);
    }

    [Fact]
    public void RestArrayDiagnosticStillReportsOutsideGrammarSuppression()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            "interface BadRest { m(...args: this extends object ? string : [this]): void; }",
            strict: true);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2370, diagnostic.Code);
        Assert.Contains("rest parameter must be of an array type", diagnostic.Message, StringComparison.OrdinalIgnoreCase);
    }
}
