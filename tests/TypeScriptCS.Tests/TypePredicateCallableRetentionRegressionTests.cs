namespace TypeScriptCS.Tests;

public sealed class TypePredicateCallableRetentionRegressionTests
{
    [Fact]
    public void FunctionGuardRetainsCallableIntersectionInPluginUnion()
    {
        const string source = """
            declare function isFunction(value: unknown): value is Function;

            type Install = (app: { mounted: boolean }, ...options: any[]) => any;
            type ObjectPlugin = { install: Install };
            type FunctionPlugin = Install & Partial<ObjectPlugin>;
            type Plugin = FunctionPlugin | ObjectPlugin;

            export function install(plugin: Plugin, app: { mounted: boolean }): void {
              if (isFunction(plugin)) {
                plugin(app);
              }
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void FunctionGuardRetainsPluginSignatureInsteadOfSwallowingArityError()
    {
        const string source = """
            declare function isFunction(value: unknown): value is Function;

            type Install = (app: { mounted: boolean }, ...options: any[]) => any;
            type ObjectPlugin = { install: Install };
            type FunctionPlugin = Install & Partial<ObjectPlugin>;
            type Plugin = FunctionPlugin | ObjectPlugin;

            export function badCall(plugin: Plugin, app: { mounted: boolean }): void {
              if (isFunction(plugin)) {
                plugin(app, { extra: true });
                plugin();
              }
            }
            """;

        Assert.Equal(
            [(11, 2555, "Expected at least 1 arguments, but got 0.")],
            TestCompiler.CompileDiagnosticsWithLineCode(source));
    }

    [Fact]
    public void FunctionGuardRetainsCallableIntersectionSignatureAndChecksArguments()
    {
        const string source = """
            declare function isFunction(value: unknown): value is Function;

            type Hybrid = ((input: string) => number) & { tag: string };

            export function keepSignature(value: Hybrid): void {
              if (isFunction(value)) {
                const good: number = value('ok');
                const bad: number = value(1);
                const asGetter: () => unknown = value;
                void good;
                void bad;
                void asGetter;
              }
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, sortByFile: false);
        Assert.Equal([8, 9], diagnostics.Select(static diagnostic => diagnostic.Line));
        Assert.Equal([2345, 2322], diagnostics.Select(static diagnostic => diagnostic.Code));
        Assert.Equal(
            "Argument of type 'number' is not assignable to parameter of type 'string'.",
            diagnostics[0].Message);
        Assert.StartsWith(
            "Type 'Hybrid' is not assignable to type '() => unknown'.",
            diagnostics[1].Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void NegatedRefGuardKeepsAnyInUnionForFunctionPredicate()
    {
        const string source = """
            interface Ref<T = any> { value: T }
            type MaybeRef<T = any> = T | Ref<T>;
            declare function isRef<T>(value: Ref<T> | unknown): value is Ref<T>;
            declare function isFunction(value: unknown): value is Function;

            class GetterRef<T> {
              value = undefined as T;
              constructor(private readonly getter: () => T) {}
            }

            function toRef(source: Record<PropertyKey, any> | MaybeRef, extra?: unknown): Ref {
              if (isRef(source)) {
                return source;
              } else if (isFunction(source)) {
                return new GetterRef(source);
              }
              return { value: extra };
            }

            export { toRef };
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void RecordOnlySourceStillRejectsFunctionAsGetter()
    {
        const string source = """
            interface Ref<T = any> { value: T }
            declare function isFunction(value: unknown): value is Function;

            class GetterRef<T> {
              value = undefined as T;
              constructor(private readonly getter: () => T) {}
            }

            function toRef(source: Record<PropertyKey, any>): unknown {
              if (isFunction(source)) {
                return new GetterRef(source);
              }
              return null;
            }

            export { toRef };
            """;

        Assert.Equal(
            [(11, 2345, "Argument of type 'Function' is not assignable to parameter of type '() => unknown'.\n  Type 'Function' provides no match for the signature '(): unknown'.")],
            TestCompiler.CompileDiagnosticsWithLineCode(source));
    }

    [Fact]
    public void CallableIntersectionPredicateUsesTargetOptionalProperties()
    {
        const string source = """
            type A = (() => void) & { tag: 1 };
            type B = (() => void) & { tag: 1; extra?: 1 };
            declare const a: A;
            declare function isB(x: unknown): x is B;

            if (isB(a)) {
              a.extra;
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void CallableIntersectionPredicateStillRejectsPropertiesMissingFromTarget()
    {
        const string source = """
            type A = (() => void) & { tag: 1 };
            type B = (() => void) & { tag: 1; extra?: 1 };
            declare const a: A;
            declare function isB(x: unknown): x is B;

            if (isB(a)) {
              a.extra;
              a.missing;
            }
            """;

        Assert.Equal(
            [(8, 2339, "Property 'missing' does not exist on type 'B'.")],
            TestCompiler.CompileDiagnosticsWithLineCode(source));
    }
}


