namespace TypeScriptCS.Tests;

public sealed class PolymorphicThisOverloadHolderRegressionTests
{
    [Fact]
    public void OverloadedPolymorphicThisBindsToReceiverInsteadOfOverloadHolder()
    {
        const string source = """
            interface Box<T> {
              value: T;
            }

            interface Base {
              wrap(value: string): Box<this>;
              wrap(value: number): Box<this>;
            }

            interface Derived extends Base {
              marker: string;
            }

            declare const derived: Derived;
            const asBase: Base = derived;
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));
    }

    [Fact]
    public void GenericDefaultOverloadsPreservePolymorphicThisReceiver()
    {
        const string source = """
            interface $ZodTypeInternals<out O = unknown, out I = unknown> {
              output: O;
              input: I;
            }

            type input<T> = T extends { _zod: { input: any } }
              ? Required<T["_zod"]>["input"]
              : unknown;
            type output<T> = T extends { _zod: { output: any } }
              ? Required<T["_zod"]>["output"]
              : unknown;
            type NoUndefined<T> = T extends undefined ? never : T;

            interface Standard<T> {
              input: input<T>;
              output: output<T>;
            }

            interface $ZodType<
              O = unknown,
              I = unknown,
              Internals extends $ZodTypeInternals<O, I> = $ZodTypeInternals<O, I>,
            > {
              _zod: Internals;
              "~standard": Standard<this>;
            }

            interface ZodType<
              out O = unknown,
              out I = unknown,
              out Internals extends $ZodTypeInternals<O, I> = $ZodTypeInternals<O, I>,
            > extends $ZodType<O, I, Internals> {
              default(def: output<this>): ZodDefault<this>;
              default(def: () => NoUndefined<output<this>>): ZodDefault<this>;
            }

            interface _ZodType<out Internals extends $ZodTypeInternals = $ZodTypeInternals>
              extends ZodType<any, any, Internals> {}

            type SomeType = { _zod: $ZodTypeInternals<any, any> };

            interface $ZodStringInternals<Input> extends $ZodTypeInternals<string, Input> {}
            interface $ZodString<Input = unknown> extends _ZodType<$ZodStringInternals<Input>> {}
            interface _ZodString<T extends $ZodStringInternals<unknown> = $ZodStringInternals<unknown>>
              extends _ZodType<T> {
              min(): this;
            }

            interface $ZodDefaultInternals<T extends SomeType = $ZodType>
              extends $ZodTypeInternals<NoUndefined<output<T>>, input<T> | undefined> {}
            interface $ZodDefault<T extends SomeType = $ZodType> extends $ZodType {
              _zod: $ZodDefaultInternals<T>;
            }
            interface ZodDefault<T extends SomeType = $ZodType>
              extends _ZodType<$ZodDefaultInternals<T>>, $ZodDefault<T> {
              unwrap(): T;
            }

            interface $constructor<T, D = unknown> {
              init(inst: T, def: D): void;
            }

            declare const ZodType: $constructor<ZodType>;
            declare const _ZodString: $constructor<_ZodString>;

            export const init = (inst: _ZodString, def: unknown) => {
              ZodType.init(inst, def);
            };
            """;

        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true));
    }

    [Fact]
    public void OverloadedPolymorphicThisStillReportsReturnMismatch()
    {
        const string source = """
            interface Box<T> {
              value: T;
            }

            interface Source {
              wrap(value: string): Box<this>;
              wrap(value: number): Box<this>;
            }

            interface Target {
              wrap(value: string): Box<string>;
              wrap(value: number): Box<string>;
            }

            declare const source: Source;
            const target: Target = source;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(16, diagnostic.Line);
        Assert.Equal(7, diagnostic.Column);
        Assert.Contains("Box<Source>", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("Box<string>", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OverloadedPolymorphicThisStillReportsParameterMismatch()
    {
        const string source = """
            interface Source {
              wrap(value: string): this;
              wrap(value: number): this;
            }

            interface Target {
              wrap(value: string): this;
              wrap(value: boolean): this;
            }

            declare const source: Source;
            const target: Target = source;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(12, diagnostic.Line);
        Assert.Equal(7, diagnostic.Column);
        Assert.Contains("boolean", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("string", diagnostic.Message, StringComparison.Ordinal);
    }
}
