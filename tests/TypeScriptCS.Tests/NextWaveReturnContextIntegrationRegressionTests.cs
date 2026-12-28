namespace TypeScriptCS.Tests;

public sealed class NextWaveReturnContextIntegrationRegressionTests
{
    [Fact]
    public void AsyncIifeRetainsAwaitedGenericConstraintsAcrossShapes()
    {
        const string source = """
            type Handler = (value: string) => number;
            interface Empty {}
            interface BoxedPromise<T> {
              then(onFulfilled: (value: T) => unknown): unknown;
            }

            function promiseWrapper<T extends Promise<Handler>>(): Promise<T> {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as Promise<T>);
            }
            function promiseLikeWrapper<T extends PromiseLike<Handler>>(): Promise<T> {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as Promise<T>);
            }
            function unionWrapper<T extends Promise<Handler> | undefined>(): Promise<T> {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as Promise<T>);
            }
            function intersectionWrapper<T extends Promise<Handler> & { tag: string }>(): Promise<T> {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as Promise<T>);
            }
            function transitiveWrapper<U extends Promise<Handler>, T extends U>(): Promise<T> {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as Promise<T>);
            }
            function boxedWrapper<T extends Promise<Handler>>(): BoxedPromise<T> {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as BoxedPromise<T>);
            }
            function objectConstraint<T extends object>(): Promise<T> {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as Promise<T>);
            }
            function emptyConstraint<T extends {}>(): Promise<T> {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as Promise<T>);
            }
            function namedEmptyConstraint<T extends Empty>(): Promise<T> {
              return ((async (flag: boolean) =>
                (value) => value.length
              )(true) as Promise<T>);
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        var implicitAny = diagnostics.Where(static diagnostic => diagnostic.Code == 7006).ToArray();

        Assert.Equal(
            [
                (9, 6, 7006),
                (14, 6, 7006),
                (19, 6, 7006),
                (24, 6, 7006),
                (29, 6, 7006),
                (34, 6, 7006),
                (39, 6, 7006),
                (44, 6, 7006),
                (49, 6, 7006),
            ],
            implicitAny.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.All(
            implicitAny,
            static diagnostic => Assert.Equal(
                "Parameter 'value' implicitly has an 'any' type.",
                diagnostic.Message));
    }

    [Fact]
    public void NestedObjectLiteralMethodsDoNotInheritAsyncIifeReturnContext()
    {
        const string source = """
            type Handler = (value: string) => number;

            const outer: Promise<Handler> = (async (flag: boolean) => {
              const obj = {
                method(): string {
                  return (value) => value;
                },
                async asyncMethod(): Promise<string> {
                  return (value) => value;
                },
              };
              if (flag) return (value) => value.length;
              return (value) => value.length;
            })(true);
            outer;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [(6, 7, 2322), (6, 15, 7006), (9, 7, 2322), (9, 15, 7006)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Type '(value: any) => any' is not assignable to type 'string'.",
            diagnostics[0].Message);
        Assert.Equal(
            "Type '(value: any) => any' is not assignable to type 'string'.",
            diagnostics[2].Message);
    }

    [Fact]
    public void NestedAsyncObjectLiteralMethodDerivesOwnAwaitedReturnContext()
    {
        const string source = """
            type Handler = (value: string) => number;

            const normal = {
              async method(): Promise<Handler> {
                return (value) => value.length;
              },
            };

            const outer: Promise<Handler> = (async () => {
              const nested = {
                async method(): Promise<Handler> {
                  return (value) => value.length;
                },
              };
              return (value) => value.length;
            })();
            normal;
            outer;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void ConditionalReturnsKeepSyncAndAsyncIifeContexts()
    {
        const string source = """
            type Handler = (value: string) => number;

            const asyncIife: Promise<Handler> = (async (flag: boolean) => {
              return flag
                ? (value) => value.length
                : (value) => value.length;
            })(true);

            const syncIife: Handler = ((flag: boolean) => {
              return flag
                ? (value) => value.length
                : (value) => value.length;
            })(true);

            const asyncArrow = async (flag: boolean): Promise<Handler> => {
              return flag
                ? (value) => value.length
                : (value) => value.length;
            };

            async function asyncDeclaration(flag: boolean): Promise<Handler> {
              return flag
                ? (value) => value.length
                : (value) => value.length;
            }
            asyncIife;
            syncIife;
            asyncArrow;
            asyncDeclaration;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void AsyncReturnComparisonUnifiesPromisePromiseLikeAndIifePaths()
    {
        const string source = """
            type Handler = (value: string) => number;

            async function promiseReturn<T extends Promise<Handler>>(
              value: T
            ): Promise<Handler> {
              return value;
            }

            async function promiseLikeReturn<T extends PromiseLike<Handler>>(
              value: T
            ): Promise<Handler> {
              return value;
            }

            async function unionReturn<T extends Promise<Handler> | undefined>(
              value: T
            ): Promise<Handler> {
              return value;
            }

            const asyncIifeReturn = (async <T extends PromiseLike<Handler>>(
              value: T
            ): Promise<Handler> => value)(Promise.resolve<Handler>((value) => value.length));

            promiseReturn;
            promiseLikeReturn;
            unionReturn;
            asyncIifeReturn;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [(6, 3, 2322), (12, 3, 2322), (18, 3, 2322), (23, 24, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.All(
            diagnostics,
            static diagnostic => Assert.Contains("Handler", diagnostic.Message, StringComparison.Ordinal));
    }
}
