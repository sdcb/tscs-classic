using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class VueVNodeMembersRegressionTests
{
    [Fact]
    public void ExtraPropsInstantiationResolvesAllMembersDuringRecursiveTypeQuery()
    {
        var diagnostics = CompileProject(
            ("a.ts", """
                import type { VNode } from './vnode'

                export const readProps = (vnode: VNode) => vnode.props
                """),
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'

                export interface HostNode {
                  node: true
                }

                export interface HostElement extends HostNode {
                  element: true
                }

                export type VNodeTypes = string | VNode | typeof TeleportImpl

                export interface VNode<
                  N = HostNode,
                  E = HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  el: N | null
                  target: E | null
                  shapeFlag: number
                }
                """),
            ("teleport.ts", """
                import type { VNode, HostNode, HostElement } from './vnode'

                export type TeleportVNode = VNode<HostNode, HostElement, TeleportProps>

                export interface TeleportProps {
                  to: string
                }

                export const TeleportImpl = {
                  process(vnode: TeleportVNode) {
                    return [
                      vnode.props,
                      vnode.children,
                      vnode.el,
                      vnode.target,
                      vnode.shapeFlag,
                    ]
                  },
                }
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void RecursiveDefaultInstantiationStillResolvesItsMembers()
    {
        const string source = """
            interface Node<T = { value: string }> {
              current: T
              next: Node
              sibling: Node<T> | null
            }

            declare const node: Node
            node.next.current.value
            node.sibling?.current.value
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void CyclicTypeQueryKeepsDeclaredInterfaceMembersVisible()
    {
        var diagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'
                import { SuspenseImpl } from './suspense'

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }

                export type VNodeTypes = string | VNode | typeof TeleportImpl | typeof SuspenseImpl

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  shapeFlag: number
                  suspense: VNode | null
                }
                """),
            ("teleport.ts", """
                import type { VNode } from './vnode'

                export const TeleportImpl = {
                  process(vnode: VNode) {
                    return vnode
                  },
                  remove(vnode: VNode) {
                    const { shapeFlag, children, props } = vnode
                    return [shapeFlag, children, props]
                  },
                }
                """),
            ("suspense.ts", """
                import type { VNode } from './vnode'

                export const SuspenseImpl = {
                  process(vnode: VNode) {
                    return vnode.suspense
                  },
                }
                """));

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void ProvisionalMemberVisibilityStillValidatesTypesAndMissingNames()
    {
        var diagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'
                import { SuspenseImpl } from './suspense'

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }

                export type VNodeTypes = string | VNode | typeof TeleportImpl | typeof SuspenseImpl

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  shapeFlag: number
                  suspense: VNode | null
                }
                """),
            ("teleport.ts", """
                import type { VNode } from './vnode'

                export const TeleportImpl = {
                  process(vnode: VNode) {
                    return vnode
                  },
                  remove(vnode: VNode) {
                    const badShape: string = vnode.shapeFlag
                    const badProps: VNode['props'] = 42
                    const missing = vnode.notDeclared
                    return [badShape, badProps, missing]
                  },
                }
                """),
            ("suspense.ts", """
                import type { VNode } from './vnode'

                export const SuspenseImpl = {
                  process(vnode: VNode) {
                    return vnode.suspense
                  },
                }
                """));

        Assert.Equal([2322, 2322, 2339], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Type 'number' is not assignable to type 'string'.", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("Type 'number' is not assignable to type '{ [key: string]: any; }'.", diagnostics[1].Message, StringComparison.Ordinal);
        Assert.Contains("Property 'notDeclared' does not exist", diagnostics[2].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProvisionalMemberResolutionBindsPolymorphicThisAndPreservesChecks()
    {
        var diagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'
                import { SuspenseImpl } from './suspense'

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }

                export type VNodeTypes = string | VNode | typeof TeleportImpl | typeof SuspenseImpl

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  shapeFlag: number
                  suspense: VNode | null
                  self?: this
                }
                """),
            ("teleport.ts", """
                import type { VNode } from './vnode'

                export const TeleportImpl = {
                  process(vnode: VNode) {
                    return vnode
                  },
                  remove(vnode: VNode) {
                    const ok: { self?: VNode } = vnode
                    const badSelf: VNode = vnode.self
                    const missingSelf = vnode.notDeclared
                    return [ok, badSelf, missingSelf]
                  },
                }
                """),
            ("suspense.ts", """
                import type { VNode } from './vnode'

                export const SuspenseImpl = {
                  process(vnode: VNode) {
                    return vnode.suspense
                  },
                }
                """));

        Assert.Equal([2322, 2339], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains(
            "Type 'VNode<HostNode, HostElement, { [key: string]: any; }> | undefined' is not assignable to type 'VNode<HostNode, HostElement, { [key: string]: any; }>'.",
            diagnostics[0].Message,
            StringComparison.Ordinal);
        Assert.Contains("Property 'notDeclared' does not exist", diagnostics[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProvisionalMemberResolutionIncludesInheritedMembersAndPreservesChecks()
    {
        var diagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'
                import { SuspenseImpl } from './suspense'

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }
                export interface VNodeBase { inherited: string }

                export type VNodeTypes = string | VNode | typeof TeleportImpl | typeof SuspenseImpl

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > extends VNodeBase {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  shapeFlag: number
                  suspense: VNode | null
                }
                """),
            ("teleport.ts", """
                import type { VNode } from './vnode'

                export const TeleportImpl = {
                  process(vnode: VNode) {
                    return vnode
                  },
                  remove(vnode: VNode) {
                    const ok: string = vnode.inherited
                    const badInherited: number = vnode.inherited
                    const missing = vnode.notDeclared
                    return [ok, badInherited, missing]
                  },
                }
                """),
            ("suspense.ts", """
                import type { VNode } from './vnode'

                export const SuspenseImpl = {
                  process(vnode: VNode) {
                    return vnode.suspense
                  },
                }
                """));

        Assert.Equal([2322, 2339], diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Type 'string' is not assignable to type 'number'.", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("Property 'notDeclared' does not exist", diagnostics[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ProvisionalThisConstraintSurvivesCyclicMemberResolutionAndKeepsChecks()
    {
        var positiveDiagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'
                import { SuspenseImpl } from './suspense'

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }

                export type VNodeTypes = string | VNode | typeof TeleportImpl | typeof SuspenseImpl

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  shapeFlag: number
                  suspense: VNode | null
                  x: string
                  self?: this
                }
                """),
            ("teleport.ts", """
                import type { VNode } from './vnode'

                export const TeleportImpl = {
                  process(vnode: VNode) {
                    return vnode
                  },
                  remove(vnode: VNode) {
                    const { shapeFlag, children, props, self } = vnode
                    return [shapeFlag, children, props, self]
                  },
                }
                """),
            ("suspense.ts", """
                import type { VNode } from './vnode'

                export const SuspenseImpl = {
                  process(vnode: VNode) {
                    const trigger = vnode.suspense
                    const { self } = vnode
                    const x: string = self!.x
                    return [trigger, x]
                  },
                }
                """));

        Assert.Empty(positiveDiagnostics);

        var negativeDiagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'
                import { SuspenseImpl } from './suspense'

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }

                export type VNodeTypes = string | VNode | typeof TeleportImpl | typeof SuspenseImpl

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  shapeFlag: number
                  suspense: VNode | null
                  x: string
                  self?: this
                }
                """),
            ("teleport.ts", """
                import type { VNode } from './vnode'

                export const TeleportImpl = {
                  process(vnode: VNode) {
                    return vnode
                  },
                  remove(vnode: VNode) {
                    const { shapeFlag, children, props, self } = vnode
                    return [shapeFlag, children, props, self]
                  },
                }
                """),
            ("suspense.ts", """
                import type { VNode } from './vnode'

                export const SuspenseImpl = {
                  process(vnode: VNode) {
                    const trigger = vnode.suspense
                    const { self } = vnode
                    const bad: number = self!.x
                    const missing = self!.notThere
                    return [trigger, bad, missing]
                  },
                }
                """));

        Assert.Equal([2322, 2339], negativeDiagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Type 'string' is not assignable to type 'number'.", negativeDiagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains(
            "Property 'notThere' does not exist on type 'VNode<HostNode, HostElement, { [key: string]: any; }>'.",
            negativeDiagnostics[1].Message,
            StringComparison.Ordinal);

        var mergedDiagnostics = CompileProject(
            ("index.ts", """
                interface MergedNode {
                  x: string
                  self?: this
                }
                interface MergedNode {
                  type: MergedNodeTypes
                  tag: number
                }
                type MergedNodeTypes = string | MergedNode | typeof MergedImpl
                const MergedImpl = {
                  f(v: MergedNode) {
                    const { self } = v
                    const x: string = self!.x
                    const tag: number = self!.tag
                    const same: MergedNode = self!
                    return [x, tag, same]
                  },
                }

                interface SplitNode {
                  x: string
                }
                interface SplitNode {
                  type: SplitNodeTypes
                  self?: this
                  tag: number
                }
                type SplitNodeTypes = string | SplitNode | typeof SplitImpl
                const SplitImpl = {
                  f(v: SplitNode) {
                    const { self } = v
                    const x: string = self!.x
                    const tag: number = self!.tag
                    const same: SplitNode = self!
                    return [x, tag, same]
                  },
                }

                interface Box<T> {
                  value: T
                  self?: this
                }
                interface Box<T> {
                  extra: T
                }
                type BoxTypes = string | Box<number> | typeof BoxImpl
                const BoxImpl = {
                  f(v: Box<number>) {
                    const { self } = v
                    const value: number = self!.value
                    const extra: number = self!.extra
                    const same: Box<number> = self!
                    return [value, extra, same]
                  },
                }
                """));

        Assert.Empty(mergedDiagnostics);
    }

    [Fact]
    public void InheritedPolymorphicThisRebindsToDerivedInterfaceAndKeepsChecks()
    {
        var positiveDiagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'
                import { SuspenseImpl } from './suspense'

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }
                export interface VNodeBase {
                  inherited: string
                  self?: this
                }

                export type VNodeTypes = string | VNode | typeof TeleportImpl | typeof SuspenseImpl

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > extends VNodeBase {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  shapeFlag: number
                  suspense: VNode | null
                  tag: string
                }
                """),
            ("teleport.ts", """
                import type { VNode } from './vnode'

                export const TeleportImpl = {
                  process(vnode: VNode) {
                    return vnode
                  },
                  remove(vnode: VNode) {
                    const { shapeFlag, children, props, self } = vnode
                    return [shapeFlag, children, props, self]
                  },
                }
                """),
            ("suspense.ts", """
                import type { VNode } from './vnode'

                export const SuspenseImpl = {
                  process(vnode: VNode) {
                    const trigger = vnode.suspense
                    const { self } = vnode
                    const y: { tag: string } = self!
                    return [trigger, y]
                  },
                }
                """));

        Assert.Empty(positiveDiagnostics);

        var negativeDiagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'
                import { SuspenseImpl } from './suspense'

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }
                export interface VNodeBase {
                  inherited: string
                  self?: this
                }

                export type VNodeTypes = string | VNode | typeof TeleportImpl | typeof SuspenseImpl

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > extends VNodeBase {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  shapeFlag: number
                  suspense: VNode | null
                  tag: string
                }
                """),
            ("teleport.ts", """
                import type { VNode } from './vnode'

                export const TeleportImpl = {
                  process(vnode: VNode) {
                    return vnode
                  },
                  remove(vnode: VNode) {
                    const { shapeFlag, children, props, self } = vnode
                    return [shapeFlag, children, props, self]
                  },
                }
                """),
            ("suspense.ts", """
                import type { VNode } from './vnode'

                export const SuspenseImpl = {
                  process(vnode: VNode) {
                    const trigger = vnode.suspense
                    const { self } = vnode
                    const y: { tag: string } = self!
                    const bad: number = self!.tag
                    const missing = self!.notThere
                    return [trigger, y, bad, missing]
                  },
                }
                """));

        Assert.Equal([2322, 2339], negativeDiagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Type 'string' is not assignable to type 'number'.", negativeDiagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains(
            "Property 'notThere' does not exist on type 'VNode<HostNode, HostElement, { [key: string]: any; }>'.",
            negativeDiagnostics[1].Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void MergedInterfaceProvisionalThisKeepsCrossDeclarationOverloads()
    {
        var positiveDiagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'
                import { SuspenseImpl } from './suspense'

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }

                export type VNodeTypes = string | VNode | typeof TeleportImpl | typeof SuspenseImpl

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  shapeFlag: number
                  suspense: VNode | null
                  self?: this
                  m(x: string): string
                }

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  m(x: number): number
                }
                """),
            ("teleport.ts", """
                import type { VNode } from './vnode'

                export const TeleportImpl = {
                  process(vnode: VNode) {
                    const n: number = vnode.self!.m(1)
                    return n
                  },
                  remove(vnode: VNode) {
                    return vnode
                  },
                }
                """),
            ("suspense.ts", """
                import type { VNode } from './vnode'

                export const SuspenseImpl = {
                  process(vnode: VNode) {
                    return vnode.suspense
                  },
                }
                """));

        Assert.Empty(positiveDiagnostics);

        var negativeDiagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'
                import { SuspenseImpl } from './suspense'

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }

                export type VNodeTypes = string | VNode | typeof TeleportImpl | typeof SuspenseImpl

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  shapeFlag: number
                  suspense: VNode | null
                  self?: this
                  m(x: string): string
                }

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  m(x: number): number
                }
                """),
            ("teleport.ts", """
                import type { VNode } from './vnode'

                export const TeleportImpl = {
                  process(vnode: VNode) {
                    const n: number = vnode.self!.m(1)
                    const s: string = vnode.self!.m('x')
                    const bad: boolean = vnode.self!.m(1)
                    const missing = vnode.self!.missing
                    return [n, s, bad, missing]
                  },
                  remove(vnode: VNode) {
                    return vnode
                  },
                }
                """),
            ("suspense.ts", """
                import type { VNode } from './vnode'

                export const SuspenseImpl = {
                  process(vnode: VNode) {
                    return vnode.suspense
                  },
                }
                """));

        Assert.Equal([2322, 2339], negativeDiagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Type 'number' is not assignable to type 'boolean'.", negativeDiagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains(
            "Property 'missing' does not exist on type 'VNode<HostNode, HostElement, { [key: string]: any; }>'.",
            negativeDiagnostics[1].Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void MergedInterfaceProvisionalThisSeesLaterDeclarationHeritage()
    {
        var positiveDiagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'
                import { SuspenseImpl } from './suspense'

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }
                export interface VNodeBase { tag: string }

                export type VNodeTypes = string | VNode | typeof TeleportImpl | typeof SuspenseImpl

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  shapeFlag: number
                  suspense: VNode | null
                }

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > extends VNodeBase {
                  self?: this
                }
                """),
            ("teleport.ts", """
                import type { VNode } from './vnode'

                export const TeleportImpl = {
                  process(vnode: VNode) {
                    const tag: string = vnode.self!.tag
                    return tag
                  },
                  remove(vnode: VNode) {
                    return vnode
                  },
                }
                """),
            ("suspense.ts", """
                import type { VNode } from './vnode'

                export const SuspenseImpl = {
                  process(vnode: VNode) {
                    return vnode.suspense
                  },
                }
                """));

        Assert.Empty(positiveDiagnostics);

        var negativeDiagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'
                import { SuspenseImpl } from './suspense'

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }
                export interface VNodeBase { tag: string }

                export type VNodeTypes = string | VNode | typeof TeleportImpl | typeof SuspenseImpl

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  type: VNodeTypes
                  props: ExtraProps | null
                  children: VNode[] | null
                  shapeFlag: number
                  suspense: VNode | null
                }

                export interface VNode<
                  HostNode = import('./vnode').HostNode,
                  HostElement = import('./vnode').HostElement,
                  ExtraProps = { [key: string]: any },
                > extends VNodeBase {
                  self?: this
                }
                """),
            ("teleport.ts", """
                import type { VNode } from './vnode'

                export const TeleportImpl = {
                  process(vnode: VNode) {
                    const tag: string = vnode.self!.tag
                    const bad: number = vnode.self!.tag
                    const missing = vnode.self!.missing
                    return [tag, bad, missing]
                  },
                  remove(vnode: VNode) {
                    return vnode
                  },
                }
                """),
            ("suspense.ts", """
                import type { VNode } from './vnode'

                export const SuspenseImpl = {
                  process(vnode: VNode) {
                    return vnode.suspense
                  },
                }
                """));

        Assert.Equal([2322, 2339], negativeDiagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("Type 'string' is not assignable to type 'number'.", negativeDiagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains(
            "Property 'missing' does not exist on type 'VNode<HostNode, HostElement, { [key: string]: any; }>'.",
            negativeDiagnostics[1].Message,
            StringComparison.Ordinal);
    }

    private static TypeScriptCS.Diagnostics.Diagnostic[] CompileProject(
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
                ["skipDefaultLibCheck"] = true,
                ["noEmit"] = true,
            },
            ["files"] = files.Select(static file => file.Path).ToArray(),
        });
        var directory = Path.Combine(
            Path.GetTempPath(),
            "typescriptcs-vue-vnode-members",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var file in files)
            {
                File.WriteAllText(Path.Combine(directory, file.Path), file.Content);
            }

            var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
            return result.Diagnostics
                .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
                .ThenBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Code)
                .ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
