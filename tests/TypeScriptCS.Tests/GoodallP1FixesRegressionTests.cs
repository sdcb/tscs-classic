namespace TypeScriptCS.Tests;

public sealed class GoodallP1FixesRegressionTests
{
    [Fact]
    public void ExplicitReduceTypeArgumentKeepsContextSensitiveCallArgumentContext()
    {
        const string source = """
            interface Left<E> {
              readonly _tag: "Left";
              readonly left: E;
            }
            interface Right<A> {
              readonly _tag: "Right";
              readonly right: A;
            }
            type Either<E, A> = Left<E> | Right<A>;
            interface Task<A> {
              (): Promise<A>;
            }
            interface TaskEither<E, A> extends Task<Either<E, A>> {}
            interface ReaderTaskEither<R, E, A> {
              (r: R): TaskEither<E, A>;
            }
            interface StateReaderTaskEither<S, R, E, A> {
              (s: S): ReaderTaskEither<R, E, [A, S]>;
            }
            interface NonEmptyArray<A> extends Array<A> {
              0: A;
            }
            type ReadonlyNonEmptyArray<A> = ReadonlyArray<A> & { readonly 0: A };
            declare function tail<A>(as: ReadonlyNonEmptyArray<A>): ReadonlyArray<A>;
            declare function head<A>(as: ReadonlyNonEmptyArray<A>): A;
            declare function map<A, B>(fn: (a: A) => B): <E>(fa: Either<E, A>) => Either<E, B>;
            declare function isLeft<E>(ma: Either<E, unknown>): ma is Left<E>;

            export const traverse =
              <A, S, R, E, B>(fn: (index: number, a: A) => StateReaderTaskEither<S, R, E, B>) =>
              (as: ReadonlyNonEmptyArray<A>): StateReaderTaskEither<S, R, E, ReadonlyNonEmptyArray<B>> =>
              (s) =>
              (r) =>
              () =>
                tail(as).reduce<Promise<Either<E, [NonEmptyArray<B>, S]>>>(
                  (acc, a, i) =>
                    acc.then((ebs) =>
                      isLeft(ebs)
                        ? acc
                        : fn(i + 1, a)(s)(r)().then((eb) => {
                            if (isLeft(eb)) return eb;
                            const [b, next] = eb.right;
                            ebs.right[0].push(b);
                            ebs.right[1] = next;
                            return ebs;
                          })
                    ),
                  fn(0, head(as))(s)(r)().then(map(([b, s]) => [[b], s]))
                );
            traverse;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void ExplicitReduceTypeArgumentStillReportsIncompatibleInitialValue()
    {
        const string source = """
            declare function reduceExplicit<U>(
              values: readonly number[],
              callback: (previous: U, current: number, index: number, array: readonly number[]) => U,
              initial: U
            ): U;

            declare const values: readonly number[];
            declare const bad: Promise<string>;
            reduceExplicit<Promise<number>>(values, (acc, value) => acc, bad);
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal((9, 62, 2345), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Argument of type 'Promise<string>' is not assignable to parameter of type 'Promise<number>'.\n" +
            "  Type 'string' is not assignable to type 'number'.",
            diagnostic.Message);
    }

