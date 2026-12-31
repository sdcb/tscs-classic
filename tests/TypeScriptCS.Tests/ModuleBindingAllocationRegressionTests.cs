using System.Text;

namespace TypeScriptCS.Tests;

public sealed class ModuleBindingAllocationRegressionTests
{
    [Fact]
    public void MergedExportGroupPreservesDiagnosticsAfterGrowingBeyondInitialList()
    {
        const string source = """
            declare module 'grow-merged' {
              export function merged(value: number): number;
              export function merged(value: string): string;
              export function merged(value: boolean): boolean;
              export function merged(value: object): object;
              export function merged(value: unknown): unknown;
              export default merged;
              namespace merged {
                const hidden: number;
              }
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnostics(
            source,
            target: "es2015",
            module: "commonjs");

        Assert.Equal(6, diagnostics.Count);
        Assert.All(diagnostics, static diagnostic =>
        {
            Assert.Equal(2395, diagnostic.Code);
            Assert.Equal(
                "Individual declarations in merged declaration 'merged' must be all exported or all local.",
                diagnostic.Message);
        });
    }

    [Fact]
    public void UniqueExportedNamesBindWithoutDiagnostics()
    {
        var builder = new StringBuilder();
        for (var index = 0; index < 64; index++)
        {
            builder.Append("export interface Unique")
                .Append(index)
                .Append(" { value: number }\n");
            builder.Append("export const unique")
                .Append(index)
                .Append(": Unique")
                .Append(index)
                .Append(" = { value: ")
                .Append(index)
                .Append(" };\n");
        }

        Assert.Empty(TestCompiler.CompileDiagnostics(
            builder.ToString(),
            target: "es2015",
            module: "commonjs"));
    }
}
