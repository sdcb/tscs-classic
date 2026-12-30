using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class BundledLibraryPlanOrderRegressionTests
{
    private const string PinnedConfig = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":["node"]},"include":["src/**/*.ts"]}
        """;

    private const string PromiseConfig = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","lib":["es2015.iterable","es2015.promise","es5"],"module":"es2020","moduleResolution":"bundler","skipLibCheck":true,"types":[]},"include":["src/**/*.ts"]}
        """;

    private const string PlainConfig = """
        {"compilerOptions":{"strict":true,"noEmit":true,"target":"es2022","skipLibCheck":true,"types":[]},"include":["src/**/*.ts"]}
        """;

    [Fact]
    public async Task PlanRank_ReadonlyMapMessageIsIndependentOfSourceFileOrder()
    {
        using var iteratorFirst = new TempWorkspace("plan-rank-iterator-first");
        iteratorFirst.WritePinnedConfig();
        iteratorFirst.Write("src/a.ts", "export type A = IteratorYieldResult<number>;\n");
        iteratorFirst.Write("src/z.ts", "export const bad: ReadonlyMap<string, number> = {};\n");

        using var mapFirst = new TempWorkspace("plan-rank-map-first");
        mapFirst.WritePinnedConfig();
        mapFirst.Write("src/a.ts", "export const bad: ReadonlyMap<string, number> = {};\n");
        mapFirst.Write("src/z.ts", "export type A = IteratorYieldResult<number>;\n");

        var iteratorFirstDiagnostic = Assert.Single(
            await CompileAsync(iteratorFirst.Root),
            static diagnostic => diagnostic.Code == 2740);
        var mapFirstDiagnostic = Assert.Single(
            await CompileAsync(mapFirst.Root),
            static diagnostic => diagnostic.Code == 2740);

        Assert.Contains("forEach, get, has, size", iteratorFirstDiagnostic.Message);
        Assert.Equal(iteratorFirstDiagnostic.Message, mapFirstDiagnostic.Message);
    }

    [Fact]
    public async Task PlanRank_PromiseAllKeepsTupleAndIterableOverloads()
    {
        using var workspace = new TempWorkspace("plan-rank-promise-all");
        workspace.Write("tsconfig.json", PromiseConfig);
        workspace.Write(
            "src/z.ts",
            """
            export const p: Promise<[number, string]> = Promise.all([1, "x"]);
            const values = new Uint8Array([1, 2]);
            export const q: Promise<number[]> = Promise.all(values);
            """);

        var diagnostics = await CompileAsync(workspace.Root);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task PlanRank_RegExpUsesGoGlobalLibPriority()
    {
        using var workspace = new TempWorkspace("plan-rank-regexp");
        workspace.WritePlainConfig();
        workspace.Write("src/a.ts", "export type Seed = Uppercase<string>;\n");
        workspace.Write("src/z.ts", "export const bad: RegExp = {};\n");

        var diagnostic = Assert.Single(
            await CompileAsync(workspace.Root),
            static diagnostic => diagnostic.Code == 2740);
        Assert.Contains("exec, test, source, global", diagnostic.Message);
        Assert.DoesNotContain("hasIndices, exec", diagnostic.Message);
    }

    [Fact]
    public async Task UserInterfaceMethodOverloadsKeepSourceDeclarationOrder()
    {
        using var sameDeclaration = new TempWorkspace("overload-same-declaration");
        sameDeclaration.WritePlainConfig();
        sameDeclaration.Write(
            "src/a.ts",
            """
            interface F {
              f(x: Iterable<number>): "iterable";
              f<T extends readonly unknown[]>(x: T): "array";
            }
            declare const f: F;
            export const value: "iterable" = f.f([1]);
            """);
        Assert.Empty(await CompileAsync(sameDeclaration.Root));

        using var crossDeclaration = new TempWorkspace("overload-cross-declaration");
        crossDeclaration.WritePlainConfig();
        crossDeclaration.Write(
            "src/a.ts",
            """
            interface F { f<T>(x: Iterable<T>): "iterable"; }
            interface F { f<T extends readonly unknown[]>(x: T): "array"; }
            declare const f: F;
            export const value: "iterable" = f.f([1]);
            """);
        Assert.Empty(await CompileAsync(crossDeclaration.Root));
    }

    [Fact]
    public async Task UserCallAndConstructSignaturesKeepSourceDeclarationOrder()
    {
        using var workspace = new TempWorkspace("user-signature-group-order");
        workspace.WritePlainConfig();
        workspace.Write(
            "src/a.ts",
            """
            interface Box<T> { value: T; }
            interface Callable { (x: Box<any>): "first"; }
            interface Callable { (x: Box<string>): "second"; }
            declare const callable: Callable;
            declare const value: Box<any>;
            export const callResult: "first" = callable(value);

            interface CtorF { new (x: Box<any>): "first"; }
            interface CtorF { new (x: Box<string>): "second"; }
            declare const Ctor: CtorF;
            export const constructResult: "first" = new Ctor(value);
            """);

        Assert.Empty(await CompileAsync(workspace.Root));
    }

    private static async Task<IReadOnlyList<TypeScriptCS.Diagnostics.Diagnostic>> CompileAsync(string root)
    {
        var captured = await ProjectSnapshot.CreateForDiagnosticsAsync(root)
            .WaitAsync(TimeSpan.FromSeconds(30));
        using var snapshot = captured.Snapshot;
        return captured.Result.Diagnostics.ToArray();
    }

    private sealed class TempWorkspace : IDisposable
    {
        internal TempWorkspace(string label)
        {
            Root = Path.Combine(
                Path.GetTempPath(),
                "tscs-bundled-plan-order",
                label,
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        internal string Root { get; }

        internal void WritePinnedConfig()
        {
            Write("tsconfig.json", PinnedConfig);
            Write(
                "node_modules/@types/node/package.json",
                "{\"name\":\"@types/node\",\"version\":\"1.0.0\",\"types\":\"index.d.ts\"}\n");
            Write("node_modules/@types/node/index.d.ts", "");
        }

        internal void WritePlainConfig()
        {
            Write("tsconfig.json", PlainConfig);
        }

        internal void Write(string relativePath, string content)
        {
            var path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Root))
                {
                    Directory.Delete(Root, recursive: true);
                }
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