    [Fact]
    public void ContextualConciseArrowStillWidensFreshLiteralForOverloadRelation()
    {
        const string source = """
            interface Over {
              (value: string): number;
              (value: number): string;
            }

            const impl: Over = ((flag: boolean) => (value) => 0)(true);
            impl;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));

        Assert.Equal((6, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Type '(value: string | number) => number' is not assignable to type 'Over'.\n" +
            "  Type 'number' is not assignable to type 'string'.",
            diagnostic.Message);
        Assert.DoesNotContain("=> 0", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NormalIifeFix3ContextBehaviorIsPreserved()
    {
        const string legalSource = """
            type Ctx = { req: { url: string } };
            type OriginHandler = (origin: string, c: Ctx) => boolean | Promise<boolean>;
            type Site = "same-origin" | "cross-site" | "same-site";
            type SiteHandler = (site: Site, c: Ctx) => boolean | Promise<boolean>;
            type Options = {
              origin?: string | string[] | OriginHandler;
              secFetchSite?: Site | Site[] | SiteHandler;
            };
            declare const options: Options | undefined;
            const originHandler: OriginHandler = ((optsOrigin) => {
              if (!optsOrigin) return (origin, c) => origin === new URL(c.req.url).origin;
              else if (typeof optsOrigin === "string") return (origin) => origin === optsOrigin;
              else if (typeof optsOrigin === "function") return optsOrigin;
              else return (origin) => optsOrigin.includes(origin);
            })(options?.origin);
            const siteHandler: SiteHandler = ((optsSite) => {
              if (!optsSite) return (secFetchSite) => secFetchSite === "same-origin";
              else if (typeof optsSite === "string") return (secFetchSite) => secFetchSite === optsSite;
              else if (typeof optsSite === "function") return optsSite;
              else return (secFetchSite) => optsSite.includes(secFetchSite);
            })(options?.secFetchSite);
            originHandler;
            siteHandler;
            """;
        Assert.Empty(TestCompiler.CompileDiagnostics(legalSource, strict: true));

        const string mismatchSource = """
            type Handler = (value: string) => number;

            const badConcise: Handler = ((flag: boolean) =>
              (value) => value.toUpperCase()
            )(true);
            badConcise;
            """;
        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(mismatchSource, strict: true));

        Assert.Equal((3, 7, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Type '(value: string) => string' is not assignable to type 'Handler'.\n" +
            "  Type 'string' is not assignable to type 'number'.",
            diagnostic.Message);
    }

    [Fact]
    public void SetterObjectLiteralMethodsDoNotInheritSetterAccessor()
    {
        const string source = """
            class SetterOwner {
              set value(input: number) {
                const methods = {
                  read() {
                    return input;
                  },
                  async later() {
                    return input + 1;
                  },
                  nested() {
                    return { run: () => { return input; } };
                  },
                };
                const nested = {
                  get computed() {
                    const inner = {
                      read() {
                        return input;
                      },
                      async later() {
                        return input + 1;
                      },
                    };
                    return inner.read();
                  },
                  method() {
                    return input;
                  },
                };
                const asyncResult = (async () => {
                  const inner = {
                    read() {
                      return input;
                    },
                    async later() {
                      return input + 1;
                    },
                  };
                  return inner.read();
                })();
                const fnExpr = function () {
                  const inner = { read() { return input; } };
                  return inner.read();
                };
                const arrow = () => {
                  const inner = { read() { return input; } };
                  return inner.read();
                };
                void methods;
                void nested;
                void asyncResult;
                void fnExpr;
                void arrow;
              }
            }

            const accessorOwner = {
              set value(input: number) {
                const methods = {
                  read() {
                    return input;
                  },
                };
                const nested = {
                  get computed() {
                    const inner = { read() { return input; } };
                    return inner.read();
                  },
                };
                const asyncResult = (async () => {
                  const inner = {
                    async later() {
                      return input + 1;
                    },
                  };
                  return inner.later();
                })();
                void methods;
                void nested;
                void asyncResult;
              },
            };

            class StyleOwner {
              set value(input: number) {
                const style = {
                  read() {
                    return input;
                  },
                };
                void style;
              }
              get computed() {
                return 1;
              }
              method() {
                return 1;
              }
              async asyncMethod() {
                return 1;
              }
            }

            const styleObject = {
              set value(input: number) {
                const style = { read() { return input; } };
                void style;
              },
              get computed() {
                return 1;
              },
              method() {
                return 1;
              },
              async asyncMethod() {
                return 1;
              },
            };

            async function asyncIifeOutsideSetter() {
              return await (async () => {
                const inner = { read() { return 1; } };
                return inner.read();
              })();
            }

            void SetterOwner;
            void accessorOwner;
            void StyleOwner;
            void styleObject;
            void asyncIifeOutsideSetter;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void SetterDirectReturnsStillReportTs2408WhileObjectMethodsDoNot()
    {
        const string source = """
            class SetterOwner {
              set value(input: number) {
                const methods = {
                  read() {
                    return input;
                  },
                };
                void methods;
                return input;
              }
            }

            const accessorOwner = {
              set value(input: number) {
                return input;
              },
            };

            const normal = {
              method() {
                return 1;
              },
              get computed() {
                return 2;
              },
            };

            void SetterOwner;
            void accessorOwner;
            void normal;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [(9, 5, 2408), (15, 5, 2408)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.All(
            diagnostics,
            static diagnostic => Assert.Equal("Setters cannot return a value.", diagnostic.Message));
    }

    [Fact]
    public void SetterObjectMethodErrorPathRestoresSetterAccessor()
    {
        const string source = """
            class ErrorPathOwner {
              set value(input: number) {
                const bad = {
                  method(): number {
                    return "bad";
                  },
                  legal() {
                    return input;
                  },
                };
                void bad;
                return input;
              }
            }

            const accessorOwner = {
              set value(input: number) {
                const bad = {
                  method(): string {
                    return 1;
                  },
                };
                void bad;
                return input;
              },
            };

            void ErrorPathOwner;
            void accessorOwner;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [(5, 9, 2322), (12, 5, 2408), (20, 9, 2322), (24, 5, 2408)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal("Type 'string' is not assignable to type 'number'.", diagnostics[0].Message);
        Assert.Equal("Setters cannot return a value.", diagnostics[1].Message);
        Assert.Equal("Type 'number' is not assignable to type 'string'.", diagnostics[2].Message);
        Assert.Equal("Setters cannot return a value.", diagnostics[3].Message);
    }
}
