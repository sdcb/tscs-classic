namespace TypeScriptCS.Tests;

public sealed class HonoIifeContextRegressionTests
{
    [Fact]
    public void CsrfHandlersReceiveReturnContextFromIifeCall()
    {
        const string source = """
            type Ctx = { req: { url: string } }
            type OriginHandler = (origin: string, c: Ctx) => boolean | Promise<boolean>
            type Site = 'same-origin' | 'cross-site' | 'same-site'
            type SiteHandler = (site: Site, c: Ctx) => boolean | Promise<boolean>
            type Options = {
              origin?: string | string[] | OriginHandler
              secFetchSite?: Site | Site[] | SiteHandler
            }
            declare const options: Options | undefined
            const originHandler: OriginHandler = ((optsOrigin) => {
              if (!optsOrigin) return (origin, c) => origin === new URL(c.req.url).origin
              else if (typeof optsOrigin === 'string') return (origin) => origin === optsOrigin
              else if (typeof optsOrigin === 'function') return optsOrigin
              else return (origin) => optsOrigin.includes(origin)
            })(options?.origin)
            const siteHandler: SiteHandler = ((optsSite) => {
              if (!optsSite) return (secFetchSite) => secFetchSite === 'same-origin'
              else if (typeof optsSite === 'string') return (secFetchSite) => secFetchSite === optsSite
              else if (typeof optsSite === 'function') return optsSite
              else return (secFetchSite) => optsSite.includes(secFetchSite)
            })(options?.secFetchSite)
            originHandler
            siteHandler
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void IifeReturnContextDoesNotLeakToNonIifeShape()
    {
        const string source = """
            type Handler = (origin: string | undefined, c: { url: string }) => boolean | Promise<boolean>
            type Opts = string | string[] | Handler | undefined
            const h: Handler = ((opt: Opts) => {
              if (!opt) return (origin, c) => origin === c.url
              if (typeof opt === 'string') return (origin) => origin === opt
              if (typeof opt === 'function') return opt
              return (origin) => opt.includes(origin)
            })(undefined)

            const h2: Handler = (opt: Opts) => {
              if (!opt) return (origin, c) => origin === c.url
              if (typeof opt === 'string') return (origin) => origin === opt
              if (typeof opt === 'function') return opt
              return (origin) => opt.includes(origin)
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [
                (7, 35, 2345),
                (10, 7, 2322),
                (11, 21, 7006),
                (11, 29, 7006),
                (12, 40, 7006),
                (14, 11, 7006),
            ],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.DoesNotContain(diagnostics, static diagnostic => diagnostic.Line < 10 && diagnostic.Code == 7006);
    }

    [Fact]
    public void IncompatibleIifeReturnsKeepRelationErrorsWithoutImplicitAny()
    {
        const string source = """
            type Handler = (value: string) => number

            const badBody: Handler = ((flag: boolean) => {
              if (flag) return (value) => value.length
              return (value) => value.toUpperCase()
            })(true)

            const badParam: Handler = ((flag: boolean) => {
              if (flag) return (value) => value.length
              return (value: number) => value
            })(true)

            const badConcise: Handler = ((flag: boolean) =>
              (value) => value.toUpperCase()
            )(true)
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [(3, 7, 2322), (8, 7, 2322), (13, 7, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.DoesNotContain(diagnostics, static diagnostic => diagnostic.Code == 7006);
        Assert.Contains(
            "Type '((value: string) => number) | ((value: string) => string)' is not assignable to type 'Handler'.",
            diagnostics[0].Message,
            StringComparison.Ordinal);
        Assert.Contains("Type '(value: number) => number' is not assignable to type 'Handler'.", diagnostics[1].Message, StringComparison.Ordinal);
        Assert.Contains("Type '(value: string) => string' is not assignable to type 'Handler'.", diagnostics[2].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AsyncIifeUsesAwaitedReturnContextAndKeepsPromiseMismatch()
    {
        const string source = """
            type Handler = (value: string) => number

            const syncReturn: Promise<Handler> = (async (flag: boolean) => {
              if (flag) return (value) => value.length
              return (value) => value.length
            })(true)

            const promiseReturn: Promise<Handler> = (async (flag: boolean) => {
              if (flag) return (value) => value.length
              return async (value) => value.length
            })(true)
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal((8, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Contains(
            "Promise<((value: string) => number) | ((value: string) => Promise<number>)>",
            diagnostic.Message,
            StringComparison.Ordinal);
        Assert.Contains("Promise<Handler>", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AsyncIifeInfersOuterAndReturnedHandlerParameters()
    {
        const string source = """
            type Handler = (value: string) => number

            const inferredParam: Promise<Handler> = (async (flag) => {
              if (flag) return (value) => value.length
              return (value) => value.length
            })(true)
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void UncontextualizedIifeKeepsImplicitAnyReturnParameters()
    {
        const string source = """
            const unregistered = ((flag: boolean) => {
              return (value) => value
            })(true)
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal((2, 11, 7006), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Parameter 'value' implicitly has an 'any' type.", diagnostic.Message);
    }

    [Fact]
    public void NestedObjectLiteralMethodDoesNotInheritIifeReturnContext()
    {
        const string source = """
            type Handler = (value: string) => number

            const withMethod: Handler = ((flag: boolean) => {
              const obj = {
                method(unrelated) {
                  return unrelated
                },
              }
              if (flag) return (value) => value.length
              return (value) => value.length
            })(true)
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal((5, 12, 7006), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Parameter 'unrelated' implicitly has an 'any' type.", diagnostic.Message);
    }

    [Fact]
    public void IifeReturnContextDoesNotActAsOuterContextualSignatureForLiteralWidening()
    {
        const string source = """
            type Expected = () => 'a'
            const block: Expected = (() => {
              return 'a'
            })()
            const concise: Expected = (() => 'a')()
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [(2, 7, 2322), (5, 7, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.All(
            diagnostics,
            static diagnostic => Assert.Equal("Type 'string' is not assignable to type 'Expected'.", diagnostic.Message));
    }

    [Fact]
    public void ConciseNestedAndSmallerArityControlsKeepExistingRules()
    {
        const string source = """
            type Handler = (value: string) => number
            type OneArg = (value: string) => number

            const concise: Handler = ((flag: boolean) =>
              flag ? (value) => value.length : (value) => value.length
            )(true)

            const nested: Handler = ((flag: boolean) => {
              const unrelatedArrow = (value) => value
              function unrelatedFunction(value) {
                return value
              }
              if (flag) return (value) => value.length
              return unrelatedArrow === unrelatedFunction ? (value) => value.length : (value) => value.length
            })(true)

            const nonIifeSmaller: OneArg = (value, extra) => value.length
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [(9, 27, 7006), (10, 30, 7006), (17, 7, 2322), (17, 33, 7006), (17, 40, 7006)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Contains(
            "Target signature provides too few arguments. Expected 2 or more, but got 1.",
            diagnostics[2].Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain(diagnostics, static diagnostic => diagnostic.Line is >= 4 and <= 6 && diagnostic.Code == 7006);
    }

    [Fact]
    public void ExplicitReturnAnnotationStillWinsOverIifeCallContext()
    {
        const string source = """
            type Handler = (value: string) => number

            const annotated: Handler = ((flag: boolean): Handler => {
              if (flag) return (value) => value.length
              return (value) => value.toUpperCase()
            })(true)
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal((5, 21, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Type 'string' is not assignable to type 'number'.", diagnostic.Message);
    }
}
