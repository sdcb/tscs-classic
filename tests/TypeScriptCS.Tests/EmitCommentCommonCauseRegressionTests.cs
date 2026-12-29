using TypeScriptCS.Diagnostics;
using TypeScriptCS.Emit;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class EmitCommentCommonCauseRegressionTests
{
    [Fact]
    public void PlacesDelimitedListCommentsBeforeOrAfterCommaAndDropsTrailingCommaComments()
    {
        const string source = """
            declare function f(...args: any[]): any;

            export const a = f(
              false /* before comma */,
              true,
            );
            export const b = f(
              false, /* after comma inline */
              true,
            );
            export const c = f(
              true, // after trailing comma line
            );
            export const d = f(
              true // no comma line
            );
            export const e = f(
              true /* no comma block */,
            );
            export const g = f(
              a, // after comma line
              b,
            );
            """ + "\n";
        const string expected = """
            export const a = f(false /* before comma */, true);
            export const b = f(false, /* after comma inline */ true);
            export const c = f(true);
            export const d = f(true // no comma line
            );
            export const e = f(true /* no comma block */);
            export const g = f(a, // after comma line
            b);
            """ + "\n";

        Assert.Equal(expected, Emit(source, "esnext"));
        var withoutComments = Emit(source, "esnext", removeComments: true);
        Assert.DoesNotContain("/*", withoutComments);
        Assert.DoesNotContain("//", withoutComments);
        Assert.Contains("export const a = f(false, true);", withoutComments);
    }

    [Fact]
    public void MovesParameterCommentsWithCommaAndPreservesObjectMethodParameterComments()
    {
        const string source = """
            export function withCtx(
              fn: Function,
              ctx: object | null = null,
              isNonScopedSlot?: boolean, // after c trailing comma
            ): Function {
              return fn;
            }

            function p(
              a: number,
              // before b
              b: number,
              c: number, // after c trailing comma
            ): number {
              return a + b + c;
            }

            export const obj = {
              process(
                a: any,
                optimized: boolean,
                // platform-specific impl passed from renderer
                rendererInternals: any,
                last: any, // trailing parameter comment
              ) {
                return [a, optimized, rendererInternals, last];
              },
            };
            """ + "\n";
        const string expected =
            "export function withCtx(fn, ctx = null, isNonScopedSlot) {\n" +
            "    return fn;\n" +
            "}\n" +
            "function p(a, \n" +
            "// before b\n" +
            "b, c) {\n" +
            "    return a + b + c;\n" +
            "}\n" +
            "export const obj = {\n" +
            "    process(a, optimized, \n" +
            "    // platform-specific impl passed from renderer\n" +
            "    rendererInternals, last) {\n" +
            "        return [a, optimized, rendererInternals, last];\n" +
            "    },\n" +
            "};\n";

        Assert.Equal(expected, Emit(source, "esnext"));
    }

    [Fact]
    public void FindsIfOpeningParenthesisOutsideCommentText()
    {
        const string source = """
            declare const x: boolean;
            declare const y: boolean;

            if (
              // comment (with paren)
              x &&
              // comment (#1234)
              y
            ) {
              console.log('yes');
            }
            """ + "\n";
        const string expected = """
            "use strict";
            if (
            // comment (with paren)
            x &&
                // comment (#1234)
                y) {
                console.log('yes');
            }
            """ + "\n";

        Assert.Equal(expected, Emit(source, "esnext"));
    }

    [Fact]
    public void PreservesBinaryConditionalAndErasedAssertionComments()
    {
        const string binarySource = """
            declare const a: number;
            declare const b: number;
            declare const c: number;

            export const conditional = a === 1 /* one */ ? b : c;
            export const logical = a /* A */ && b /* B */ || c;
            """ + "\n";
        const string binaryExpected = """
            export const conditional = a === 1 /* one */ ? b : c;
            export const logical = a /* A */ && b /* B */ || c;
            """ + "\n";
        Assert.Equal(binaryExpected, Emit(binarySource, "esnext"));

        const string assertionSource = """
            declare function foo(): any;

            export const direct = foo() /* eslint-disable example */ as any;
            export const nested = (foo() /* after call */ as any).bar;
            export const nonNull = foo() /* before bang */!.bar;
            """ + "\n";
        const string assertionExpected = """
            export const direct = foo() /* eslint-disable example */;
            export const nested = foo() /* after call */.bar;
            export const nonNull = foo() /* before bang */.bar;
            """ + "\n";
        Assert.Equal(assertionExpected, Emit(assertionSource, "esnext"));
    }

    [Fact]
    public void EmitsStatementTrailingAndBeforeSemicolonCommentsOnTheOracleSide()
    {
        const string source = """
            let a: number;
            let b: number;
            let c: number;

            export function g() {
              a = 1 /* block end */
              b = 2 // line end
              c = 3
              return a + b + c;
            }
            """ + "\n";
        const string expected = """
            let a;
            let b;
            let c;
            export function g() {
                a = 1; /* block end */
                b = 2; // line end
                c = 3;
                return a + b + c;
            }
            """ + "\n";

        Assert.Equal(expected, Emit(source, "esnext"));

        const string semicolonSource = """
            declare let oldChild: any;
            declare let child: any;
            declare let context: any;

            export function test() {
              ;(oldChild as unknown as any).t = child.t // update text content
              ;(oldChild as unknown as any).d = true
              ;(context as any)[5] = [] // error handler stack
              ;(context as any)[4] = true // start top level render
            }
            """ + "\n";
        const string semicolonExpected = """
            export function test() {
                ;
                oldChild.t = child.t // update text content
                ;
                oldChild.d = true;
                context[5] = [] // error handler stack
                ;
                context[4] = true; // start top level render
            }
            """ + "\n";

        Assert.Equal(semicolonExpected, Emit(semicolonSource, "esnext"));

        const string followingLineCommentSource = """
            declare let app: any;
            declare let root: any;

            export function connect() {
              app.container = root
              // for devtools and telemetry
              ;(root as any).app = app
              root.ready = true
            }
            """ + "\n";
        const string followingLineCommentExpected = """
            export function connect() {
                app.container = root;
                root.app = app;
                root.ready = true;
            }
            """ + "\n";
        Assert.Equal(followingLineCommentExpected, Emit(followingLineCommentSource, "esnext"));
    }

    [Fact]
    public void PreservesObjectBindingSpacingAndArrowHoistedTempCommentLayout()
    {
        const string bindingSource = """
            declare const x: any;

            export const {
              // state
              a,
              b,
              // lifecycle
              c,
              d,
              // public API
              e,
              f,
              // assets
              g,
              h,
            } = x;
            """ + "\n";
        const string bindingExpected =
            "export const { \n" +
            "// state\n" +
            "a, b, \n" +
            "// lifecycle\n" +
            "c, d, \n" +
            "// public API\n" +
            "e, f, \n" +
            "// assets\n" +
            "g, h, } = x;\n";
        Assert.Equal(bindingExpected, Emit(bindingSource, "esnext"));

        const string arrowSource = """
            declare function isSymbol(v: any): boolean;

            export const f = (v: any, i: any = ''): any =>
              // Symbol.description in es2019+ so we need to cast here to pass
              // the lib: es2016 check
              isSymbol(v) ? v.description ?? i : v;

            export const singleLine = (v: any): any => /* before body */ v;
            """ + "\n";
        const string arrowExpected =
            "export const f = (v, i = '') => { var _a; \n" +
            "// Symbol.description in es2019+ so we need to cast here to pass\n" +
            "// the lib: es2016 check\n" +
            "return isSymbol(v) ? (_a = v.description) !== null && _a !== void 0 ? _a : i : v; };\n" +
            "export const singleLine = (v) => /* before body */ v;\n";
        Assert.Equal(arrowExpected, Emit(arrowSource, "es2016"));
        Assert.Equal("export const untouched = (v) => v;\n", Emit("export const untouched = (v: any): any => v;\n", "es2016"));
    }

    [Fact]
    public void PreservesRegexLiteralQuotesAndJSDocWithEmbeddedCommentMarkers()
    {
        const string source = """
            const re = /"[^"]*"/g;

            /**
             * ETag Middleware for Hono.
             *
             * app.use('/etag/*', etag())
             */
            export const etag = (value: string): boolean => re.test(value);
            """ + "\n";
        const string expected = """
            const re = /"[^"]*"/g;
            /**
             * ETag Middleware for Hono.
             *
             * app.use('/etag/*', etag())
             */
            export const etag = (value) => re.test(value);
            """ + "\n";

        Assert.Equal(expected, Emit(source, "esnext"));
    }

    [Fact]
    public void PreservesVariableInitializerInlineLineCommentSpacing()
    {
        const string source = """
            export function declarations() {
              let a: number = // line after equals
                undefined
              let b: number =
                // line next line
                undefined
              let c: number = /* block after equals */ undefined
              let d: number = /* block after equals newline */
                undefined
              return [a, b, c, d];
            }
            """ + "\n";
        const string expected =
            "export function declarations() {\n" +
            "    let a = // line after equals\n" +
            "     undefined;\n" +
            "    let b = \n" +
            "    // line next line\n" +
            "    undefined;\n" +
            "    let c = /* block after equals */ undefined;\n" +
            "    let d = /* block after equals newline */ undefined;\n" +
            "    return [a, b, c, d];\n" +
            "}\n";

        Assert.Equal(expected, Emit(source, "esnext"));
    }

    [Fact]
    public void PreservesMultilineBlockCommentsBeforeTrailingSemicolon()
    {
        const string source = """
            var x = 1 /* keep
            */;
            var y = 2;
            """ + "\n";
        const string expected = """
            "use strict";
            var x = 1 /* keep
            */;
            var y = 2;
            """ + "\n";
        Assert.Equal(expected, Emit(source, "esnext"));
        var withoutComments = Emit(source, "esnext", removeComments: true);
        Assert.DoesNotContain("/*", withoutComments);
        Assert.DoesNotContain("*/", withoutComments);

        const string tailSource = """
            var x = 1 /* keep
            */ /* tail */;
            var y = 2;
            """ + "\n";
        const string tailExpected = """
            "use strict";
            var x = 1 /* keep
            */ /* tail */;
            var y = 2;
            """ + "\n";
        Assert.Equal(tailExpected, Emit(tailSource, "esnext"));

        const string twoBlocksSource = """
            var x = 1 /* a
            */ /* b
            */;
            var y = 2;
            """ + "\n";
        const string twoBlocksExpected = """
            "use strict";
            var x = 1 /* a
            */ /* b
            */;
            var y = 2;
            """ + "\n";
        Assert.Equal(twoBlocksExpected, Emit(twoBlocksSource, "esnext"));

        const string returnSource = """
            function f() {
              return 1 /* keep
              */;
            }
            """ + "\n";
        const string returnExpected = """
            "use strict";
            function f() {
                return 1 /* keep
                */;
            }
            """ + "\n";
        Assert.Equal(returnExpected, Emit(returnSource, "esnext"));
    }

    [Fact]
    public void DoesNotTreatKeywordPropertyDivisionAsRegexLiteral()
    {
        const string source = """
            var o = { return: 4, delete: 5, await: 6 };
            var a = o.return / 2 /* outer /* inner */
            var b = o.delete / 2 /* outer /* inner */
            var c = o.await / 2 /* outer /* inner */
            var d = o?.return / 2 /* outer /* inner */
            var e = a /* between */ / b /* outer /* inner */
            var f = o.return! / 2 /* outer /* inner */
            var y = 1;
            function re() {
              return /"[^"]*"/g;
            }
            """ + "\n";
        const string expected = """
            "use strict";
            var o = { return: 4, delete: 5, await: 6 };
            var a = o.return / 2; /* outer /* inner */
            var b = o.delete / 2; /* outer /* inner */
            var c = o.await / 2; /* outer /* inner */
            var d = o?.return / 2; /* outer /* inner */
            var e = a /* between */ / b; /* outer /* inner */
            var f = o.return / 2; /* outer /* inner */
            var y = 1;
            function re() {
                return /"[^"]*"/g;
            }
            """ + "\n";
        Assert.Equal(expected, Emit(source, "esnext"));
        var withoutComments = Emit(source, "esnext", removeComments: true);
        Assert.DoesNotContain("/*", withoutComments);
        Assert.DoesNotContain("*/", withoutComments);
    }

    [Fact]
    public void DoesNotTreatIdentifierOfDivisionAsRegexLiteral()
    {
        const string source = """
            var of = 4;
            var x = of / 2 /* outer /* inner */
            var y = 1;
            """ + "\n";
        const string expected = """
            "use strict";
            var of = 4;
            var x = of / 2; /* outer /* inner */
            var y = 1;
            """ + "\n";

        Assert.Equal(expected, Emit(source, "esnext"));
        var withoutComments = Emit(source, "esnext", removeComments: true);
        Assert.DoesNotContain("/*", withoutComments);
        Assert.DoesNotContain("*/", withoutComments);
    }

    private static string Emit(string source, string target, bool removeComments = false)
    {
        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(source, "index.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        var options = new JavaScriptEmitOptions("esnext", target) { RemoveComments = removeComments };
        return new JavaScriptEmitter(options).Emit(file);
    }
}
