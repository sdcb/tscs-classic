namespace TypeScriptCS.Tests;

public sealed class VueArrayConditionalSpreadRegressionTests
{
    [Fact]
    public void ConditionalArrayPropertyPreservesContextualLiteralElements()
    {
        const string source = """
            type PluginConfig =
              | 'typescript'
              | 'decorators'
              | ['decorators', { allowCallParenthesized?: boolean }];
            declare const plugins: PluginConfig[] | undefined;
            interface BabelOptions {
              plugins?: PluginConfig[];
            }
            const variable: BabelOptions = {
              plugins: plugins ? [...plugins, 'typescript'] : ['typescript'],
            };
            const withoutSpread: BabelOptions = {
              plugins: plugins ? ['typescript'] : ['typescript'],
            };
            declare function parse(options: BabelOptions): void;
            parse({
              plugins: plugins ? [...plugins, 'typescript'] : ['typescript'],
            });
            void variable;
            void withoutSpread;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void ConditionalArrayPropertyStillRejectsUnknownLiteral()
    {
        const string source = """
            type PluginConfig =
              | 'typescript'
              | ['decorators', { allowCallParenthesized?: boolean }];
            declare const plugins: PluginConfig[] | undefined;
            interface BabelOptions {
              plugins?: PluginConfig[];
            }
            const invalid: BabelOptions = {
              plugins: plugins ? [...plugins, 'not-a-plugin'] : ['typescript'],
            };
            void invalid;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source));
        Assert.Equal((9, 3, 2322), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Contains("\"not-a-plugin\"", diagnostic.Message, StringComparison.Ordinal);
    }
}
