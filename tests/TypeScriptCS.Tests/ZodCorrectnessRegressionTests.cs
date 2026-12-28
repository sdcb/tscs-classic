using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class ZodCorrectnessRegressionTests
{
    [Fact]
    public void ImportedNamespaceTypesDoNotCacheIncompleteGenericHeritage()
    {
        using var project = TemporaryProject.Create("""
            {
              "compilerOptions": {
                "target": "es2020",
                "lib": ["es2020", "dom"],
                "module": "nodenext",
                "moduleResolution": "nodenext",
                "strict": true,
                "exactOptionalPropertyTypes": true,
                "skipLibCheck": true,
                "noEmit": true,
                "types": []
              },
              "files": ["index.ts", "util.ts"]
            }
            """,
            ("util.ts", """
                export namespace util {
                  export type InexactPartial<T> = { [k in keyof T]?: T[k] | undefined };
                }
                """),
            ("index.ts", """
                import { util } from "./util.js";

                interface ZodTypeDef {
                  errorMap?: unknown;
                }

                abstract class ZodType<Output = any, Def extends ZodTypeDef = ZodTypeDef, Input = Output> {
                  readonly _type!: Output;
                  readonly _input!: Input;
                  readonly _output!: Output;
                  readonly _def!: Def;
                  constructor(_def: Def) {}
                  parseAsync(data: unknown, _params?: util.InexactPartial<{ path: (string | number)[] }>): Promise<Output> {
                    return Promise.resolve(data as Output);
                  }
                  safeParse(data: unknown, _params?: unknown): { success: boolean; data?: Output } {
                    return { success: true, data: data as Output };
                  }
                }

                type ParseReturnType<T> = T | { value: T };

                type ZodTypeAny = ZodType<any, any, any>;
                type ZodTupleItems = [ZodTypeAny, ...ZodTypeAny[]];
                type AssertArray<T> = T extends any[] ? T : never;
                type InputTypeOfTuple<T extends ZodTupleItems | []> = AssertArray<{
                  [K in keyof T]: T[K] extends ZodType<any, any, any> ? T[K]["_input"] : never;
                }>;
                type OutputTypeOfTuple<T extends ZodTupleItems | []> = AssertArray<{
                  [K in keyof T]: T[K] extends ZodType<any, any, any> ? T[K]["_output"] : never;
                }>;
                type InputTypeOfTupleWithRest<T extends ZodTupleItems | [], Rest extends ZodTypeAny | null = null> =
                  Rest extends ZodTypeAny ? [...InputTypeOfTuple<T>, ...Rest["_input"][]] : InputTypeOfTuple<T>;
                type OutputTypeOfTupleWithRest<T extends ZodTupleItems | [], Rest extends ZodTypeAny | null = null> =
                  Rest extends ZodTypeAny ? [...OutputTypeOfTuple<T>, ...Rest["_output"][]] : OutputTypeOfTuple<T>;

                interface ZodTupleDef<T extends ZodTupleItems | [] = ZodTupleItems, Rest extends ZodTypeAny | null = null>
                  extends ZodTypeDef {
                  items: T;
                  rest: Rest;
                  typeName: number;
                }

                class ZodTuple<T extends ZodTupleItems | [] = ZodTupleItems, Rest extends ZodTypeAny | null = null> extends ZodType<
                  OutputTypeOfTupleWithRest<T, Rest>,
                  ZodTupleDef<T, Rest>,
                  InputTypeOfTupleWithRest<T, Rest>
                > {
                  _parse(_input: unknown): ParseReturnType<this["_output"]> {
                    return null as any;
                  }

                  get items() {
                    return this._def.items;
                  }

                  rest<RestSchema extends ZodTypeAny>(rest: RestSchema): ZodTuple<T, RestSchema> {
                    return null as any;
                  }

                  static create = <Items extends [ZodTypeAny, ...ZodTypeAny[]] | []>(
                    _schemas: Items,
                    _params?: unknown
                  ): ZodTuple<Items, null> => null as any;
                }

                interface ZodFunctionDef<
                  Args extends ZodTuple<any, any> = ZodTuple<any, any>,
                  Returns extends ZodTypeAny = ZodTypeAny
                > extends ZodTypeDef {
                  args: Args;
                  returns: Returns;
                }

                class ZodFunction<Args extends ZodTuple<any, any>, Returns extends ZodTypeAny> extends ZodType<
                  any,
                  ZodFunctionDef<Args, Returns>,
                  any
                > {
                  run() {
                    const me = this;
                    return me._def.args.parseAsync(null).catch((e) => e);
                  }
                  runSync() {
                    const me = this;
                    return me._def.args.safeParse(null, {});
                  }
                  static create = (): ZodFunction<any, any> => null as any;
                }

                const functionType = ZodFunction.create;
                """));

        var result = Compiler.CompileProject(ProjectLoader.Load(project.Directory), emit: false);
        Assert.False(result.HasErrors, string.Join(Environment.NewLine, result.Diagnostics.Select(static diagnostic => diagnostic.Message)));
    }

    [Fact]
    public void ContextualRestParameterRelatesToOptionalNamedInterfaceParameter()
    {
        const string source = """
            interface OptionalParams {
              case?: "sensitive" | "insensitive" | undefined;
            }

            namespace core {
              export interface Params {
                case?: "sensitive" | "insensitive" | undefined;
              }
              export function parse(_params?: string | Params): number {
                return 0;
              }
            }

            export const direct: (_params?: string | OptionalParams) => number = (...args) => 0;
            export const forwarded: (_params?: string | core.Params) => number = (...args) => core.parse(...args);
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true, exactOptionalPropertyTypes: true));
    }

    [Fact]
    public void SelfExtendingClassExpressionReturnedFromMethodRetainsSolvedMembers()
    {
        const string source = """
            class Base {
              baseValue = 1;
              make() {
                return class extends Base {
                  z = 3;
                };
              }
            }

            const ctor = new Base().make();
            const inner = new ctor();
            const baseValue: number = inner.baseValue;
            const z: number = inner.z;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void SelfExtendingClassExpressionFieldInitializerRetainsSolvedMembers()
    {
        const string source = """
            class Base {
              baseValue = 1;
              inner = class extends Base {
                z = 3;
              };
            }

            const b = new Base();
            const ctor = b.inner;
            const inner = new ctor();
            const baseValue: number = inner.baseValue;
            const z: number = inner.z;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void SelfExtendingClassExpressionRetainsLazyIndexSignature()
    {
        const string source = """
            class IndexedBase {
              [key: string]: number | string | (() => unknown);
              baseValue = 1;
              make() {
                return class extends IndexedBase {
                  z = 3;
                  label = "x";
                };
              }
            }

            const ctor = new IndexedBase().make();
            const value = new ctor();
            const missing: number | string | (() => unknown) = value["missing"];
            const numeric: number | string | (() => unknown) = value[0];
            const baseValue: number = value.baseValue;
            const z: number = value.z;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void WidenedFieldInitializerRetainsSelfExtendingClassExpressionMembers()
    {
        const string source = """
            class Base {
              probe = new (class extends Base {
                z = 3;
              })();
            }

            const z: number = new Base().probe.z;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void WidenedFieldInitializerRetainsClassExpressionSignatures()
    {
        const string source = """
            interface BaseCallConstruct {
              (value: string): number;
              new (value: string): { made: number };
            }

            interface Base extends BaseCallConstruct {}

            class Base {
              baseValue = 1;
              probe = new (class extends Base {
                own = 3;
                ownMethod(value: string): number {
                  return value.length;
                }
              })();
            }

            const probe = new Base().probe;
            const own: number = probe.own;
            const baseValue: number = probe.baseValue;
            const methodValue: number = probe.ownMethod("abcd");
            const callValue: number = probe("ok");
            const madeValue: number = new probe("ok").made;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    private sealed class TemporaryProject(string directory) : IDisposable
    {
        public string Directory { get; } = directory;

        public static TemporaryProject Create(string config, params (string Path, string Content)[] files)
        {
            var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-zod-correctness", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var (relativePath, content) in files)
            {
                File.WriteAllText(Path.Combine(directory, relativePath), content);
            }

            return new TemporaryProject(directory);
        }

        public void Dispose()
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
    }
}
