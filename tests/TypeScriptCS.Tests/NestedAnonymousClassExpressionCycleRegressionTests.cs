using System.Diagnostics;
using TypeScriptCS.Semantic;

namespace TypeScriptCS.Tests;

public sealed class NestedAnonymousClassExpressionCycleRegressionTests
{
    [Fact]
    public void NestedAnonymousClassExpressionNoIndexValidControlCompilesCleanly()
    {
        const string source = """
            class Base {
              probe = new (class extends Base {
                inner = new (class extends Base { leaf = 1; })();
              })();
            }
            const probe = new Base().probe;
            const leaf: number = probe.inner.leaf;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void NestedAnonymousClassExpressionNoIndexMismatchMatchesOracleDiagnostic()
    {
        const string source = """
            class Base {
              probe = new (class extends Base {
                inner = new (class extends Base { leaf = 1; })();
              })();
            }
            const bad: string = new Base().probe.inner.leaf;
            """;

        var diagnostic = Assert.Single(
            TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));
        Assert.Equal(
            (6, 7, 2322, "Type 'number' is not assignable to type 'string'."),
            diagnostic);
    }

    [Fact]
    public void NestedAnonymousClassExpressionWithIndexRetainsDownstreamMismatch()
    {
        const string source = """
            class Base {
              [key: string]: unknown;
              probe = new (class extends Base {
                inner = new (class extends Base { leaf = 1; })();
              })();
            }
            const bad: string = new Base().probe.inner.leaf;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(
            (7, 7, 2322, "Type 'number' is not assignable to type 'string'."),
            diagnostic);
        Assert.DoesNotContain(diagnostics, static candidate => candidate.Code == 7022);
    }

