using TypeScriptCS.Diagnostics;
using TypeScriptCS.Emit;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class NamedExportTrailingCommaRegressionTests
{
    [Fact]
    public void PreservesOriginalNamedExportTrailingCommaAfterErasedSpecifiers()
    {
        const string source =
            "const value1 = 1;\n" +
            "const value2 = 2;\n" +
            "type ErasedA = number;\n" +
            "type ErasedB = number;\n" +
            "export { value1, type ErasedA, };\n" +
            "export { value2, type ErasedA, type ErasedB, };\n" +
            "export { value1 as renamedValue1, type ErasedA, } from './m';\n" +
            "export { type ErasedA, value2 as renamedValue2, type ErasedB, };\n";

        var diagnostics = new DiagnosticBag();
        var syntax = Parser.ParseSourceFile(SourceText.FromString(source, "index.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);

        Assert.Equal(
            "const value1 = 1;\n" +
            "const value2 = 2;\n" +
            "export { value1, };\n" +
            "export { value2, };\n" +
            "export { value1 as renamedValue1, } from './m';\n" +
            "export { value2 as renamedValue2, };\n",
            new JavaScriptEmitter(new JavaScriptEmitOptions("esnext", "es2020")).Emit(syntax));
    }

    [Fact]
    public void OmitsNamedExportTrailingCommaWhenOriginalClauseHasNoneOrNoValueSurvives()
    {
        const string source =
            "const value1 = 1;\n" +
            "const value2 = 2;\n" +
            "type ErasedA = number;\n" +
            "type ErasedB = number;\n" +
            "export { value1, type ErasedA };\n" +
            "export { value2, type ErasedA, type ErasedB } from './m';\n" +
            "export { type ErasedA as onlyA, type ErasedB as onlyB, };\n";

        var diagnostics = new DiagnosticBag();
        var syntax = Parser.ParseSourceFile(SourceText.FromString(source, "index.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);

        Assert.Equal(
            "const value1 = 1;\n" +
            "const value2 = 2;\n" +
            "export { value1 };\n" +
            "export { value2 } from './m';\n",
            new JavaScriptEmitter(new JavaScriptEmitOptions("esnext", "es2020")).Emit(syntax));
    }
}
