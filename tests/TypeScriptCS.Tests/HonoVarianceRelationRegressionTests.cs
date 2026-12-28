namespace TypeScriptCS.Tests;

public sealed class HonoVarianceRelationRegressionTests
{
    [Fact]
    public void CallableInterfaceMarkerVariancePreservesHonoGenericRouting()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            interface Env { Variables?: Record<string, unknown> }
            interface Input { in?: {}; out?: {} }

            interface Handler<
              E extends Env,
              M extends string,
              S extends object,
              BasePath extends string,
              CurrentPath extends string = BasePath,
            > {
              <P extends string = CurrentPath, I extends Input = {}, E2 extends Env = E>(
                handler: (c: { env: E2; input: I }) => Response | Promise<Response>
              ): Hono<E & E2, S & Record<P, I>, BasePath, CurrentPath>
              <P extends string, E2 extends Env = E>(
                path: P,
                handler: (c: { env: E2; input: {} }) => Response | Promise<Response>
              ): Hono<E & E2, S & Record<P, {}>, BasePath, CurrentPath>
            }

            class Hono<
              E extends Env,
              S extends object = {},
              BasePath extends string = '/',
              CurrentPath extends string = BasePath,
            > {
              get!: Handler<E, 'get', S, BasePath, CurrentPath>
              routes: { path: string }[] = []
            }

            function filterRoutes<E extends Env>(app: Hono<E>): string[] {
              return app.routes.map((route) => route.path)
            }

            function useRoutes<E extends Env, S extends object, BasePath extends string>(
              app: Hono<E, S, BasePath>
            ): string[] {
              return filterRoutes(app)
            }

            const app = new Hono<{ Variables: { userId: string } }, { users: string[] }, '/api'>()
            const ok: string[] = useRoutes(app)
            const bad: number = useRoutes(app)
            """, strict: true);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.DoesNotContain("variance-", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RecursivePhantomGenericsAreIndependentButObservableRecursionIsCovariant()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            interface GrowSelf<T> { next: GrowSelf<T> }
            interface GrowArray<T> { next: GrowArray<T[]> }
            interface BoxNext<T> { next: BoxNext<T>; value: T }

            declare const selfString: GrowSelf<string>
            const selfNumber: GrowSelf<number> = selfString
            declare const arrayString: GrowArray<string>
            const arrayNumber: GrowArray<number> = arrayString
            declare const boxString: BoxNext<string>
            const boxNumber: BoxNext<number> = boxString
            """, strict: true);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("BoxNext<string>", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MethodCallbackParameterVarianceIsCovariant()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            interface Base { base: string }
            interface Derived extends Base { derived: string }

            interface Callback<T> {
              then<R = T>(onfulfilled?: ((value: T) => R) | null): Callback<R>
            }
            interface CallbackRecursive<T> extends Callback<T> {
              finally(onfinally?: (() => void) | null): CallbackRecursive<T>
            }

            declare const baseCallback: Callback<Base>
            const badCallback: Callback<Derived> = baseCallback
            declare const derivedCallback: Callback<Derived>
            const okCallback: Callback<Base> = derivedCallback
            declare const baseRecursive: CallbackRecursive<Base>
            const badRecursive: CallbackRecursive<Derived> = baseRecursive
            declare const derivedRecursive: CallbackRecursive<Derived>
            const okRecursive: CallbackRecursive<Base> = derivedRecursive
            """, strict: true);

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, static diagnostic => Assert.Equal(2322, diagnostic.Code));
    }

    [Fact]
    public void InvariantCallableGenericFailureKeepsStructuralDiagnosticChain()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            interface Box<T> { value: T }
            interface Handler<E, S> {
              (handler: (c: E) => S): Box<S>
            }
            interface ClassWithHandler<E, S> {
              handle: Handler<E, S>
            }

            declare const source: ClassWithHandler<{}, { a: number }>
            const target: ClassWithHandler<{}, { b: number }> = source
            """, strict: true);

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(2322, diagnostic.Code);
        Assert.Contains("Types of property 'handle'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("Types of parameters 'handler'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CallableMarkerProbeDoesNotLeakSpeculativeDiagnostics()
    {
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Env { Variables: Record<string, unknown> }
            interface EnvA extends Env { Variables: { user: string } }
            interface EnvB extends EnvA { Variables: { user: string; admin: boolean } }
            interface Lookup<E extends Env> {
              <K extends keyof E['Variables']>(key: K): E['Variables'][K]
            }

            declare const lookup: Lookup<EnvB>
            const narrowed: Lookup<EnvA> = lookup
            """, strict: true));
    }

    [Fact]
    public void UnreliableMappedTypeVarianceFallsBackToStructuralRelation()
    {
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Foo { a: number; b: number; bar: string }
            interface ObjectContaining<T> {
              new (sample: Partial<T>): Partial<T>
            }
            interface CallContaining<T> {
              (sample: Partial<T>): Partial<T>
            }

            declare let cafoo: ObjectContaining<{ a: number; foo: number }>
            declare let cfoo: ObjectContaining<Foo>
            cfoo = cafoo
            cafoo = cfoo

            declare let callCafoo: CallContaining<{ a: number; foo: number }>
            declare let callCfoo: CallContaining<Foo>
            callCfoo = callCafoo
            callCafoo = callCfoo
            """, target: "es2015", strict: false));
    }

    [Fact]
    public void RequiredMappedTypeVarianceRejectsNonIdenticalConstructAndCallArguments()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            interface ObjectContaining<T> {
              new (sample: Required<T>): Required<T>
            }
            interface CallContaining<T> {
              (sample: Required<T>): Required<T>
            }
            interface Open { a?: number; b?: number }
            interface Narrow { a?: number }

            declare let objectOpen: ObjectContaining<Open>
            declare let objectNarrow: ObjectContaining<Narrow>
            objectOpen = objectNarrow
            objectNarrow = objectOpen
            declare let callOpen: CallContaining<Open>
            declare let callNarrow: CallContaining<Narrow>
            callOpen = callNarrow
            callNarrow = callOpen
            """, target: "es2015", strict: null);

        Assert.Equal(4, diagnostics.Length);
        Assert.All(diagnostics, static diagnostic =>
            Assert.Contains("Property 'b' is missing", diagnostic.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void InlineRemoveOptionalMappedTypeVarianceRejectsNonIdenticalConstructAndCallArguments()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            interface ObjectContaining<T> {
              new (sample: { [P in keyof T]-?: T[P] }): { [P in keyof T]-?: T[P] }
            }
            interface CallContaining<T> {
              (sample: { [P in keyof T]-?: T[P] }): { [P in keyof T]-?: T[P] }
            }
            interface Open { a?: number; b?: number }
            interface Narrow { a?: number }

            declare let objectOpen: ObjectContaining<Open>
            declare let objectNarrow: ObjectContaining<Narrow>
            objectOpen = objectNarrow
            objectNarrow = objectOpen
            declare let callOpen: CallContaining<Open>
            declare let callNarrow: CallContaining<Narrow>
            callOpen = callNarrow
            callNarrow = callOpen
            """, target: "es2015", strict: null);

        Assert.Equal(4, diagnostics.Length);
        Assert.All(diagnostics, static diagnostic =>
            Assert.Contains("Property 'b' is missing", diagnostic.Message, StringComparison.Ordinal));
    }
}
