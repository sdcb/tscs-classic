using System.Text.Json;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Emit;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class SourceMapEnumVariableMappingTests
{
    [Fact]
    public void ExportedEnumVariableDeclarationListMappingMatchesPinnedOracle()
    {
        const string source = """
            export enum Mode {
              A,
            }
            """;
        const string expectedMappings =
            "AAAA,MAAM,CAAN,IAAY,IAEX;AAFD,WAAY,IAAI;IACd,yBAAC,CAAA;AACH,CAAC,EAFW,IAAI,KAAJ,IAAI,QAEf";

        Assert.Equal(expectedMappings, GetMappings(source));
    }

    [Fact]
    public void PreservedConstEnumVariableDeclarationListMappingMatchesPinnedOracle()
    {
        const string source = """
            export const enum Kept {
              A,
            }
            """;
        const string expectedMappings =
            "AAAA,MAAM,CAAN,IAAkB,IAEjB;AAFD,WAAkB,IAAI;IACpB,yBAAC,CAAA;AACH,CAAC,EAFiB,IAAI,KAAJ,IAAI,QAErB";

        Assert.Equal(
            expectedMappings,
            GetMappings(source, new JavaScriptEmitOptions("esnext", "es2016") { PreserveConstEnums = true }));
    }

    [Fact]
    public void UnexportedEnumDoesNotGainAnExportBoundaryMapping()
    {
        const string source = """
            enum Mode {
              A,
            }
            """;
        const string expectedMappings =
            ";AAAA,IAAK,IAEJ;AAFD,WAAK,IAAI;IACP,yBAAC,CAAA;AACH,CAAC,EAFI,IAAI,KAAJ,IAAI,QAER";

        Assert.Equal(expectedMappings, GetMappings(source));
    }

    [Fact]
    public void AmbientEnumDoesNotAddMappings()
    {
        const string source = """
            export declare enum Ambient {
              A,
            }
            """;

        var (javaScript, mappings) = GetEmission(source);

        Assert.Equal(string.Empty, mappings);
        Assert.DoesNotContain("Ambient", javaScript);
    }

    [Fact]
    public void NamespaceEnumKeepsIndentedLetMappingWithoutAnExportBoundaryDuplicate()
    {
        const string source = """
            export namespace Scope {
              export enum Nested {
                A,
              }
            }
            """;
        var mappings = GetMappings(source).Split(';');

        Assert.Equal("IACpB,IAAY,MAEX", mappings[2]);
    }

    private static string GetMappings(string source, JavaScriptEmitOptions? options = null) =>
        GetEmission(source, options).Mappings;

    private static (string JavaScript, string Mappings) GetEmission(
        string source,
        JavaScriptEmitOptions? options = null)
    {
        var diagnostics = new DiagnosticBag();
        var syntax = Parser.ParseSourceFile(SourceText.FromString(source, "input.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);

        var result = new JavaScriptEmitter(options ?? new JavaScriptEmitOptions("esnext", "es2016"))
            .EmitWithSourceMap(syntax, "input.js", "input.ts");
        using var document = JsonDocument.Parse(result.SourceMap);
        return (result.JavaScript, document.RootElement.GetProperty("mappings").GetString() ?? string.Empty);
    }
}
