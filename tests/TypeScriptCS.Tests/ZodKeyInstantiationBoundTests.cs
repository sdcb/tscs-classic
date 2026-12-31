using TypeScriptCS.Semantic;

namespace TypeScriptCS.Tests;

public sealed class ZodKeyInstantiationBoundTests
{
    [Fact]
    public void RecursiveConditionalAndPolymorphicThisKeepBoundedDeterministicCaches()
    {
        const string source = """
            interface Internals<out Output = unknown, out Input = unknown> {
              output: Output;
              input: Input;
            }
            type Output<T> = T extends { _zod: { output: any } } ? Required<T["_zod"]>["output"] : unknown;
            type RecursiveOutput<T, Seen extends unknown[] = []> = Seen["length"] extends 6
              ? unknown
              : T extends { _zod: { output: infer O } }
                ? O extends { nested: infer N } ? RecursiveOutput<N, [...Seen, 0]> : O
                : unknown;
            interface SomeType { _zod: Internals<any, any>; }
            interface Base<out Int extends Internals<any, any> = Internals> extends SomeType {
              _zod: Int;
              clone(): this;
              check(fn: (arg: Output<this>) => unknown): this;
              parse(): Output<this>;
              deep(): RecursiveOutput<this>;
              async(): Promise<Output<this>>;
              optional(): ZodOptional<this>;
              nullable(): ZodNullable<this>;
              array(): ZodArray<this>;
              default(value: Output<this>): ZodDefault<this>;
              pipe<B extends SomeType>(out: B): ZodPipe<this, B>;
              promise(): ZodPromise<this>;
            }
            interface _Derived<out Int extends Internals<any, any> = Internals> extends Base<Int> {}
            interface ZodString extends _Derived<Internals<string, unknown>> { min(length: number): this; }
            interface ZodOptional<S extends SomeType = SomeType> extends _Derived<Internals<Output<S> | undefined, Output<S>>> { unwrap(): S; }
            interface ZodNullable<S extends SomeType = SomeType> extends _Derived<Internals<Output<S> | null, Output<S>>> { unwrap(): S; }
            interface ZodArray<S extends SomeType = SomeType> extends _Derived<Internals<Output<S>[], Output<S>[]>> { element: S; }
            interface ZodDefault<S extends SomeType = SomeType> extends _Derived<Internals<Exclude<Output<S>, undefined> | undefined, Output<S> | undefined>> { inner: S; }
            interface ZodPipe<A extends SomeType = SomeType, B extends SomeType = SomeType> extends _Derived<Internals<Output<B>, Output<A>>> { in: A; out: B; }
            interface ZodPromise<S extends SomeType = SomeType> extends _Derived<Internals<Promise<Output<S>>, Output<S>>> { inner: S; }
            interface $constructor<T extends SomeType> { new (): T; init(inst: T): asserts inst is T; }
            declare function $constructor<T extends SomeType>(name: string, initializer: (inst: T) => void): $constructor<T>;
            export const ZodString: $constructor<ZodString> = $constructor("ZodString", (inst) => {
              const a = inst.clone(); const b = inst.parse(); const c = inst.deep();
              const d = inst.async(); const e = inst.optional(); const f = inst.nullable();
              const g = inst.array(); const h = inst.default(b); const i = inst.pipe(inst);
              const j = inst.promise(); const k = inst.check((value) => value);
              void a; void c; void d; void e; void f; void g; void h; void i; void j; void k;
            });
            export const ZodOptional: $constructor<ZodOptional> = $constructor("ZodOptional", (inst) => {
              const a = inst.clone(); const b = inst.parse(); const c = inst.deep();
              const d = inst.async(); const e = inst.optional(); const f = inst.nullable();
              const g = inst.array(); const h = inst.default(b); const i = inst.pipe(inst);
              const j = inst.promise(); const k = inst.check((value) => value);
              void a; void c; void d; void e; void f; void g; void h; void i; void j; void k;
            });
            export const ZodNullable: $constructor<ZodNullable> = $constructor("ZodNullable", (inst) => {
              const a = inst.clone(); const b = inst.parse(); const c = inst.deep();
              const d = inst.async(); const e = inst.optional(); const f = inst.nullable();
              const g = inst.array(); const h = inst.default(b); const i = inst.pipe(inst);
              const j = inst.promise(); const k = inst.check((value) => value);
              void a; void c; void d; void e; void f; void g; void h; void i; void j; void k;
            });
            declare const text: ZodString;
            const optional: ZodOptional<ZodString> = text.optional();
            const nullable: ZodNullable<ZodOptional<ZodString>> = optional.nullable();
            const array: ZodArray<ZodNullable<ZodOptional<ZodString>>> = nullable.array();
            const fallback: ZodDefault<ZodArray<ZodNullable<ZodOptional<ZodString>>>> = array.default([]);
            const pipe: ZodPipe<ZodDefault<typeof array>, ZodString> = fallback.pipe(text);
            const promise: ZodPromise<ZodPipe<typeof fallback, ZodString>> = pipe.promise();
            const output: Promise<string> = promise.parse();
            void output;
            """;

        InstantiationCacheMetrics.Reset();
        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
        var first = (InstantiationCacheMetrics.InterfaceInsertions, InstantiationCacheMetrics.AliasInsertions);

        InstantiationCacheMetrics.Reset();
        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
        var second = (InstantiationCacheMetrics.InterfaceInsertions, InstantiationCacheMetrics.AliasInsertions);

        Assert.Equal(first, second);
        Assert.InRange(first.InterfaceInsertions, 1, 1200);
        Assert.InRange(first.AliasInsertions, 1, 300);
    }

