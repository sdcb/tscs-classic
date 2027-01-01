using TypeScriptCS.Compilation;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class FpTsFlowContextWaveTests
{
    [Fact]
    public void FlowInfersTraverseResultThroughContextualReturn()
    {
        const string source = """
            type IO<A> = () => A
            interface None { readonly _tag: 'None' }
            interface Some<A> { readonly _tag: 'Some'; readonly value: A }
            type Option<A> = None | Some<A>
            type IOOption<A> = IO<Option<A>>
            type RNEA<A> = ReadonlyArray<A> & { readonly 0: A }
            declare const flow: {
              <A extends ReadonlyArray<unknown>, B>(ab: (...a: A) => B): (...a: A) => B
              <A extends ReadonlyArray<unknown>, B, C>(ab: (...a: A) => B, bc: (b: B) => C): (...a: A) => C
            }
            declare const SK: <A, B>(_: A, b: B) => B
            declare function ioT<A, B>(f: (index: number, a: A) => IO<B>): (as: RNEA<A>) => IO<RNEA<B>>
            declare function ioMap<A, B>(f: (a: A) => B): (ma: IO<A>) => IO<B>
            declare function optionT<A, B>(f: (index: number, a: A) => Option<B>): (as: RNEA<A>) => Option<RNEA<B>>
            export const good = <A, B>(f: (index: number, a: A) => IOOption<B>):
              ((as: RNEA<A>) => IOOption<RNEA<B>>) =>
              flow(ioT(f), ioMap(optionT(SK)))
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void FlowStillRejectsMismatchedTraverseResult()
    {
        const string source = """
            type IO<A> = () => A
            interface None { readonly _tag: 'None' }
            interface Some<A> { readonly _tag: 'Some'; readonly value: A }
            type Option<A> = None | Some<A>
            type IOOption<A> = IO<Option<A>>
            type RNEA<A> = ReadonlyArray<A> & { readonly 0: A }
            declare const flow: {
              <A extends ReadonlyArray<unknown>, B>(ab: (...a: A) => B): (...a: A) => B
              <A extends ReadonlyArray<unknown>, B, C>(ab: (...a: A) => B, bc: (b: B) => C): (...a: A) => C
            }
            declare const SK: <A, B>(_: A, b: B) => B
            declare function ioT<A, B>(f: (index: number, a: A) => IO<B>): (as: RNEA<A>) => IO<RNEA<B>>
            declare function ioMap<A, B>(f: (a: A) => B): (ma: IO<A>) => IO<B>
            declare function optionT<A, B>(f: (index: number, a: A) => Option<B>): (as: RNEA<A>) => Option<RNEA<B>>
            const f = (index: number, a: number): IOOption<string> =>
              () => ({ _tag: 'Some', value: String(index) + a })
            export const bad: (as: RNEA<number>) => IOOption<RNEA<number>> =
              flow(ioT(f), ioMap(optionT(SK)))
            """;

        var diagnostic = Assert.Single(CompileCheck(source));
        Assert.Equal(2322, diagnostic.Code);
    }

    [Fact]
    public void FlowInfersConditionalAndBinaryWrappedCalls()
    {
        const string source = FlowPrelude + """

            export const goodConditional = <A, B>(f: (index: number, a: A) => IOOption<B>):
              ((as: RNEA<A>) => IOOption<RNEA<B>>) =>
              flow(ioT(f), true ? ioMap(optionT(SK)) : ioMap(optionT(SK)))
            export const goodLogical = <A, B>(f: (index: number, a: A) => IOOption<B>):
              ((as: RNEA<A>) => IOOption<RNEA<B>>) =>
              flow(ioT(f), false || ioMap(optionT(SK)))
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void FlowInfersObjectWrappedCallsInEitherPropertyOrder()
    {
        const string source = FlowPrelude + """

            export const fnFirst = <A, B>(f: (index: number, a: A) => IOOption<B>):
              ((as: RNEA<A>) => IOOption<RNEA<B>>) =>
              flowBox(ioT(f), { fn: ioMap(optionT(SK)) })
            export const fnLast = <A, B>(f: (index: number, a: A) => IOOption<B>):
              ((as: RNEA<A>) => IOOption<RNEA<B>>) =>
              flowBoxOrdered(ioT(f), { tag: 'x', fn: ioMap(optionT(SK)) })
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void FlowStillRejectsMismatchedConditionalTraverseResult()
    {
        const string source = FlowPrelude + """

            const f = (index: number, a: number): IOOption<string> =>
              () => ({ _tag: 'Some', value: String(index) + a })
            export const badConditional: (as: RNEA<number>) => IOOption<RNEA<number>> =
              flow(ioT(f), true ? ioMap(optionT(SK)) : ioMap(optionT(SK)))
            """;

        var diagnostic = Assert.Single(CompileCheck(source));
        Assert.Equal(2322, diagnostic.Code);
    }

    private const string FlowPrelude = """
        type IO<A> = () => A
        interface None { readonly _tag: 'None' }
        interface Some<A> { readonly _tag: 'Some'; readonly value: A }
        type Option<A> = None | Some<A>
        type IOOption<A> = IO<Option<A>>
        type RNEA<A> = ReadonlyArray<A> & { readonly 0: A }
        declare const flow: {
          <A extends ReadonlyArray<unknown>, B>(ab: (...a: A) => B): (...a: A) => B
          <A extends ReadonlyArray<unknown>, B, C>(ab: (...a: A) => B, bc: (b: B) => C): (...a: A) => C
        }
        declare const flowBox: {
          <A extends ReadonlyArray<unknown>, B, C>(ab: (...a: A) => B, box: { fn: (b: B) => C }): (...a: A) => C
        }
        declare const flowBoxOrdered: {
          <A extends ReadonlyArray<unknown>, B, C, T>(ab: (...a: A) => B, box: { fn: (b: B) => C; tag: T }): (...a: A) => C
        }
        declare const SK: <A, B>(_: A, b: B) => B
        declare function ioT<A, B>(f: (index: number, a: A) => IO<B>): (as: RNEA<A>) => IO<RNEA<B>>
        declare function ioMap<A, B>(f: (a: A) => B): (ma: IO<A>) => IO<B>
        declare function optionT<A, B>(f: (index: number, a: A) => Option<B>): (as: RNEA<A>) => Option<RNEA<B>>
        """;

    private static IReadOnlyList<TypeScriptCS.Diagnostics.Diagnostic> CompileCheck(string source)
    {
        var compilerOptions = new Dictionary<string, object?>
        {
            ["target"] = "es2020",
            ["lib"] = new[] { "es2020" },
            ["module"] = "commonjs",
            ["moduleResolution"] = "bundler",
            ["strict"] = true,
            ["skipLibCheck"] = true,
            ["noEmit"] = true,
            ["types"] = Array.Empty<string>(),
        };
        var config = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = compilerOptions,
            ["files"] = new[] { "index.ts" },
        });
        using var project = TemporaryProject.Create(config, ("index.ts", source));
        var result = Compiler.CompileProject(ProjectLoader.Load(project.Directory));
        return result.Diagnostics
            .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Span.Start)
            .ThenBy(static diagnostic => diagnostic.Code)
            .ToArray();
    }

    private sealed class TemporaryProject : IDisposable
    {
        private TemporaryProject(string directory) => Directory = directory;

        public string Directory { get; }

        public static TemporaryProject Create(string config, params (string Path, string Content)[] files)
        {
            var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-tests", Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            foreach (var (relativePath, content) in files)
            {
                var fullPath = Path.Combine(directory, relativePath);
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                File.WriteAllText(fullPath, content);
            }

            return new TemporaryProject(directory);
        }

        public void Dispose()
        {
            if (System.IO.Directory.Exists(Directory))
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
        }
    }
}

