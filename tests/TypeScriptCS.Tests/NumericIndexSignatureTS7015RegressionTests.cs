namespace TypeScriptCS.Tests;

public sealed class NumericIndexSignatureTS7015RegressionTests
{
    private const string Ts7015Message =
        "Element implicitly has an 'any' type because index expression is not of type 'number'.";

    [Fact]
    public void ReportsTS7015ForStringKeysOnNumericOnlyIndexSignaturesAcrossDeclarationForms()
    {
        const string source = """
            const NumericExpression = class {
              [index: number]: number;
            };
            declare const expression: InstanceType<typeof NumericExpression>;
            const badExpression = expression["x"];

            class NumericDeclaration {
              [index: number]: number;
            }
            declare const declaration: NumericDeclaration;
            const badDeclaration = declaration["x"];

            interface NumericInterface {
              [index: number]: number;
            }
            declare const iface: NumericInterface;
            const badInterface = iface["x"];

            type NumericLiteral = { [index: number]: number };
            declare const literal: NumericLiteral;
            const badLiteral = literal["x"];
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [
                (5, 34, 7015, Ts7015Message),
                (11, 36, 7015, Ts7015Message),
                (17, 28, 7015, Ts7015Message),
                (21, 28, 7015, Ts7015Message),
            ],
            diagnostics);
    }

    [Fact]
    public void AllowsApplicableNumericSymbolKeyofStringAndExplicitPropertyAccesses()
    {
        const string source = """
            interface NumericOnly {
              [index: number]: number;
            }
            declare const numeric: NumericOnly;
            const numberKey: number = numeric[0];
            const numericStringKey: number = numeric["0"];
            const decimalKey: number = numeric["1.5"];

            type NumericKey = keyof NumericOnly;
            declare const numericKey: NumericKey;
            const keyofValue: number = numeric[numericKey];

            interface NumericAndSymbol {
              [index: number]: number;
              [key: symbol]: number;
            }
            declare const numericAndSymbol: NumericAndSymbol;
            const symbolValue: number = numericAndSymbol[Symbol.iterator];
            type NumericAndSymbolKey = keyof NumericAndSymbol;
            declare const numericAndSymbolKey: NumericAndSymbolKey;
            const combinedKeyofValue: number = numericAndSymbol[numericAndSymbolKey];

            interface NumericAndString {
              [index: number]: number;
              [key: string]: number;
            }
            declare const numericAndString: NumericAndString;
            const stringIndexValue: number = numericAndString["anything"];

            interface NumericAndStringAny {
              [index: number]: number;
              [key: string]: any;
            }
            declare const numericAndStringAny: NumericAndStringAny;
            const stringAnyValue = numericAndStringAny["anything"];

            interface NumericWithProperty extends NumericOnly {
              x: any;
            }
            declare const numericWithProperty: NumericWithProperty;
            const explicitAnyProperty = numericWithProperty["x"];

            declare const tag: unique symbol;
            interface NumericWithSymbolProperty {
              [index: number]: number;
              [tag]: any;
            }
            declare const symbolProperty: NumericWithSymbolProperty;
            const explicitSymbolProperty = symbolProperty[tag];

            declare const anyKey: any;
            const anyKeyValue = numeric[anyKey];
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void ReportsTS7015OnlyWhenNoImplicitAnyIsEffective()
    {
        const string source = """
            interface NumericOnly { [index: number]: number; }
            declare const numeric: NumericOnly;
            const value = numeric["x"];
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: false));
        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true, noImplicitAny: false));
        Assert.Equal(
            [(3, 23, 7015, Ts7015Message)],
            TestCompiler.CompileDiagnosticsWithPositions(source, strict: false, noImplicitAny: true));
    }
}
