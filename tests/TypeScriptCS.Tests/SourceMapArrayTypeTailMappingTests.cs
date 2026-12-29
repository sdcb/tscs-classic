using System.Text.Json;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Emit;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class SourceMapArrayTypeTailMappingTests
{
    [Fact]
    public void ArrayTypeTailMappingsMatchPinnedOracleAtEs2016()
    {
        // Reduced from the Vue r6 emit corpus (ES2016/ESNext): as-expressions, uninitialized
        // typed declarations, nested/parenthesized array types, and return statements.
        var expectedMappings =
            "AACA,MAAM,MAAM,GAAG,KAAK,CAAC,QAAmB,CAAA;AACxC,IAAI,OAAiB,CAAA;AACrB,IAAI,GAAiB,CAAA;AACrB,MAAM,QAAQ,GAAG,WAAW,CAAC,QAAmB,CAAA;AAChD,MAAM,IAAI,GAAG,QAAQ,CAAC,IAAI,EAAoC,CAAA;AAC9D,MAAM,IAAI,GAAG,MAAM,CAAC,IAAI,CAAC,SAAS,CAA+B,CAAA;AACjE,MAAM,MAAM,GAAG,MAAwC,CAAA;AACvD,MAAM,SAAS,GAAI,GAAyB,CAAC,SAAkC,CAAA;AAC/E,MAAM,QAAQ,GAAG,MAAkB,CAAC;AACpC,IAAI,WAAW,GAAa,EAAE,CAAA;AAC9B,SAAS,IAAI,CAAC,QAAa;IACzB,OAAO,QAAQ,CAAC,IAAI,EAAyB,CAAA;AAC/C,CAAC";

        Assert.Equal(expectedMappings, GetMappings(PositiveSource, "esnext", "es2016"));
    }

    [Fact]
    public void ArrayTypeTailMappingsMatchPinnedOracleAtEs2022()
    {
        // Hono r6 emit uses ES2022/ES2020; the source map tail is configuration-independent.
        var expectedMappings =
            "AACA,MAAM,MAAM,GAAG,KAAK,CAAC,QAAmB,CAAA;AACxC,IAAI,OAAiB,CAAA;AACrB,IAAI,GAAiB,CAAA;AACrB,MAAM,QAAQ,GAAG,WAAW,CAAC,QAAmB,CAAA;AAChD,MAAM,IAAI,GAAG,QAAQ,CAAC,IAAI,EAAoC,CAAA;AAC9D,MAAM,IAAI,GAAG,MAAM,CAAC,IAAI,CAAC,SAAS,CAA+B,CAAA;AACjE,MAAM,MAAM,GAAG,MAAwC,CAAA;AACvD,MAAM,SAAS,GAAI,GAAyB,CAAC,SAAkC,CAAA;AAC/E,MAAM,QAAQ,GAAG,MAAkB,CAAC;AACpC,IAAI,WAAW,GAAa,EAAE,CAAA;AAC9B,SAAS,IAAI,CAAC,QAAa;IACzB,OAAO,QAAQ,CAAC,IAAI,EAAyB,CAAA;AAC/C,CAAC";

        Assert.Equal(expectedMappings, GetMappings(PositiveSource, "es2020", "es2022"));
    }

    [Fact]
    public void NonArrayAndInteriorArrayTypesKeepPinnedOracleMappings()
    {
        // Negative regression: scalar assertions, Array<T> references, parenthesized array
        // assertions followed by member access, erased type aliases, and plain identifiers
        // must keep the pinned oracle mappings without extra or shifted tail segments.
        const string source = """
            import type { Marker } from "./dep";
            let scalar: number
            let generic: Array<string>
            const assertedScalar = value as string
            const member = (values as string[]).length
            type Erased = string[]
            const plain = value
            """;
        var expectedMappings =
            "AACA,IAAI,MAAc,CAAA;AAClB,IAAI,OAAsB,CAAA;AAC1B,MAAM,cAAc,GAAG,KAAe,CAAA;AACtC,MAAM,MAAM,GAAI,MAAmB,CAAC,MAAM,CAAA;AAE1C,MAAM,KAAK,GAAG,KAAK,CAAA";

        Assert.Equal(expectedMappings, GetMappings(source, "esnext", "es2016"));
    }

    private const string PositiveSource = """
        import type { Marker } from "./dep";
        const vnodes = vnode.children as VNode[]
        let setters: Setter[]
        let ret: VNodeChild[]
        const children = parentVNode.children as VNode[]
        const flat = children.flat() as unknown as HtmlEscapedString[]
        const keys = Object.keys(ENCODINGS) as (keyof typeof ENCODINGS)[]
        const nested = values as Promise<HtmlEscapedString[]>[]
        const callbacks = (str as HtmlEscapedString).callbacks as HtmlEscapedCallback[]
        const withSemi = values as string[];
        let initialized: Setter[] = []
        function read(children: any): HtmlEscapedString[] {
          return children.flat() as HtmlEscapedString[]
        }
        """;

    private static string GetMappings(string source, string moduleKind, string target)
    {
        var diagnostics = new DiagnosticBag();
        var syntax = Parser.ParseSourceFile(SourceText.FromString(source, "input.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);

        var result = new JavaScriptEmitter(new JavaScriptEmitOptions(moduleKind, target)).EmitWithSourceMap(
            syntax,
            "input.js",
            "input.ts");
        using var document = JsonDocument.Parse(result.SourceMap);
        return document.RootElement.GetProperty("mappings").GetString() ?? string.Empty;
    }
}
