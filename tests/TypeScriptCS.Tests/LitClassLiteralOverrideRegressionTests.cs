namespace TypeScriptCS.Tests;

public sealed class LitClassLiteralOverrideRegressionTests
{
    [Fact]
    public void PreservesConstLiteralOnReadonlyOverrideField()
    {
        const string source = """
            const PROPERTY_PART = 3;
            class AttributePart {
              readonly type: 1 | 3 | 4 | 5 = 1;
            }
            class PropertyPart extends AttributePart {
              override readonly type = PROPERTY_PART;
            }
            declare const propertyPart: PropertyPart;
            const exact: 3 = propertyPart.type;
            const base: AttributePart = propertyPart;
            const ctor: abstract new (...args: any) => AttributePart = PropertyPart;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022"));
    }

    [Fact]
    public void PreservesDirectReadonlyLiteralFieldTypes()
    {
        const string source = """
            class Literals {
              readonly positive = 1;
              readonly negative = -1;
              readonly text = "value";
            }
            declare const literals: Literals;
            const positive: 1 = literals.positive;
            const negative: -1 = literals.negative;
            const text: "value" = literals.text;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022"));
    }

    [Fact]
    public void DestructuredConstructorsSatisfyInstanceTypeConstraint()
    {
        const string source = """
            class BasePart {
              readonly tag = 2;
            }
            class OtherPart {}
            const table = { _part: BasePart, _other: OtherPart };
            const {_part: Part} = table;
            type Part = InstanceType<typeof Part>;
            declare const part: Part;
            const tag: 2 = part.tag;
            const ctor: abstract new (...args: any) => any = Part;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022"));
    }

    [Fact]
    public void ClassMethodNameDoesNotOverwriteOuterBinding()
    {
        const string source = """
            export function render(): number {
              return 1;
            }
            class CacheDirective {
              render(value: unknown) {
                return [value];
              }
              update(): number {
                return render();
              }
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es2022"));
    }

    [Fact]
    public void ReportsIncompatibleOverrideAndMutableFieldRelations()
    {
        const string source = """
            const ONE = 1;
            const THREE = 3;
            class Base {
              readonly type: 1 | 2 = ONE;
            }
            class Bad extends Base {
              override readonly type = THREE;
            }
            class Mutable extends Base {
              override type = ONE;
            }
            const bad: Base = new Bad();
            const mutable: Base = new Mutable();
            """;

        // Fixed Go oracle (microsoft/typescript-go@89d5d5b2, tsgo 7.1.0-dev,
        // SHA-256 28FF1FEF...36E5): the two incompatible override fields report
        // TS2416 at (7,21) and (10,12), while the Base assignments retain TS2322
        // at (12,7) and (13,7). The pre-integration assertion recorded only the
        // latter two because the heritage check missed the member diagnostics.
        Assert.Equal(
            [(7, 2416), (10, 2416), (12, 2322), (13, 2322)],
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2022", sortByFile: false)
                .Select(static diagnostic => (diagnostic.Line, diagnostic.Code)));
    }
}
