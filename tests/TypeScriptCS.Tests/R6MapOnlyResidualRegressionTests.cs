using System.Text.Json;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Emit;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class R6MapOnlyResidualRegressionTests
{
    [Fact]
    public void SpacedAndConsecutiveArrayBindingElisionsMatchPinnedOracle()
    {
        const string source = """
            function picks(a: number, b: number, c: number) {
                const [x, , y] = [a, b, c];
                const [p, , , q] = [a, b, c, a];
                const [ , lead] = [a, b];
                const [tight, ,tail] = [a, b, c];
                const [noHole, normal] = [a, b];
                return [x, y, p, q, lead, tight, tail, noHole, normal];
            }
            """;
        const string expectedJavaScript = """
            "use strict";
            function picks(a, b, c) {
                const [x, , y] = [a, b, c];
                const [p, , , q] = [a, b, c, a];
                const [, lead] = [a, b];
                const [tight, , tail] = [a, b, c];
                const [noHole, normal] = [a, b];
                return [x, y, p, q, lead, tight, tail, noHole, normal];
            }
            //# sourceMappingURL=input.js.map
            """;
        const string expectedMappings = ";AAAA,SAAS,KAAK,CAAC,CAAS,EAAE,CAAS,EAAE,CAAS;IAC1C,MAAM,CAAC,CAAC,EAAE,AAAD,EAAG,CAAC,CAAC,GAAG,CAAC,CAAC,EAAE,CAAC,EAAE,CAAC,CAAC,CAAC;IAC3B,MAAM,CAAC,CAAC,EAAE,AAAD,EAAG,AAAD,EAAG,CAAC,CAAC,GAAG,CAAC,CAAC,EAAE,CAAC,EAAE,CAAC,EAAE,CAAC,CAAC,CAAC;IAChC,MAAM,CAAE,AAAD,EAAG,IAAI,CAAC,GAAG,CAAC,CAAC,EAAE,CAAC,CAAC,CAAC;IACzB,MAAM,CAAC,KAAK,EAAE,AAAD,EAAE,IAAI,CAAC,GAAG,CAAC,CAAC,EAAE,CAAC,EAAE,CAAC,CAAC,CAAC;IACjC,MAAM,CAAC,MAAM,EAAE,MAAM,CAAC,GAAG,CAAC,CAAC,EAAE,CAAC,CAAC,CAAC;IAChC,OAAO,CAAC,CAAC,EAAE,CAAC,EAAE,CAAC,EAAE,CAAC,EAAE,IAAI,EAAE,KAAK,EAAE,IAAI,EAAE,MAAM,EAAE,MAAM,CAAC,CAAC;AAC3D,CAAC";

        var result = Emit(source, "es2016");

        Assert.Equal(expectedJavaScript, result.JavaScript);
        Assert.Equal(expectedMappings, GetMappings(result));
    }

    [Fact]
    public void OptionalCallNullishArrowBoundaryMappingsMatchPinnedOracle()
    {
        const string source = """
            declare const msg: string;
            declare const args: any[];
            const text = msg + args.map(a => a.toString?.() ?? JSON.stringify(a)).join('');
            const callOnly = args.map(a => a.toString?.()).join('');
            const nullishOnly = args.map(a => a.value ?? JSON.stringify(a)).join('');
            const parenthesized = args.map(a => (a.toString?.() ?? JSON.stringify(a))).join('');
            const asserted = args.map(a => (a.toString?.() ?? JSON.stringify(a)) as string).join('');
            """;
        const string expectedJavaScript = """
            "use strict";
            const text = msg + args.map(a => { var _a; var _b; return (_b = (_a = a.toString) === null || _a === void 0 ? void 0 : _a.call(a)) !== null && _b !== void 0 ? _b : JSON.stringify(a); }).join('');
            const callOnly = args.map(a => { var _a; return (_a = a.toString) === null || _a === void 0 ? void 0 : _a.call(a); }).join('');
            const nullishOnly = args.map(a => { var _a; return (_a = a.value) !== null && _a !== void 0 ? _a : JSON.stringify(a); }).join('');
            const parenthesized = args.map(a => { var _a; var _b; return ((_b = (_a = a.toString) === null || _a === void 0 ? void 0 : _a.call(a)) !== null && _b !== void 0 ? _b : JSON.stringify(a)); }).join('');
            const asserted = args.map(a => { var _a; var _b; return ((_b = (_a = a.toString) === null || _a === void 0 ? void 0 : _a.call(a)) !== null && _b !== void 0 ? _b : JSON.stringify(a)); }).join('');
            //# sourceMappingURL=input.js.map
            """;
        const string expectedMappings = ";AAEA,MAAM,IAAI,GAAG,GAAG,GAAG,IAAI,CAAC,GAAG,CAAC,CAAC,CAAC,EAAE,gCAAC,MAAA,CAAC,CAAC,QAAQ,+CAAV,CAAC,CAAa,mCAAI,IAAI,CAAC,SAAS,CAAC,CAAC,CAAC,GAAA,CAAC,CAAC,IAAI,CAAC,EAAE,CAAC,CAAC;AAC/E,MAAM,QAAQ,GAAG,IAAI,CAAC,GAAG,CAAC,CAAC,CAAC,EAAE,WAAC,OAAA,MAAA,CAAC,CAAC,QAAQ,+CAAV,CAAC,CAAa,CAAA,CAAA,CAAC,AAAD,CAAC,CAAC,IAAI,CAAC,EAAE,CAAC,CAAC;AACxD,MAAM,WAAW,GAAG,IAAI,CAAC,GAAG,CAAC,CAAC,CAAC,EAAE,wBAAC,CAAC,CAAC,KAAK,mCAAI,IAAI,CAAC,SAAS,CAAC,CAAC,CAAC,GAAA,CAAC,CAAC,IAAI,CAAC,EAAE,CAAC,CAAC;AACzE,MAAM,aAAa,GAAG,IAAI,CAAC,GAAG,CAAC,CAAC,CAAC,EAAE,mBAAC,OAAA,OAAC,MAAA,CAAC,CAAC,QAAQ,+CAAV,CAAC,CAAa,mCAAI,IAAI,CAAC,SAAS,CAAC,CAAC,CAAC,CAAC,CAAA,CAAA,CAAC,AAAD,CAAC,CAAC,IAAI,CAAC,EAAE,CAAC,CAAC;AACpF,MAAM,QAAQ,GAAG,IAAI,CAAC,GAAG,CAAC,CAAC,CAAC,EAAE,mBAAC,OAAA,OAAC,MAAA,CAAC,CAAC,QAAQ,+CAAV,CAAC,CAAa,mCAAI,IAAI,CAAC,SAAS,CAAC,CAAC,CAAC,CAAW,CAAA,CAAA,CAAC,AAAD,CAAC,CAAC,IAAI,CAAC,EAAE,CAAC,CAAC";

        var result = Emit(source, "es2016");

        Assert.Equal(expectedJavaScript, result.JavaScript);
        Assert.Equal(expectedMappings, GetMappings(result));
    }

    [Fact]
    public void CommentedCaseFallthroughsKeepClauseEndMappings()
    {
        const string source = """
            declare const x: number;
            declare function emitError(code: string): void;
            enum State { Dq, Sq, Nq }
            function run(state: State) {
              switch (state) {
                    case State.Dq: // "
                    case State.Sq: // '
                    case State.Nq:
                      emitError('tag')
                      break
              }
            }
            """;
        const string expectedMappings = ";AAEA,IAAK,KAAoB;AAAzB,WAAK,KAAK;IAAG,6BAAE,CAAA;IAAE,6BAAE,CAAA;IAAE,6BAAE,CAAA;AAAC,CAAC,EAApB,KAAK,KAAL,KAAK,QAAe;AACzB,SAAS,GAAG,CAAC,KAAY;IACvB,QAAQ,KAAK,EAAE,CAAC;QACV,KAAK,KAAK,CAAC,EAAE,CAAC,CAAC,IAAI;QACnB,KAAK,KAAK,CAAC,EAAE,CAAC,CAAC,IAAI;QACnB,KAAK,KAAK,CAAC,EAAE;YACX,SAAS,CAAC,KAAK,CAAC,CAAA;YAChB,MAAK;IACb,CAAC;AACH,CAAC";

        var result = Emit(source, "es2016");

        Assert.Contains("case State.Dq: // \"", result.JavaScript);
        Assert.Contains("case State.Sq: // '", result.JavaScript);
        Assert.Equal(expectedMappings, GetMappings(result));
    }

    [Fact]
    public void CommentedAndUncommentedEmptyDefaultsMatchPinnedOracle()
    {
        const string source = """
            declare const x: number;
            declare function use(value: number): void;
            function run(value: number): void {
              switch (value) {
                case 1: // fallthrough
                case 2: // body comment
                  use(value)
                  break
                case 3:
                  break
                default: // default fallthrough
              }
              switch (value) {
                default:
              }
            }
            """;
        const string expectedJavaScript = """
            "use strict";
            function run(value) {
                switch (value) {
                    case 1: // fallthrough
                    case 2: // body comment
                        use(value);
                        break;
                    case 3:
                        break;
                    default: // default fallthrough
                }
                switch (value) {
                    default:
                }
            }
            //# sourceMappingURL=input.js.map
            """;
        const string expectedMappings = ";AAEA,SAAS,GAAG,CAAC,KAAa;IACxB,QAAQ,KAAK,EAAE,CAAC;QACd,KAAK,CAAC,CAAC,CAAC,cAAc;QACtB,KAAK,CAAC,EAAE,eAAe;YACrB,GAAG,CAAC,KAAK,CAAC,CAAA;YACV,MAAK;QACP,KAAK,CAAC;YACJ,MAAK;QACP,QAAQ,CAAC,sBAAsB;IACjC,CAAC;IACD,QAAQ,KAAK,EAAE,CAAC;QACd,QAAQ;IACV,CAAC;AACH,CAAC";

        var result = Emit(source, "es2016");

        Assert.Equal(expectedJavaScript, result.JavaScript);
        Assert.Equal(expectedMappings, GetMappings(result));
    }

    private static JavaScriptEmitResult Emit(string source, string target)
    {
        var diagnostics = new DiagnosticBag();
        var syntax = Parser.ParseSourceFile(SourceText.FromString(source, "input.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        return new JavaScriptEmitter(new JavaScriptEmitOptions("esnext", target)).EmitWithSourceMap(
            syntax,
            "input.js",
            "input.ts");
    }

    private static string GetMappings(JavaScriptEmitResult result)
    {
        using var document = JsonDocument.Parse(result.SourceMap);
        return document.RootElement.GetProperty("mappings").GetString() ?? string.Empty;
    }
}