    [Fact]
    public async Task NestedAnonymousClassExpressionNoIndexAccessCompletesInIsolatedCliProcess()
    {
        const string source = """
            class Base {
              probe = new (class extends Base {
                inner = new (class extends Base { leaf = 1; })();
              })();
            }
            const bad: string = new Base().probe.inner.leaf;
            """;

        var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-nested-anon-cycle", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "index.ts"), source);
            var cliAssembly = Path.Combine(AppContext.BaseDirectory, "tscs.dll");
            Assert.True(File.Exists(cliAssembly), $"Missing CLI test build '{cliAssembly}'.");
            var host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            if (string.IsNullOrWhiteSpace(host))
            {
                host = "dotnet";
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = host,
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.ArgumentList.Add(cliAssembly);
            startInfo.ArgumentList.Add("--strict");
            startInfo.ArgumentList.Add("--noEmit");
            startInfo.ArgumentList.Add("--pretty");
            startInfo.ArgumentList.Add("false");
            startInfo.ArgumentList.Add("--skipLibCheck");
            startInfo.ArgumentList.Add("index.ts");

            using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start the CLI process.");
            try
            {
                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await process.WaitForExitAsync(timeout.Token);
                var stdout = (await stdoutTask).Replace("\r\n", "\n");
                var stderr = (await stderrTask).Replace("\r\n", "\n");

                Assert.Equal(2, process.ExitCode);
                Assert.Equal(string.Empty, stderr);
                Assert.Contains(
                    "index.ts(6,7): error TS2322: Type 'number' is not assignable to type 'string'.",
                    stdout,
                    StringComparison.Ordinal);
                Assert.DoesNotContain("TS7022", stdout, StringComparison.Ordinal);
            }
            finally
            {
                if (!process.HasExited)
                {
                    try
                    {
                        process.Kill(entireProcessTree: true);
                        process.WaitForExit(5000);
                    }
                    catch (InvalidOperationException)
                    {
                    }
                    catch (System.ComponentModel.Win32Exception)
                    {
                    }
                }
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void NormalAnonymousClassExpressionKeepsExistingDiagnostics()
    {
        const string valid = """
            class Base {
              baseValue = 1;
            }
            const C = class extends Base {
              own = 2;
            };
            const c = new C();
            const ok: number = c.baseValue + c.own;
            """;
        const string mismatch = """
            const C = class {
              value = 1;
            };
            const bad: string = new C().value;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(valid, strict: true));
        var diagnostic = Assert.Single(
            TestCompiler.CompileDiagnosticsWithPositions(mismatch, strict: true));
        Assert.Equal(
            (4, 7, 2322, "Type 'number' is not assignable to type 'string'."),
            diagnostic);
    }

    [Fact]
    public void ArrowReturningClassExpressionDoesNotInjectCircularityDiagnostic()
    {
        const string valid = """
            class Base {
              [key: string]: unknown;
              probe = () => class extends Base {};
            }
            """;
        const string mismatch = """
            class Base {
              [key: string]: unknown;
              probe = () => class extends Base {};
            }
            const bad: string = new Base().probe;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(valid, strict: true));
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(mismatch, strict: true);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(
            (5, 7, 2322, "Type '() => Anonymous class' is not assignable to type 'string'."),
            diagnostic);
        Assert.DoesNotContain(diagnostics, static candidate => candidate.Code == 7022);
    }

    [Fact]
    public void SharedObjectMemberResolutionReturnsProvisionalAcrossAllFourTablesWithoutCaching()
    {
        ObjectType? subject = null;
        var propertyCalls = 0;
        var indexCalls = 0;
        var callCalls = 0;
        var constructCalls = 0;

        subject = new ObjectType(
            name: null,
            propertyResolver: () =>
            {
                propertyCalls++;
                Assert.Same(ProvisionalTypeList<TsProperty>.Instance, subject!.Properties);
                Assert.Same(ProvisionalTypeList<IndexSignatureType>.Instance, subject.IndexSignatures);
                Assert.Same(ProvisionalTypeList<FunctionType>.Instance, subject.CallSignatures);
                Assert.Same(ProvisionalTypeList<ConstructorType>.Instance, subject.ConstructSignatures);
                return [new TsProperty("value", PrimitiveType.Number, false, false)];
            },
            indexSignatureResolver: () =>
            {
                indexCalls++;
                Assert.Single(subject!.Properties);
                Assert.Same(ProvisionalTypeList<IndexSignatureType>.Instance, subject.IndexSignatures);
                Assert.Same(ProvisionalTypeList<FunctionType>.Instance, subject.CallSignatures);
                Assert.Same(ProvisionalTypeList<ConstructorType>.Instance, subject.ConstructSignatures);
                return [new IndexSignatureType(PrimitiveType.String, PrimitiveType.Number)];
            },
            callSignatureResolver: () =>
            {
                callCalls++;
                Assert.Single(subject!.Properties);
                Assert.Single(subject.IndexSignatures);
                Assert.Same(ProvisionalTypeList<FunctionType>.Instance, subject.CallSignatures);
                Assert.Same(ProvisionalTypeList<ConstructorType>.Instance, subject.ConstructSignatures);
                return [new FunctionType([], PrimitiveType.Number)];
            },
            constructSignatureResolver: () =>
            {
                constructCalls++;
                Assert.Single(subject!.Properties);
                Assert.Single(subject.IndexSignatures);
                Assert.Single(subject.CallSignatures);
                Assert.Same(ProvisionalTypeList<ConstructorType>.Instance, subject.ConstructSignatures);
                return [new ConstructorType([], new ObjectType("Made"))];
            });

        Assert.Single(subject.Properties);
        Assert.Single(subject.IndexSignatures);
        Assert.Single(subject.CallSignatures);
        Assert.Single(subject.ConstructSignatures);
        Assert.Equal((1, 1, 1, 1), (propertyCalls, indexCalls, callCalls, constructCalls));

        Assert.Single(subject.Properties);
        Assert.Single(subject.IndexSignatures);
        Assert.Single(subject.CallSignatures);
        Assert.Single(subject.ConstructSignatures);
        Assert.Equal((1, 1, 1, 1), (propertyCalls, indexCalls, callCalls, constructCalls));
    }

    [Fact]
    public void ThrowingSignatureResolverClearsSharedResolvingStateAndDoesNotCacheProvisional()
    {
        ObjectType? subject = null;
        var indexCalls = 0;
        subject = new ObjectType(
            name: null,
            propertyResolver: () => [new TsProperty("value", PrimitiveType.Number, false, false)],
            indexSignatureResolver: () =>
            {
                indexCalls++;
                if (indexCalls == 1)
                {
                    Assert.Single(subject!.Properties);
                    Assert.Same(ProvisionalTypeList<IndexSignatureType>.Instance, subject.IndexSignatures);
                    throw new InvalidOperationException("resolver failure");
                }

                Assert.Single(subject!.Properties);
                return [new IndexSignatureType(PrimitiveType.String, PrimitiveType.Number)];
            });

        Assert.Single(subject.Properties);
        Assert.Throws<InvalidOperationException>(() => _ = subject.IndexSignatures);
        var signature = Assert.Single(subject.IndexSignatures);
        Assert.Equal(PrimitiveType.Number, signature.ValueType);
        Assert.Equal(2, indexCalls);
    }
}