    [Fact]
    public void SameShapeDifferentIdentityNegativeCasesRemainDistinct()
    {
        const string source = """
            interface Shape<out Output> { _zod: { output: Output }; }
            interface A extends Shape<string> { a: true; }
            interface B extends Shape<number> { b: true; }
            type PickOutput<T> = T extends { _zod: { output: infer O } } ? { value: O } : never;
            declare const pickA: PickOutput<A>;
            const wrongPick: PickOutput<B> = pickA;
            type Left<T> = T extends { _zod: { output: infer O } } ? { left: O } : never;
            type Right<T> = T extends { _zod: { output: infer O } } ? { right: O } : never;
            declare const left: Left<A>;
            const wrongAlias: Right<A> = left;
            interface Boxed<T> { value: T; }
            interface Base { boxed(): Boxed<this>; }
            interface MA extends Base { a: 1; }
            interface MB extends Base { b: 1; }
            declare const ma: MA;
            const wrongThis: Boxed<MB> = ma.boxed();
            type Flatten<T> = T extends { next: infer N } ? Flatten<N> : T;
            type One = Flatten<{ next: string }>;
            type Two = Flatten<{ next: { next: number } }>;
            declare const one: One;
            const wrongRecursive: Two = one;
            interface OverA { load(value: string): "A1"; load(value: number): "A2"; }
            interface OverB { load(value: string): "B1"; load(value: number): "B2"; }
            declare const overA: OverA;
            const wrongOverload: OverB = overA;
            void wrongPick; void wrongAlias; void wrongThis; void wrongRecursive; void wrongOverload;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal([2322, 2741, 2322, 2322, 2322], diagnostics.Select(static item => item.Code));
        Assert.Equal([(6, 7), (10, 7), (16, 7), (21, 7), (25, 7)], diagnostics.Select(static item => (item.Line, item.Column)));
    }

    [Fact]
    public void SameNamedDeclarationsInDifferentScopesKeepDistinctInstantiationIdentity()
    {
        const string source = """
            namespace A {
              export interface Node<out O> { value: O; next(): Node<this>; }
              export type Wrapped<T> = T extends Node<infer O> ? O : never;
              export declare const node: Node<string>;
              export const value: Wrapped<typeof node> = "a";
            }
            namespace B {
              export interface Node<out O> { value: O; next(): Node<this>; marker: true; }
              export type Wrapped<T> = T extends Node<infer O> ? O : never;
              export declare const node: Node<number>;
              export const value: Wrapped<typeof node> = 1;
            }
            const wrongNode: B.Node<number> = A.node;
            const wrongValue: B.Wrapped<B.Node<number>> = A.value;
            void wrongNode; void wrongValue;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal([2741, 2322], diagnostics.Select(static item => item.Code));
        Assert.Equal([(13, 7), (14, 7)], diagnostics.Select(static item => (item.Line, item.Column)));
    }

    [Fact]
    public void SameOverloadDeclarationWithDifferentGenericArgumentsKeepsDistinctIdentity()
    {
        const string source = """
            interface Over<T> {
              f(x: T): T;
              f(x: T[]): T[];
            }
            type Boxed<X> = { v: X };
            declare const s: Boxed<Over<string>["f"]>;
            declare const n: Boxed<Over<number>["f"]>;
            const wrongN: Boxed<Over<number>["f"]> = s;
            const wrongS: Boxed<Over<string>["f"]> = n;
            declare const s2: Boxed<Over<string>["f"]>;
            declare const n2: Boxed<Over<number>["f"]>;
            const rightS: Boxed<Over<string>["f"]> = s2;
            const rightN: Boxed<Over<number>["f"]> = n2;
            void wrongN; void wrongS; void rightS; void rightN;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal([2322, 2322], diagnostics.Select(static item => item.Code));
        Assert.Equal([(8, 7), (9, 7)], diagnostics.Select(static item => (item.Line, item.Column)));
    }
}
