using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class TypePackIntegrationRegressionTests
{
    [Fact]
    public void IntersectionOfInterfacesIsAssignableToStringIndexAny()
    {
        const string source = """
            interface VNodeProps {
              key?: any
              ref?: any
            }

            interface TeleportProps {
              to: string
              disabled?: boolean
            }

            declare const value: VNodeProps & TeleportProps
            const intersectionTarget: VNodeProps & { [key: string]: any } = value
            const indexTarget: { [key: string]: any } = value
            void intersectionTarget
            void indexTarget
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void IntersectionOfInterfacesStillRequiresCompatibleIndexValueType()
    {
        const string source = """
            interface A { a: string }
            interface B { b: number }

            declare const value: A & B
            const target: { [key: string]: string } = value
            void target
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2322, diagnostic.Code);
    }

    [Fact]
    public void CyclicGenericVNodeExposesComputedEnumKeyAndAcceptsDefaultExtraProps()
    {
        var diagnostics = CompileProject(
            ("vnode.ts", """
                import { TeleportImpl } from './teleport'

                export enum ReactiveFlags {
                  SKIP = '__v_skip',
                }

                export interface HostNode { node: true }
                export interface HostElement extends HostNode { element: true }
                export interface VNodeProps { key?: any; ref?: any }
                export type VNodeTypes = string | VNode | typeof TeleportImpl

                export interface VNode<
                  N = HostNode,
                  E = HostElement,
                  ExtraProps = { [key: string]: any },
                > {
                  __v_isVNode: true
                  [ReactiveFlags.SKIP]: true
                  type: VNodeTypes
                  props: (VNodeProps & ExtraProps) | null
                  children: VNode[] | null
                  el: N | null
                  target: E | null
                  suspense: VNode | null
                  shapeFlag: number
                }
                """),
            ("teleport.ts", """
                import type { HostElement, HostNode, VNode } from './vnode'

                export interface TeleportProps {
                  to: string
                  disabled?: boolean
                }

                export type TeleportVNode = VNode<HostNode, HostElement, TeleportProps>

                export declare function mount(vnode: VNode): void

                export const TeleportImpl = {
                  process(vnode: TeleportVNode) {
                    mount(vnode)
                    const flag: number = vnode.shapeFlag
                    return [flag, vnode.props, vnode.children, vnode.target, vnode.suspense]
                  },
                }
                """));

        Assert.Empty(diagnostics);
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
            "typescriptcs-typepack-integration",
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
