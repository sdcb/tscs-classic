using System.Reflection;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class PolymorphicThisCycleRegressionTests
{
    [Fact]
    public void NestedTypeLiteralThisIsRejectedWhileDirectPolymorphicThisRemainsValid()
    {
        var diagnostics = CompileProject(
            ("index.ts", """
                interface Base {
                  nested: { inner: this }
                  mapped: { [K in keyof this]: this[K] }
                  self: this
                }
                """));

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(("index.ts", 2, 20, 2526),
            (diagnostic.File, diagnostic.Line, diagnostic.Column, diagnostic.Code));
    }

    [Fact]
    public void InheritedStringIndexDoesNotRejectNamedUniqueSymbolProperty()
    {
        var diagnostics = CompileProject(
            ("index.ts", """
                declare const extraSymbol: unique symbol
                interface Base { [key: string]: this }
                interface Leaf extends Base { [extraSymbol]: number }
                declare const v: Leaf
                const indexed = v['key']
                const ok: number = indexed[extraSymbol]
                const bad: string = indexed[extraSymbol]
                const badSelf: { nope: string } = indexed
                void [ok, bad, badSelf]
                """));

        Assert.Equal(
            [("index.ts", 7, 7, 2322), ("index.ts", 8, 7, 2741)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void InvalidHeritageThisReportsTs2526WithoutCascadingValueError()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useLeaf } from './use-leaf'
                export interface Base<T> { value: T; self: this }
                export interface Leaf<T extends number = number> extends Base<this> {
                  extra: T
                  kind: string | Leaf<T> | typeof useLeaf
                }
                """),
            ("use-leaf.ts", """
                import type { Leaf } from './node'
                export const useLeaf = {
                  check(v: Leaf) {
                    const okValue: Leaf = v.value
                    const badValue: number = v.value
                    const okExtra: number = v.self.extra
                    const badExtra: string = v.self.extra
                    return [okValue, badValue, okExtra, badExtra]
                  }
                }
                """));

        Assert.Equal(
            [("node.ts", 3, 63, 2526), ("use-leaf.ts", 7, 11, 2322)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void MergedRenamedInterfaceTypeParametersReportTs2428AndArity()
    {
        var diagnostics = CompileProject(
            ("index.ts", """
                interface Box<T> { value: T }
                interface Box<U> { extra: U }
                declare const box: Box<number>
                """));

        Assert.Equal(
            [("index.ts", 1, 11, 2428), ("index.ts", 2, 11, 2428), ("index.ts", 3, 20, 2314)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void ImportedValueCycleKeepsOwnCallSignatureThisReturn()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useNode } from './use-node'
                export interface Node {
                  (): this
                  kind: string | Node | typeof useNode
                  extra: number
                }
                """),
            ("use-node.ts", """
                import type { Node } from './node'
                export const useNode = {
                  check(v: Node) {
                    const made = v()
                    const ok: number = made.extra
                    const bad: string = made.extra
                    const missing = made.notThere
                    return [ok, bad, missing]
                  }
                }
                """));

        Assert.Equal(
            [("use-node.ts", 6, 11, 2322), ("use-node.ts", 7, 26, 2339)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void ImportedValueCycleKeepsInheritedConstructSignatureThis()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useLeaf } from './use-leaf'
                export interface BaseCtor { new (): this }
                export interface LeafCtor extends BaseCtor {
                  extra: number
                  kind: string | LeafCtor | typeof useLeaf
                }
                """),
            ("use-leaf.ts", """
                import type { LeafCtor } from './node'
                export const useLeaf = {
                  check(v: LeafCtor) {
                    const made = new v()
                    const ok: number = made.extra
                    const bad: string = made.extra
                    const missing = made.notThere
                    return [ok, bad, missing]
                  }
                }
                """));

        Assert.Equal(
            [("use-leaf.ts", 6, 11, 2322), ("use-leaf.ts", 7, 26, 2339)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void ImportedValueCycleKeepsInheritedIndexThisAndKeyofKeys()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useLeaf } from './use-leaf'
                export declare const extraSymbol: unique symbol
                export interface BaseIndex { [key: string]: this }
                export interface Leaf extends BaseIndex {
                  [extraSymbol]: number
                  kind: string | Leaf | typeof useLeaf
                }
                export interface BaseKeys { keys: keyof this }
                export interface LeafKeys extends BaseKeys {
                  extra: number
                  kind: string | LeafKeys | typeof useLeaf
                }
                """),
            ("use-leaf.ts", """
                import { extraSymbol } from './node'
                import type { Leaf, LeafKeys } from './node'
                export const useLeaf = {
                  check(v: Leaf, k: LeafKeys) {
                    const indexed = v['key']
                    const okExtra: number = indexed[extraSymbol]
                    const okSelf: Leaf = indexed
                    const badType: string = indexed[extraSymbol]
                    const badSelf: { nope: string } = indexed
                    const extraKey: 'extra' = 'extra'
                    const okKey: typeof k.keys = extraKey
                    const badNum: number = k.keys
                    return [okExtra, okSelf, badType, badSelf, okKey, badNum]
                  }
                }
                """));

        Assert.Equal(
            [
                ("node.ts", 6, 3, 2411),
                ("use-leaf.ts", 8, 11, 2322),
                ("use-leaf.ts", 9, 11, 2741),
                ("use-leaf.ts", 12, 11, 2322),
            ],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void MergedInterfaceDifferentConstraintsReportTs2428()
    {
        var diagnostics = CompileProject(
            ("index.ts", """
                interface I<T extends string = "a"> { x: T }
                interface I<T extends number = 0> { y: T }
                """));

        Assert.Equal(
            [("index.ts", 1, 11, 2428), ("index.ts", 2, 11, 2428)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void MergedInterfaceDifferentDefaultsReportTs2428()
    {
        var diagnostics = CompileProject(
            ("index.ts", """
                interface I<T = "a"> { x: T }
                interface I<T = 0> { y: T }
                """));

        Assert.Equal(
            [("index.ts", 1, 11, 2428), ("index.ts", 2, 11, 2428)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void MergedInterfaceUsesFirstDeclarationTypeParameterOrder()
    {
        var diagnostics = CompileProject(
            ("index.ts", """
                interface I<T> { x: T }
                interface I<U extends string = string> { y: U }
                declare const value: I<number, string>
                """));

        Assert.Equal(
            [("index.ts", 1, 11, 2428), ("index.ts", 2, 11, 2428)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void MergedInterfaceSameNamedParametersKeepSharedConstraintAndChecks()
    {
        var diagnostics = CompileProject(
            ("index.ts", """
                interface I<T> { x: T }
                interface I<T> { y: T }
                declare const value: I<number>
                const badX: string = value.x
                const badY: string = value.y
                """));

        Assert.Equal(
            [("index.ts", 4, 7, 2322), ("index.ts", 5, 7, 2322)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void ProvisionalKeyOfOwnStringIndexIncludesImplicitNumber()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useLeaf } from './use-leaf'
                export interface Leaf {
                  [key: string]: unknown
                  keys: keyof this
                  kind: string | Leaf | typeof useLeaf
                }
                """),
            ("use-leaf.ts", """
                import type { Leaf } from './node'
                export const useLeaf = {
                  check(v: Leaf) {
                    const okUnion: string | number = v.keys
                    const asString: string = v.keys
                    const asNumber: number = v.keys
                    return [okUnion, asString, asNumber]
                  }
                }
                """));

        Assert.Equal(
            [("use-leaf.ts", 5, 11, 2322), ("use-leaf.ts", 6, 11, 2322)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void ImportedValueCycleKeepsIntersectionHeritageCallSignature()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useLeaf } from './use-leaf'
                type Callable = { (): { extra: number } } & { tag: true }
                export interface Leaf extends Callable {
                  kind: string | Leaf | typeof useLeaf
                }
                """),
            ("use-leaf.ts", """
                import type { Leaf } from './node'
                export const useLeaf = {
                  check(v: Leaf) {
                    const made = v()
                    const bad: string = made.extra
                    const missing = made.notThere
                    return [bad, missing]
                  }
                }
                """));

        Assert.Equal(
            [("use-leaf.ts", 5, 11, 2322), ("use-leaf.ts", 6, 26, 2339)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void ImportedValueCycleKeepsIntersectionHeritageConstructSignature()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useLeaf } from './use-leaf'
                type Constructable = { new (): { extra: number } } & { tag: true }
                export interface Leaf extends Constructable {
                  kind: string | Leaf | typeof useLeaf
                }
                """),
            ("use-leaf.ts", """
                import type { Leaf } from './node'
                export const useLeaf = {
                  check(v: Leaf) {
                    const made = new v()
                    const bad: string = made.extra
                    const missing = made.notThere
                    return [bad, missing]
                  }
                }
                """));

        Assert.Equal(
            [("use-leaf.ts", 5, 11, 2322), ("use-leaf.ts", 6, 26, 2339)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void ProvisionalResolutionIdentitySeparatesGenericArgumentsAndResolverScopes()
    {
        var firstModel = ParseAndCheck("interface Box<T> { (): T }");
        var box = Assert.IsType<InterfaceSymbol>(firstModel.Types["Box"]);
        var secondModel = ParseAndCheck("interface Other { value: number }");
        var other = Assert.IsType<InterfaceSymbol>(secondModel.Types["Other"]);
        var declaration = box.Declaration;
        var parameterName = declaration.TypeParameters[0].Name.Value;
        IReadOnlyDictionary<string, TsType> stringEnvironment =
            new Dictionary<string, TsType> { [parameterName] = PrimitiveType.String };
        IReadOnlyDictionary<string, TsType> numberEnvironment =
            new Dictionary<string, TsType> { [parameterName] = PrimitiveType.Number };

        var enter = typeof(TypeResolver).GetMethod(
            "TryEnterProvisionalInterfaceResolution",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        var exit = typeof(TypeResolver).GetMethod(
            "ExitProvisionalInterfaceResolution",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var kindType = typeof(TypeResolver).GetNestedType(
            "ProvisionalInterfaceResolutionKind",
            BindingFlags.NonPublic)!;
        var callKind = Enum.Parse(kindType, "CallSignatures");

        bool TryEnter(TypeResolver resolver, IReadOnlyDictionary<string, TsType> environment, out object? frame)
        {
            var arguments = new object?[] { callKind, declaration, environment, null };
            var result = (bool)enter.Invoke(resolver, arguments)!;
            frame = arguments[3];
            return result;
        }

        void Exit(object? frame)
        {
            if (frame is not null)
            {
                _ = exit.Invoke(null, [frame]);
            }
        }

        var framesToExit = new List<object?>();
        try
        {
            Assert.True(TryEnter(box.Resolver, stringEnvironment, out var first));
            framesToExit.Add(first);
            Assert.True(TryEnter(box.Resolver, numberEnvironment, out var nestedDifferentArguments));
            framesToExit.Add(nestedDifferentArguments);
            Assert.False(TryEnter(box.Resolver, numberEnvironment, out _));

            Exit(nestedDifferentArguments);
            Assert.True(TryEnter(box.Resolver, numberEnvironment, out var reentered));
            framesToExit.Add(reentered);
            Exit(reentered);

            Assert.True(TryEnter(other.Resolver, stringEnvironment, out var otherResolver));
            framesToExit.Add(otherResolver);
        }
        finally
        {
            for (var i = framesToExit.Count - 1; i >= 0; i--)
            {
                Exit(framesToExit[i]);
            }
        }
    }

    [Fact]
    public void MergedInterfaceLaterDefaultCountsTowardMinimumArity()
    {
        var diagnostics = CompileProject(
            ("index.ts", """
                interface I<T, U> {}
                interface I<T, U = string> {}
                interface I<T> {}
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void MergedInterfaceLaterConstraintBecomesSharedTarget()
    {
        var diagnostics = CompileProject(
            ("index.ts", """
                interface I<T> {}
                interface I<T extends string> {}
                interface I<T extends number> {}
                """));

        Assert.Equal(
            [("index.ts", 1, 11, 2428), ("index.ts", 2, 11, 2428), ("index.ts", 3, 11, 2428)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void MergedInterfaceLaterConstraintAppliesToTypeArgument()
    {
        var diagnostics = CompileProject(
            ("index.ts", """
                interface I<T> { t: T }
                interface I<T extends string> { t: T }
                declare const bad: I<number>
                """));

        Assert.Equal(
            [("index.ts", 3, 22, 2344)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void MergedInterfaceLaterDefaultAppliesToInstantiation()
    {
        var diagnostics = CompileProject(
            ("index.ts", """
                interface I<T, U> { t: T }
                interface I<T, U = string> { u: U }
                interface I<T> {}
                declare const one: I<number>
                const badU: number = one.u
                """));

        Assert.Equal(
            [("index.ts", 5, 7, 2322)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void MergedRenamedThisUsesEffectiveGenericArguments()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                import { useBox } from './use-box'
                export interface Box<T> {
                  self: this
                  keys: keyof this
                  value: T
                  kind: T | Box<T> | typeof useBox
                }
                export interface Box<U> {
                  extra: U
                }
                """),
            ("use-box.ts", """
                import type { Box } from './node'
                export const useBox = {
                  check(v: Box<number, string>) {
                    const okValue: number = v.self.value
                    const badValue: string = v.self.value
                    const okExtra: string = v.self.extra
                    const badExtra: number = v.self.extra
                    const badKey: number = v.keys
                    return [okValue, badValue, okExtra, badExtra, badKey]
                  }
                }
                """));

        Assert.Equal(
            [
                ("node.ts", 2, 18, 2428),
                ("node.ts", 6, 13, 2314),
                ("node.ts", 8, 18, 2428),
                ("use-box.ts", 5, 11, 2322),
                ("use-box.ts", 7, 11, 2322),
                ("use-box.ts", 8, 11, 2322),
            ],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void CrossModuleAugmentationConstraintUsesDeclaringResolver()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                type W = number;
                export interface Box<T> { value: T }
                """),
            ("aug.ts", """
                export {};
                type W = string;
                declare module "./node" {
                  interface Box<T extends W> { flag: T }
                }
                """),
            ("main.ts", """
                import { Box } from "./node";
                import "./aug";
                type W = number;
                declare const ok: Box<string>;
                declare const bad: Box<number>;
                """));

        Assert.Equal(
            [("main.ts", 5, 24, 2344)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void CrossModuleAugmentationConstraintDoesNotDependOnUseSiteAlias()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                type W = number;
                export interface Box<T> { value: T }
                """),
            ("aug.ts", """
                export {};
                type W = string;
                declare module "./node" {
                  interface Box<T extends W> { flag: T }
                }
                """),
            ("main.ts", """
                import { Box } from "./node";
                import "./aug";
                declare const ok: Box<string>;
                declare const bad: Box<number>;
                """));

        Assert.Equal(
            [("main.ts", 4, 24, 2344)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void CrossModuleAugmentationDefaultUsesDeclaringResolver()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                type W = number;
                export interface Box<T> { value: T }
                """),
            ("aug.ts", """
                export {};
                type W = string;
                declare module "./node" {
                  interface Box<T = W> { flag: T }
                }
                """),
            ("main.ts", """
                import { Box } from "./node";
                import "./aug";
                type W = number;
                declare const box: Box;
                const ok: string = box.flag;
                const bad: number = box.flag;
                """));

        Assert.Equal(
            [("main.ts", 6, 7, 2322)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void CrossModuleAugmentationUsesSeparateConstraintAndDefaultResolvers()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                type TConstraint = string | number;
                export interface Pair<T extends TConstraint, U> { value: T; extra: U }
                """),
            ("aug.ts", """
                export {};
                type TConstraint = boolean;
                type UDefault = string;
                declare module "./node" {
                  interface Pair<T, U = UDefault> { flag: T; tail: U }
                }
                """),
            ("main.ts", """
                import { Pair } from "./node";
                import "./aug";
                type TConstraint = boolean;
                type UDefault = number;
                declare const ok: Pair<string>;
                const okTail: string = ok.tail;
                const badTail: number = ok.tail;
                declare const bad: Pair<boolean>;
                """));

        Assert.Equal(
            [("main.ts", 7, 7, 2322), ("main.ts", 8, 25, 2344)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void CrossModuleAugmentationEarlierConstraintAndDefaultSurviveLaterDeclaration()
    {
        var diagnostics = CompileProject(
            ("node.ts", """
                type C = string;
                type D = number;
                export interface Box<T extends C, U = D> { value: T; extra: U }
                """),
            ("aug.ts", """
                export {};
                type C = number;
                type D = string;
                declare module "./node" {
                  interface Box<T, U> { flag: T; tail: U }
                }
                """),
            ("main.ts", """
                import { Box } from "./node";
                import "./aug";
                type C = boolean;
                type D = boolean;
                declare const ok: Box<string>;
                const okTail: number = ok.tail;
                const badTail: string = ok.tail;
                declare const bad: Box<number>;
                """));

        Assert.Equal(
            [("main.ts", 7, 7, 2322), ("main.ts", 8, 24, 2344)],
            diagnostics.Select(static item => (item.File, item.Line, item.Column, item.Code)).ToArray());
    }

    [Fact]
    public void ImportedValueCycleReportsMissingRequiredMemberAndFormatsStringAnyIndex()
    {
        var diagnostics = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict {
                  [key: string]: any
                  kind: typeof useDict
                  child?: Dict
                }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                export const useDict = {
                  check(v: Dict, x: A & B) {
                    const ok: Dict = x
                    const badRequired: { required: string; [key: string]: any } = x
                    const badIndex: { [key: string]: number } = x
                    return [v, ok, badRequired, badIndex]
                  }
                }
                """));

        Assert.Equal(
            [
                ("use-dict.ts", 6, 11, 2741,
                    "Property 'kind' is missing in type 'A & B' but required in type 'Dict'."),
                ("use-dict.ts", 7, 11, 2741,
                    "Property 'required' is missing in type 'A & B' but required in type '{ [key: string]: any; required: string; }'."),
                ("use-dict.ts", 8, 11, 2322,
                    "Type 'A & B' is not assignable to type '{ [key: string]: number; }'.\n  Index signature for type 'string' is missing in type 'A & B'."),
            ],
            diagnostics);
    }

    [Fact]
    public void ImportedValueCycleReportsAllMissingRequiredMembers()
    {
        var diagnostics = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict {
                  [key: string]: any
                  kind?: typeof useDict
                  title: string
                  owner: string
                  child?: Dict
                }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                export const useDict = {
                  check(v: Dict, x: A & B) {
                    const bad: Dict = x
                    return [v, bad]
                  }
                }
                """));

        Assert.Equal(
            [("use-dict.ts", 6, 11, 2739,
                "Type 'A & B' is missing the following properties from type 'Dict': title, owner")],
            diagnostics);
    }

    [Fact]
    public void ImportedValueCycleChecksResolvedTypeOfPresentTargetProperty()
    {
        var diagnostics = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict {
                  [key: string]: any
                  kind?: typeof useDict
                  required: string
                }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                interface C { required: number }
                export const useDict = {
                  check(v: Dict, x: A & B & C) {
                    const bad: Dict = x
                    return [v, bad]
                  }
                }
                """));

        Assert.Equal(
            [("use-dict.ts", 7, 11, 2322,
                "Type 'A & B & C' is not assignable to type 'Dict'.\n  Types of property 'required' are incompatible.\n    Type 'number' is not assignable to type 'string'.")],
            diagnostics);
    }

    [Fact]
    public void ImportedValueCycleAllowsOptionalAndSatisfiedRequiredMembersWithStringAnyIndex()
    {
        var optional = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict {
                  [key: string]: any
                  kind?: typeof useDict
                  child?: Dict
                }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                export const useDict = {
                  check(v: Dict, x: A & B) {
                    const ok: Dict = x
                    return [v, ok]
                  }
                }
                """));
        var present = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict {
                  [key: string]: any
                  kind?: typeof useDict
                  required: string
                  child?: Dict
                }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                interface C { required: string }
                export const useDict = {
                  check(v: Dict, x: A & B & C) {
                    const ok: Dict = x
                    const indexed: { required: string; [key: string]: any } = x
                    return [v, ok, indexed]
                  }
                }
                """));

        Assert.Empty(optional);
        Assert.Empty(present);
    }

    [Fact]
    public void ImportedValueCycleStillChecksProvisionalNumberIndexSignature()
    {
        var diagnostics = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict {
                  [key: string]: any
                  [index: number]: string
                  kind?: typeof useDict
                  child?: Dict
                }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                interface C { 0: number }
                export const useDict = {
                  check(v: Dict, x: A & B & C) {
                    const bad: Dict = x
                    return [v, bad]
                  }
                }
                """));

        Assert.Equal(
            [("use-dict.ts", 7, 11, 2322,
                "Type 'A & B & C' is not assignable to type 'Dict'.\n  Index signature for type 'number' is missing in type 'A & B & C'.")],
            diagnostics);
    }

    [Fact]
    public void ImportedValueCycleReportsMissingMemberForSingleObjectSource()
    {
        var diagnostics = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict {
                  [key: string]: any
                  kind?: typeof useDict
                  title: string
                  child?: Dict
                }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                export const useDict = {
                  check(v: Dict, x: A) {
                    const bad: Dict = x
                    return [v, bad]
                  }
                }
                """));

        Assert.Equal(
            [("use-dict.ts", 5, 11, 2741,
                "Property 'title' is missing in type 'A' but required in type 'Dict'.")],
            diagnostics);
    }

    [Fact]
    public void ImportedValueCycleReportsMissingMemberFromMergedDeclaration()
    {
        var diagnostics = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict {
                  [key: string]: any
                  kind?: typeof useDict
                }
                export interface Dict {
                  title: string
                  child?: Dict
                }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                export const useDict = {
                  check(v: Dict, x: A & B) {
                    const bad: Dict = x
                    return [v, bad]
                  }
                }
                """));

        Assert.Equal(
            [("use-dict.ts", 6, 11, 2741,
                "Property 'title' is missing in type 'A & B' but required in type 'Dict'.")],
            diagnostics);
    }

    [Fact]
    public void ImportedValueCycleReportsInheritedMemberFromLaterMergedDeclaration()
    {
        var diagnostics = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict { [key: string]: any; kind?: typeof useDict }
                interface RequiredBase { required: string }
                export interface Dict extends RequiredBase { child?: Dict }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                export const useDict = {
                  check(v: Dict, x: A & B) {
                    const bad: Dict = x
                    return [v, bad]
                  }
                }
                """));

        Assert.Equal(
            [("use-dict.ts", 6, 11, 2741,
                "Property 'required' is missing in type 'A & B' but required in type 'Dict'.")],
            diagnostics);
    }

    [Fact]
    public void ImportedValueCycleAcceptsSatisfiedInheritedMemberFromLaterMergedDeclaration()
    {
        var diagnostics = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict { [key: string]: any; kind?: typeof useDict }
                interface RequiredBase { required: string }
                export interface Dict extends RequiredBase { child?: Dict }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                interface C { required: string }
                export const useDict = {
                  check(v: Dict, x: A & B & C) {
                    const ok: Dict = x
                    return [v, ok]
                  }
                }
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void ImportedValueCycleListsAllFiveMissingRequiredMembers()
    {
        var diagnostics = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict {
                  [key: string]: any
                  kind?: typeof useDict
                  p1: string
                  p2: string
                  p3: string
                  p4: string
                  p5: string
                  child?: Dict
                }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                export const useDict = {
                  check(v: Dict, x: A & B) {
                    const bad: Dict = x
                    return [v, bad]
                  }
                }
                """));

        Assert.Equal(
            [("use-dict.ts", 6, 11, 2739,
                "Type 'A & B' is missing the following properties from type 'Dict': p1, p2, p3, p4, p5")],
            diagnostics);
    }

    [Fact]
    public void ImportedValueCycleTruncatesMoreThanFiveMissingRequiredMembers()
    {
        var diagnostics = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict {
                  [key: string]: any
                  kind?: typeof useDict
                  p1: string
                  p2: string
                  p3: string
                  p4: string
                  p5: string
                  p6: string
                  child?: Dict
                }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                export const useDict = {
                  check(v: Dict, x: A & B) {
                    const bad: Dict = x
                    return [v, bad]
                  }
                }
                """));

        Assert.Equal(
            [("use-dict.ts", 6, 11, 2740,
                "Type 'A & B' is missing the following properties from type 'Dict': p1, p2, p3, p4, and 2 more.")],
            diagnostics);
    }

    [Fact]
    public void ImportedValueCycleReportsLaterMergedHeritageMemberAcrossNamespace()
    {
        var diagnostics = CompileProject(
            ("a.ts", """
                namespace N {
                  export interface Dict {
                    [key: string]: any
                    kind?: typeof useDict
                  }
                }
                """),
            ("b.ts", """
                namespace N {
                  export interface RequiredBase { required: string }
                  export interface Dict extends RequiredBase { child?: Dict }
                }
                """),
            ("c.ts", """
                namespace N {
                  export interface A { a: string }
                  export interface B { b: number }
                  export const useDict = {
                    check(v: Dict, x: A & B) {
                      const bad: Dict = x
                      return [v, bad]
                    }
                  }
                }
                """));

        Assert.Equal(
            [("c.ts", 6, 13, 2741,
                "Property 'required' is missing in type 'A & B' but required in type 'Dict'.")],
            diagnostics);
    }

    [Fact]
    public void ImportedValueCycleOrdersMergedDeclaredPropertiesBeforeInheritedMembers()
    {
        var diagnostics = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict {
                  [key: string]: any
                  kind?: typeof useDict
                  p1: string
                }
                interface RequiredBase { r1: string }
                export interface Dict extends RequiredBase {
                  p2: string
                  child?: Dict
                }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                export const useDict = {
                  check(v: Dict, x: A & B) {
                    const bad: Dict = x
                    return [v, bad]
                  }
                }
                """));

        Assert.Equal(
            [("use-dict.ts", 6, 11, 2739,
                "Type 'A & B' is missing the following properties from type 'Dict': p1, p2, r1")],
            diagnostics);
    }

    [Fact]
    public void ImportedValueCycleAcceptsSatisfiedMergedDeclaredAndInheritedProperties()
    {
        var diagnostics = CompileProject(
            ("dict.ts", """
                import { useDict } from './use-dict'
                export interface Dict {
                  [key: string]: any
                  kind?: typeof useDict
                  p1: string
                }
                interface RequiredBase { r1: string }
                export interface Dict extends RequiredBase {
                  p2: string
                  child?: Dict
                }
                """),
            ("use-dict.ts", """
                import type { Dict } from './dict'
                interface A { a: string }
                interface B { b: number }
                interface C { p1: string; p2: string; r1: string }
                export const useDict = {
                  check(v: Dict, x: A & B & C) {
                    const ok: Dict = x
                    return [v, ok]
                  }
                }
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AnonymousTargetWithPropertiesAndIndexSignatureFormatsBothMembers()
    {
        var diagnostics = CompileProject(
            ("index.ts", """
                interface A { a: string }
                declare const x: A
                const bad: { required: string; [key: string]: number } = x
                void bad
                """));

        Assert.Equal(
            [
                ("index.ts", 3, 7, 2741,
                    "Property 'required' is missing in type 'A' but required in type '{ [key: string]: number; required: string; }'."),
                ("index.ts", 3, 14, 2411,
                    "Property 'required' of type 'string' is not assignable to 'string' index type 'number'."),
            ],
            diagnostics);
    }

    private static SemanticModel ParseAndCheck(string source)
    {
        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(source), diagnostics);
        var model = new Checker(file, diagnostics).Check();
        Assert.Empty(diagnostics.Diagnostics);
        return model;
    }

    private static (string File, int Line, int Column, int Code, string Message)[] CompileProject(
        params (string Path, string Content)[] files)
    {
        using var project = new TemporaryProject();
        project.Write("tsconfig.json", """
            {"compilerOptions":{"strict":true,"noEmit":true,"skipLibCheck":true,"target":"es2020","module":"esnext"},"include":["*.ts"]}
            """);
        foreach (var (path, content) in files)
        {
            project.Write(path, content);
        }

        var result = Compiler.CompileProject(ProjectLoader.Load(project.ConfigPath), emit: false);
        return result.Diagnostics
            .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Span.Start)
            .ThenBy(static diagnostic => diagnostic.Code)
            .Select(diagnostic =>
            {
                var file = result.Files.First(candidate => candidate.Source.FilePath == diagnostic.FilePath);
                var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                return (
                    Path.GetFileName(diagnostic.FilePath),
                    position.Line + 1,
                    position.Character + 1,
                    diagnostic.Code,
                    diagnostic.Message);
            })
            .ToArray();
    }

    private sealed class TemporaryProject : IDisposable
    {
        public TemporaryProject()
        {
            Root = Path.Combine(Path.GetTempPath(), "typescriptcs-polymorphic-this-cycle", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string ConfigPath => Path.Combine(Root, "tsconfig.json");

        public void Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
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
