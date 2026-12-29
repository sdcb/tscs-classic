using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

public sealed class NoImplicitThisOptionRegressionTests
{
    [Fact]
    public void EffectiveNoImplicitThisUsesStrictFallbackAndExplicitOverride()
    {
        var options = new CompilerOptions();
        Assert.Null(options.Strict);
        Assert.Null(options.NoImplicitThis);
        Assert.True(options.EffectiveStrict);
        Assert.True(options.EffectiveNoImplicitThis);

        options.Strict = false;
        Assert.False(options.EffectiveNoImplicitThis);

        options.NoImplicitThis = true;
        Assert.False(options.EffectiveStrict);
        Assert.True(options.EffectiveNoImplicitThis);

        options.Strict = true;
        options.NoImplicitThis = false;
        Assert.True(options.EffectiveStrict);
        Assert.False(options.EffectiveNoImplicitThis);

        options.NoImplicitThis = null;
        Assert.True(options.EffectiveNoImplicitThis);
    }

    [Fact]
    public void ConfigAndExtendsApplyNoImplicitThisWithStrictFallback()
    {
        const string source = "function f() {\n  return this.x;\n}\n";
        const string baseStrictTrue = """
            {
              "compilerOptions": {
                "strict": true,
                "noEmit": true,
                "skipDefaultLibCheck": true
              }
            }
            """;

        var strictWithExplicitFalse = LoadAndCompile(
            ("base.json", baseStrictTrue),
            ("tsconfig.json", """
                {
                  "extends": "./base.json",
                  "compilerOptions": { "noImplicitThis": false },
                  "files": ["index.ts"]
                }
                """),
            ("index.ts", source));
        Assert.True(strictWithExplicitFalse.Options.EffectiveStrict);
        Assert.False(strictWithExplicitFalse.Options.NoImplicitThis);
        Assert.False(strictWithExplicitFalse.Options.EffectiveNoImplicitThis);
        Assert.Empty(strictWithExplicitFalse.Diagnostics);

        var explicitTrueWithStrictFalse = LoadAndCompile(
            ("base.json", """
                {
                  "compilerOptions": {
                    "noImplicitThis": true,
                    "noEmit": true,
                    "skipDefaultLibCheck": true
                  }
                }
                """),
            ("tsconfig.json", """
                {
                  "extends": "./base.json",
                  "compilerOptions": { "strict": false },
                  "files": ["index.ts"]
                }
                """),
            ("index.ts", source));
        Assert.False(explicitTrueWithStrictFalse.Options.EffectiveStrict);
        Assert.True(explicitTrueWithStrictFalse.Options.NoImplicitThis);
        Assert.True(explicitTrueWithStrictFalse.Options.EffectiveNoImplicitThis);
        Assert.Equal([2683], explicitTrueWithStrictFalse.Diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());

        var multilayer = LoadAndCompile(
            ("base.json", """
                {
                  "compilerOptions": {
                    "strict": false,
                    "noEmit": true,
                    "skipDefaultLibCheck": true
                  }
                }
                """),
            ("middle.json", """
                {
                  "extends": "./base.json",
                  "compilerOptions": { "noImplicitThis": true }
                }
                """),
            ("tsconfig.json", """
                {
                  "extends": "./middle.json",
                  "compilerOptions": { "strict": true },
                  "files": ["index.ts"]
                }
                """),
            ("index.ts", source));
        Assert.True(multilayer.Options.EffectiveStrict);
        Assert.True(multilayer.Options.NoImplicitThis);
        Assert.True(multilayer.Options.EffectiveNoImplicitThis);
        Assert.Equal([2683], multilayer.Diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());

        var leafFalse = LoadAndCompile(
            ("base.json", """
                {
                  "compilerOptions": {
                    "strict": false,
                    "noEmit": true,
                    "skipDefaultLibCheck": true
                  }
                }
                """),
            ("middle.json", """
                {
                  "extends": "./base.json",
                  "compilerOptions": { "noImplicitThis": true }
                }
                """),
            ("tsconfig.json", """
                {
                  "extends": "./middle.json",
                  "compilerOptions": { "noImplicitThis": false },
                  "files": ["index.ts"]
                }
                """),
            ("index.ts", source));
        Assert.False(leafFalse.Options.EffectiveNoImplicitThis);
        Assert.Empty(leafFalse.Diagnostics);
    }

    [Fact]
    public void CheckerGatesImplicitThisDiagnosticsOnlyOnNoImplicitThis()
    {
        const string plainFunction = "function f() {\n  return this.x;\n}\n";
        Assert.Equal(
            [(2, 10, 2683)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(plainFunction, strict: true)));
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(plainFunction, strict: true, noImplicitThis: false));
        Assert.Equal(
            [(2, 10, 2683)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(plainFunction, strict: false, noImplicitThis: true)));
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(plainFunction, strict: false, noImplicitThis: false));

        const string topLevelArrow = "const f = () => this;\n";
        Assert.Equal(
            [(1, 17, 7041)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(topLevelArrow, strict: true)));
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(topLevelArrow, strict: true, noImplicitThis: false));
        Assert.Equal(
            [(1, 17, 7041)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(topLevelArrow, strict: false, noImplicitThis: true)));
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(topLevelArrow, strict: false, noImplicitThis: false));
    }

    [Fact]
    public void ExplicitThisParametersOverrideNoImplicitThisDiagnostics()
    {
        Assert.Empty(TestCompiler.CompileDiagnostics(
            "function f(this: { x: number }) { return this.x; }",
            strict: false,
            noImplicitThis: true));
        var missing = Assert.Single(TestCompiler.CompileDiagnostics(
            "function f(this: { x: number }) { return this.missing; }",
            strict: false,
            noImplicitThis: true));
        Assert.Equal(2339, missing.Code);

        Assert.Empty(TestCompiler.CompileDiagnostics(
            "const o = { m(this: { x: number }) { return this.x; } };",
            strict: true,
            noImplicitThis: false));
        Assert.Empty(TestCompiler.CompileDiagnostics(
            "const o = { m(this) { return this; } };",
            strict: true,
            noImplicitThis: true));
        var contextualImplicitAny = Assert.Single(TestCompiler.CompileDiagnostics(
            "const o = { m(this) { return this; } };",
            strict: true,
            noImplicitThis: false));
        Assert.Equal(7006, contextualImplicitAny.Code);

        var bareImplicitAny = Assert.Single(TestCompiler.CompileDiagnostics(
            "function f(this) { return this; }",
            strict: true,
            noImplicitThis: true));
        Assert.Equal(7006, bareImplicitAny.Code);
    }

    [Fact]
    public void ObjectLiteralReceiversAndNestedFunctionsFollowNoImplicitThis()
    {
        const string objectMethod = """
            const o = {
              value: 1 + 1,
              m() {
                this.value = "" + "";
              },
            };
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(objectMethod, strict: false));
        Assert.Equal(
            [(4, 5, 2322)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(objectMethod, strict: false, noImplicitThis: true)));
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(objectMethod, strict: true, noImplicitThis: false));
        Assert.Equal(
            [(4, 5, 2322)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(objectMethod, strict: true)));

        const string nestedArrow = """
            const o = {
              value: 1 + 1,
              m() {
                return () => {
                  this.value = "" + "";
                };
              },
            };
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(nestedArrow, strict: true, noImplicitThis: false));
        Assert.Equal(
            [(5, 7, 2322)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(nestedArrow, strict: false, noImplicitThis: true)));

        const string nestedFunction = """
            const o = {
              value: 1 + 1,
              m() {
                return function () {
                  this.value = "" + "";
                };
              },
            };
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(nestedFunction, strict: true, noImplicitThis: false));
        Assert.Equal(
            [(5, 7, 2683)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(nestedFunction, strict: false, noImplicitThis: true)));
        Assert.Equal(
            [(5, 7, 2683)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(nestedFunction, strict: true)));

        const string objectInsideClass = """
            class C {
              f = {
                value: 1 + 1,
                m() {
                  this.value = "" + "";
                },
              };
            }
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(objectInsideClass, strict: true, noImplicitThis: false));
        Assert.Equal(
            [(5, 7, 2322)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(objectInsideClass, strict: false, noImplicitThis: true)));

        const string thisTypeContext = """
            interface State { value: number; }
            const o: { m(): void } & ThisType<State> = {
              m() {
                this.value = "" + "";
              },
            };
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(thisTypeContext, strict: true, noImplicitThis: false));
        Assert.Equal(
            [(4, 5, 2322)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(thisTypeContext, strict: true)));
    }

    [Fact]
    public void JavaScriptKeepsInJsReceiverWhileNoImplicitThisStillGatesTs2683()
    {
        var receiver = LoadAndCompile(
            ("tsconfig.json", """
                {
                  "compilerOptions": {
                    "target": "es2022",
                    "allowJs": true,
                    "checkJs": true,
                    "noEmit": true,
                    "skipDefaultLibCheck": true,
                    "strict": true,
                    "noImplicitThis": false
                  },
                  "files": ["index.js"]
                }
                """),
            ("index.js", """
                const o = {
                  value: 1 + 1,
                  m() {
                    this.value = "" + "";
                  },
                };
                """));
        Assert.Equal([2322], receiver.Diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());

        var plainOff = LoadAndCompile(
            ("tsconfig.json", """
                {
                  "compilerOptions": {
                    "allowJs": true,
                    "checkJs": true,
                    "noEmit": true,
                    "skipDefaultLibCheck": true,
                    "strict": true,
                    "noImplicitThis": false
                  },
                  "files": ["index.js"]
                }
                """),
            ("index.js", "function f() {\n  return this.x;\n}\n"));
        Assert.Empty(plainOff.Diagnostics);

        var plainOn = LoadAndCompile(
            ("tsconfig.json", """
                {
                  "compilerOptions": {
                    "allowJs": true,
                    "checkJs": true,
                    "noEmit": true,
                    "skipDefaultLibCheck": true,
                    "strict": false,
                    "noImplicitThis": true
                  },
                  "files": ["index.js"]
                }
                """),
            ("index.js", "function f() {\n  return this.x;\n}\n"));
        Assert.Equal([2683], plainOn.Diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
    }

    [Fact]
    public async Task SnapshotIdentityCloneAndAnalysisTrackNoImplicitThis()
    {
        using var project = new TemporaryProject();
        project.Write("index.ts", "function f() {\n  return this.x;\n}\n");
        const string configFalse = """
            {
              "compilerOptions": {
                "strict": true,
                "noImplicitThis": false,
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": ["index.ts"]
            }
            """;
        const string configTrue = """
            {
              "compilerOptions": {
                "strict": true,
                "noImplicitThis": true,
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": ["index.ts"]
            }
            """;
        project.Write("tsconfig.json", configFalse);

        using var falseSnapshot = ProjectSnapshot.Create(project.ConfigPath);
        Assert.False(falseSnapshot.Project.Options.NoImplicitThis);
        Assert.False(falseSnapshot.Project.Options.EffectiveNoImplicitThis);
        Assert.Empty(falseSnapshot.CompileSnapshot(emit: false).Diagnostics);
        using var falseAnalysis = await ProjectAnalysis.CreateAsync(falseSnapshot);
        Assert.Empty(falseAnalysis.Diagnostics);

        var falseConfig = falseSnapshot.Observation.Config;
        Assert.Equal("false", falseConfig.Options.Single(static option => option.Name == "NoImplicitThis").Value);
        Assert.Equal("false", falseConfig.Options.Single(static option => option.Name == "EffectiveNoImplicitThis").Value);

        var overlay = FileOverlay.Create(project.Root).WithFile("tsconfig.json", configTrue);
        using var trueSnapshot = falseSnapshot.Update(overlay);
        Assert.True(trueSnapshot.Project.Options.NoImplicitThis);
        Assert.True(trueSnapshot.Project.Options.EffectiveNoImplicitThis);
        Assert.Contains(trueSnapshot.CompileSnapshot(emit: false).Diagnostics, static diagnostic => diagnostic.Code == 2683);
        using var trueAnalysis = await ProjectAnalysis.CreateAsync(trueSnapshot);
        Assert.Contains(trueAnalysis.Diagnostics, static diagnostic => diagnostic.Code == 2683);

        var diff = trueSnapshot.ComputeDiff(falseSnapshot);
        Assert.True(diff.RequiresFullRebuild);
        Assert.True(diff.HasReason(SnapshotDiffReasonKind.ConfigChanged));
        Assert.NotEqual(falseConfig.OptionsFingerprint, trueSnapshot.Observation.Config.OptionsFingerprint);
        Assert.Contains(diff.ConfigChanges, static change => change.Field == "options.NoImplicitThis");
        Assert.Contains(diff.ConfigChanges, static change => change.Field == "options.EffectiveNoImplicitThis");
    }

    [Fact]
    public void PublicCompilerProjectOptionsUseNoImplicitThis()
    {
        using var project = new TemporaryProject();
        const string source = "function f() {\n  return this.x;\n}\n";
        project.Write("index.ts", source);
        var sourcePath = project.PathOf("index.ts");
        var options = new CompilerOptions
        {
            Target = "es2022",
            Strict = true,
            NoImplicitThis = false,
            NoEmit = true,
            SkipDefaultLibCheck = true,
        };
        var compilerProject = new CompilerProject
        {
            ConfigPath = string.Empty,
            Directory = project.Root,
            Options = options,
            SourceFiles = [sourcePath],
        };

        Assert.Empty(Compiler.CompileProject(compilerProject, emit: false).Diagnostics);
        options.NoImplicitThis = true;
        Assert.Equal(
            [2683],
            Compiler.CompileProject(compilerProject, emit: false).Diagnostics.Select(static diagnostic => diagnostic.Code).ToArray());
    }

    [Fact]
    public void FunctionTypePropertyContextualThisSurvivesNoImplicitThisDisabled()
    {
        const string propertyReceiver = """
            interface I { m: (this: I) => void; }
            const i: I = {
              m() {
                this.missing;
              },
            };
            """;
        foreach (var (strict, noImplicitThis) in new[]
                 {
                     (false, false),
                     (false, true),
                     (true, false),
                     (true, true),
                 })
        {
            var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
                propertyReceiver,
                strict: strict,
                noImplicitThis: noImplicitThis);
            Assert.Equal([(4, 10, 2339)], Positions(diagnostics));
            Assert.Contains("type 'I'", diagnostics[0].Message, StringComparison.Ordinal);
        }

        const string callableProperty = """
            interface Callable { (this: I): void; }
            interface I { m: Callable; }
            const i: I = {
              m() {
                this.missing;
              },
            };
            """;
        var callable = TestCompiler.CompileDiagnosticsWithPositions(
            callableProperty,
            strict: true,
            noImplicitThis: false);
        Assert.Equal([(5, 10, 2339)], Positions(callable));
        Assert.Contains("type 'I'", callable[0].Message, StringComparison.Ordinal);

        const string genericProperty = """
            interface I<T> { m: (this: I<T>) => void; }
            const i: I<string> = {
              m() {
                this.missing;
              },
            };
            """;
        var generic = TestCompiler.CompileDiagnosticsWithPositions(
            genericProperty,
            strict: true,
            noImplicitThis: false);
        Assert.Equal([(4, 10, 2339)], Positions(generic));
        Assert.Contains("type 'I<string>'", generic[0].Message, StringComparison.Ordinal);

        const string genericContextualMethod = """
            interface I { m: <T>(this: { value: T }) => void; }
            const i: I = {
              m() {
                this.missing;
              },
            };
            """;
        var genericMethod = TestCompiler.CompileDiagnosticsWithPositions(
            genericContextualMethod,
            strict: true,
            noImplicitThis: false);
        Assert.Equal([(4, 10, 2339)], Positions(genericMethod));
        Assert.Contains("type '{ value: T; }'", genericMethod[0].Message, StringComparison.Ordinal);

        const string implicitReceiverGate = """
            interface I { value: number; m: () => void; }
            const i: I = {
              value: 1,
              m() {
                this.missing;
              },
            };
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            implicitReceiverGate,
            strict: true,
            noImplicitThis: false));
        Assert.Equal(
            [(5, 10, 2339)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(
                implicitReceiverGate,
                strict: true,
                noImplicitThis: true)));
    }

    [Fact]
    public void ContextualSignatureThisWinsAndNestedFunctionsKeepTheirOwnThis()
    {
        const string propertyReceiver = """
            interface I { m: (this: { x: number }) => void; }
            const i: I = {
              m() {
                this.x = "";
                this.missing;
              },
            };
            """;
        const string methodReceiver = """
            interface I { m(this: { x: number }): void; }
            const i: I = {
              m() {
                this.x = "";
                this.missing;
              },
            };
            """;
        foreach (var source in new[] { propertyReceiver, methodReceiver })
        {
            var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
                source,
                strict: true,
                noImplicitThis: false);
            Assert.Equal([(4, 5, 2322), (5, 10, 2339)], Positions(diagnostics));
            Assert.Contains("type '{ x: number; }'", diagnostics[1].Message, StringComparison.Ordinal);
        }

        const string overloadedProperty = """
            interface I {
              m: ((this: { a: number }) => void) & ((this: { b: string }) => void);
            }
            const i: I = {
              m() {
                this.missing;
              },
            };
            """;
        var overloaded = TestCompiler.CompileDiagnosticsWithPositions(
            overloadedProperty,
            strict: true,
            noImplicitThis: false);
        Assert.Equal([(6, 10, 2339)], Positions(overloaded));
        Assert.Contains("type '{ a: number; } | { b: string; }'", overloaded[0].Message, StringComparison.Ordinal);

        const string nested = """
            interface I { m: (this: I) => void; }
            const i: I = {
              m() {
                this.missing;
                return () => this.alsoMissing;
                function nested() {
                  return this.hidden;
                }
              },
            };
            """;
        var nestedOff = TestCompiler.CompileDiagnosticsWithPositions(
            nested,
            strict: true,
            noImplicitThis: false);
        Assert.Equal([(4, 10, 2339), (5, 23, 2339)], Positions(nestedOff));
        var nestedOn = TestCompiler.CompileDiagnosticsWithPositions(
            nested,
            strict: true,
            noImplicitThis: true);
        Assert.Equal([(4, 10, 2339), (5, 23, 2339), (7, 14, 2683)], Positions(nestedOn));
    }

    [Fact]
    public void ContextualAccessorTargetsUseOnlyTheGoImplicitThisGate()
    {
        const string propertyTarget = """
            export {};
            interface AccessorFunctionProbe { m: (this: { x: number }) => any; }
            const accessorFunctionProbe: AccessorFunctionProbe = {
              get m() {
                this.missing;
                return null;
              },
            };
            """;
        var propertyAccessor = TestCompiler.CompileDiagnosticsWithPositions(
            propertyTarget,
            strict: true,
            noImplicitThis: false);
        Assert.Equal([(4, 7, 2322)], Positions(propertyAccessor));

        var strictPropertyAccessor = TestCompiler.CompileDiagnosticsWithPositions(
            propertyTarget,
            strict: true);
        Assert.Equal([(4, 7, 2322), (5, 10, 2339)], Positions(strictPropertyAccessor));
        Assert.Contains("type 'AccessorFunctionProbe'", strictPropertyAccessor[1].Message, StringComparison.Ordinal);

        const string methodTarget = """
            export {};
            interface AccessorMethodProbe { m(this: { x: number }): any; }
            const accessorMethodProbe: AccessorMethodProbe = {
              get m() {
                this.missing;
                return null;
              },
            };
            """;
        var methodAccessor = TestCompiler.CompileDiagnosticsWithPositions(
            methodTarget,
            strict: true,
            noImplicitThis: false);
        Assert.Equal([(4, 7, 2322)], Positions(methodAccessor));

        var strictMethodAccessor = TestCompiler.CompileDiagnosticsWithPositions(
            methodTarget,
            strict: true);
        Assert.Equal([(4, 7, 2322), (5, 10, 2339)], Positions(strictMethodAccessor));
        Assert.Contains("type 'AccessorMethodProbe'", strictMethodAccessor[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RecursiveAliasInExplicitThisSignaturesUsesDeferredMemberBoundary()
    {
        const string functionType = """
            export {};
            type RecursiveReceiverFunctionProbe =
              (this: { [K in keyof RecursiveReceiverFunctionProbe]: number }) => void;
            declare const recursiveReceiverFunctionProbe: RecursiveReceiverFunctionProbe;
            void recursiveReceiverFunctionProbe;
            """;
        Assert.Empty(TestCompiler.CompileDiagnostics(functionType, strict: true));

        const string methodSignature = """
            export {};
            type RecursiveReceiverMethodProbe = {
              m(this: { [K in keyof RecursiveReceiverMethodProbe]: number }): void;
            };
            declare const recursiveReceiverMethodProbe: RecursiveReceiverMethodProbe;
            void recursiveReceiverMethodProbe;
            """;
        Assert.Empty(TestCompiler.CompileDiagnostics(methodSignature, strict: true));

        const string callSignature = """
            export {};
            type RecursiveReceiverCallProbe = {
              (this: { [K in keyof RecursiveReceiverCallProbe]: number }): void;
            };
            declare const recursiveReceiverCallProbe: RecursiveReceiverCallProbe;
            void recursiveReceiverCallProbe;
            """;
        Assert.Empty(TestCompiler.CompileDiagnostics(callSignature, strict: true));

        const string directMappedCycle = """
            export {};
            type DirectMappedCycleProbe = {
              [K in keyof DirectMappedCycleProbe]: number;
            };
            declare const directMappedCycleProbe: DirectMappedCycleProbe;
            void directMappedCycleProbe;
            """;
        var negative = TestCompiler.CompileDiagnostics(directMappedCycle, strict: true);
        Assert.Equal([2456, 2313], negative.Select(static diagnostic => diagnostic.Code).ToArray());
        Assert.Contains("DirectMappedCycleProbe", negative[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FunctionExpressionPropertiesUseContextualReceiverBeforeImplicitThisGate()
    {
        const string contextualFunctionExpression = """
            export {};
            interface FunctionExpressionReceiverProbe { m: (this: { p: number }) => void; }
            const functionExpressionReceiverProbe: FunctionExpressionReceiverProbe = {
              m: function () {
                this.missing;
              },
            };
            """;
        foreach (var noImplicitThis in new bool?[] { false, true })
        {
            var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
                contextualFunctionExpression,
                strict: true,
                noImplicitThis: noImplicitThis);
            Assert.Equal([(5, 10, 2339)], Positions(diagnostics));
            Assert.Contains("type '{ p: number; }'", diagnostics[0].Message, StringComparison.Ordinal);
        }

        const string nestedFunctionExpression = """
            export {};
            interface FunctionExpressionNestedProbe { m: (this: { p: number }) => void; }
            const functionExpressionNestedProbe: FunctionExpressionNestedProbe = {
              m() {
                return function () {
                  this.missing;
                };
              },
            };
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            nestedFunctionExpression,
            strict: true,
            noImplicitThis: false));
        Assert.Equal(
            [(6, 7, 2683)],
            Positions(TestCompiler.CompileDiagnosticsWithPositions(
                nestedFunctionExpression,
                strict: true,
                noImplicitThis: true)));
    }

    [Fact]
    public void PolymorphicContextualThisBindsAcrossMethodsFunctionsGenericsAndCallSignatures()
    {
        const string methodSource = """
            export {};
            interface PolyMethodReceiver {
              x: number;
              m(this: this): void;
            }
            const polyMethodReceiver: PolyMethodReceiver = {
              x: 1,
              m() {
                this.missing;
              },
            };
            """;
        foreach (var noImplicitThis in new bool?[] { false, true })
        {
            var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
                methodSource,
                strict: true,
                noImplicitThis: noImplicitThis);
            Assert.Equal([(9, 10, 2339)], Positions(diagnostics));
            Assert.Contains("type 'PolyMethodReceiver'", diagnostics[0].Message, StringComparison.Ordinal);
        }

        const string functionPropertySource = """
            export {};
            interface PolyFunctionPropertyReceiver {
              m: (this: this) => void;
            }
            const polyFunctionPropertyReceiver: PolyFunctionPropertyReceiver = {
              m: function () {
                this.missing;
              },
            };
            """;
        foreach (var noImplicitThis in new bool?[] { false, true })
        {
            var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
                functionPropertySource,
                strict: true,
                noImplicitThis: noImplicitThis);
            Assert.Equal([(7, 10, 2339)], Positions(diagnostics));
            Assert.Contains("type 'PolyFunctionPropertyReceiver'", diagnostics[0].Message, StringComparison.Ordinal);
        }

        const string callableSource = """
            export {};
            interface PolyCallSignatureReceiver {
              (this: this): void;
            }
            const polyCallSignatureReceiver: PolyCallSignatureReceiver = function () {
              this.missing;
            };
            """;
        var callable = TestCompiler.CompileDiagnosticsWithPositions(callableSource, strict: true);
        Assert.Equal([(6, 8, 2339)], Positions(callable));
        Assert.Contains("type 'PolyCallSignatureReceiver'", callable[0].Message, StringComparison.Ordinal);

        const string genericSource = """
            export {};
            interface GenericPolyReceiver<T> {
              x: T;
              m(this: this): void;
            }
            const genericPolyReceiver: GenericPolyReceiver<number> = {
              x: 1,
              m() {
                this.missing;
              },
            };
            """;
        var generic = TestCompiler.CompileDiagnosticsWithPositions(genericSource, strict: true);
        Assert.Equal([(9, 10, 2339)], Positions(generic));
        Assert.Contains("type 'GenericPolyReceiver<number>'", generic[0].Message, StringComparison.Ordinal);

        const string inheritedSource = """
            export {};
            interface GenericPolyBase<T> {
              x: T;
              m(this: this): void;
            }
            interface GenericPolyDerived extends GenericPolyBase<number> {}
            const genericPolyDerived: GenericPolyDerived = {
              x: 1,
              m() {
                this.missing;
              },
            };
            """;
        var inherited = TestCompiler.CompileDiagnosticsWithPositions(inheritedSource, strict: true);
        Assert.Equal([(10, 10, 2339)], Positions(inherited));
        Assert.Contains("type 'GenericPolyDerived'", inherited[0].Message, StringComparison.Ordinal);

        const string recursiveSource = """
            export {};
            interface RecursivePolyReceiver<T> {
              x: T;
              next: RecursivePolyReceiver<T>;
              m(this: this): void;
            }
            const recursivePolyReceiver: RecursivePolyReceiver<number> = {
              x: 1,
              next: null as unknown as RecursivePolyReceiver<number>,
              m() {
                this.missing;
              },
            };
            """;
        var recursive = TestCompiler.CompileDiagnosticsWithPositions(recursiveSource, strict: true);
        Assert.Equal([(11, 10, 2339)], Positions(recursive));
        Assert.Contains("type 'RecursivePolyReceiver<number>'", recursive[0].Message, StringComparison.Ordinal);

        const string nestedGenericSource = """
            export {};
            interface GenericNestedReceiver<T> {
              m(this: { nest: { value: T } }): void;
            }
            const genericNestedReceiver: GenericNestedReceiver<number> = {
              m() {
                this.nest.missing;
              },
            };
            """;
        var nestedGeneric = TestCompiler.CompileDiagnosticsWithPositions(nestedGenericSource, strict: true);
        Assert.Equal([(7, 15, 2339)], Positions(nestedGeneric));
        Assert.Contains("type '{ value: number; }'", nestedGeneric[0].Message, StringComparison.Ordinal);

        const string genericCallbacksSource = """
            export {};
            interface GenericPolymorphicCallbacks<T> {
              cb: (this: this, value: T) => void;
            }
            declare function usePolymorphicCallbacks<T>(callbacks: GenericPolymorphicCallbacks<T>, value: T): void;
            usePolymorphicCallbacks({
              cb: function (value) {
                void value;
                this.missing;
              },
            }, 1);
            """;
        var genericCallbacks = TestCompiler.CompileDiagnosticsWithPositions(genericCallbacksSource, strict: true);
        Assert.Equal([(9, 10, 2339)], Positions(genericCallbacks));
        Assert.Contains("type 'GenericPolymorphicCallbacks<number>'", genericCallbacks[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GenericFunctionDeclarationsUseContainingObjectReceiverInsteadOfContextualSignatureThis()
    {
        const string ownedSource = """
            export {};
            interface GenericOwnedReceiver {
              shared: number;
              m<T>(this: { value: T }): void;
              n: <U>(this: { other: U }) => void;
            }
            const genericOwnedReceiver: GenericOwnedReceiver = {
              shared: 1,
              m<T>() {
                this.shared;
                this.missing;
              },
              n: function <U>() {
                this.shared;
                this.missing;
              },
            };
            """;
        var strictOwned = TestCompiler.CompileDiagnosticsWithPositions(ownedSource, strict: true);
        Assert.Equal([(11, 10, 2339), (15, 10, 2339)], Positions(strictOwned));
        Assert.All(strictOwned, static diagnostic =>
            Assert.Contains("type 'GenericOwnedReceiver'", diagnostic.Message, StringComparison.Ordinal));
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            ownedSource,
            strict: true,
            noImplicitThis: false));

        const string arrowSource = """
            export {};
            interface GenericArrowOwnedReceiver {
              shared: number;
              m: <T>(this: { value: T }) => void;
            }
            const genericArrowOwnedReceiver: GenericArrowOwnedReceiver = {
              shared: 1,
              m: function <T>() {
                const capture = () => {
                  const shared: number = this.shared;
                  this.missing;
                };
                void capture;
              },
            };
            """;
        var strictArrow = TestCompiler.CompileDiagnosticsWithPositions(arrowSource, strict: true);
        Assert.Equal([(11, 12, 2339)], Positions(strictArrow));
        Assert.Contains("type 'GenericArrowOwnedReceiver'", strictArrow[0].Message, StringComparison.Ordinal);
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            arrowSource,
            strict: true,
            noImplicitThis: false));

        const string uncontextualizedSource = """
            export {};
            const uncontextualizedGeneric = {
              x: 1,
              m: function <T>() {
                const x: number = this.x;
                void x;
                this.missing;
              },
            };
            void uncontextualizedGeneric;
            """;
        var uncontextualized = TestCompiler.CompileDiagnosticsWithPositions(
            uncontextualizedSource,
            strict: true);
        Assert.Equal([(7, 10, 2339)], Positions(uncontextualized));
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            uncontextualizedSource,
            strict: true,
            noImplicitThis: false));
    }

    [Fact]
    public void GenericCallbackPropagationPreservesExplicitReceiverAndInfersFromLeadingThis()
    {
        const string returnContextSource = """
            export {};
            declare function runGenericReturn<T>(callback: (this: { p: number }) => T): void;
            runGenericReturn(function () {
              this.missing;
              return 1;
            });
            """;
        foreach (var noImplicitThis in new bool?[] { false, true })
        {
            var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
                returnContextSource,
                strict: true,
                noImplicitThis: noImplicitThis);
            Assert.Equal([(4, 8, 2339)], Positions(diagnostics));
            Assert.Contains("type '{ p: number; }'", diagnostics[0].Message, StringComparison.Ordinal);
        }

        const string parameterContextSource = """
            export {};
            declare function runGenericParameter<T>(callback: (this: { p: number }, value: T) => void): void;
            runGenericParameter(function (value) {
              void value;
              this.missing;
            });
            """;
        var parameterContext = TestCompiler.CompileDiagnosticsWithPositions(parameterContextSource, strict: true);
        Assert.Equal([(5, 8, 2339)], Positions(parameterContext));
        Assert.Contains("type '{ p: number; }'", parameterContext[0].Message, StringComparison.Ordinal);

        const string inferredSource = """
            export {};
            declare function receiverOf<T>(callback: (this: T) => void): T;
            declare const concreteCallback: (this: { p: number }) => void;
            const receiverResult = receiverOf(concreteCallback);
            receiverResult.missing;
            """;
        var inferred = TestCompiler.CompileDiagnosticsWithPositions(inferredSource, strict: true);
        Assert.Equal([(5, 16, 2339)], Positions(inferred));
        Assert.Contains("type '{ p: number; }'", inferred[0].Message, StringComparison.Ordinal);

        const string overloadedSource = """
            export {};
            interface OverloadedContextCallee {
              <T>(callback: (this: { p: T }) => void, value: T): void;
              (callback: (this: { p: number }) => void, value: number): void;
            }
            declare const overloadedContextCallee: OverloadedContextCallee;
            overloadedContextCallee(function () {
              const n: number = this.p;
              void n;
              this.missing;
            }, 1);
            """;
        var overloaded = TestCompiler.CompileDiagnosticsWithPositions(overloadedSource, strict: true);
        Assert.Equal([(10, 8, 2339)], Positions(overloaded));
        Assert.Contains("type '{ p: number; }'", overloaded[0].Message, StringComparison.Ordinal);

        const string unresolvedSource = """
            export {};
            declare function withUnresolvedReceiver<T>(callback: (this: T, value: number) => void): void;
            withUnresolvedReceiver(function (value) {
              void value;
              this.missing;
            });
            """;
        var unresolved = TestCompiler.CompileDiagnosticsWithPositions(unresolvedSource, strict: true);
        Assert.Equal([(5, 3, 2571)], Positions(unresolved));
        Assert.Contains("unknown", unresolved[0].Message, StringComparison.OrdinalIgnoreCase);

        const string nestedUnresolvedSource = """
            export {};
            declare function withNestedUnresolvedReceiver<T>(callback: (this: { p: T }, value: number) => void): void;
            withNestedUnresolvedReceiver(function (value) {
              void value;
              this.p.missing;
            });
            """;
        var nestedUnresolved = TestCompiler.CompileDiagnosticsWithPositions(nestedUnresolvedSource, strict: true);
        Assert.Equal([(5, 3, 2571)], Positions(nestedUnresolved));
        Assert.Contains("unknown", nestedUnresolved[0].Message, StringComparison.OrdinalIgnoreCase);

        const string conditionalInferSource = """
            export {};
            type ThisOf<F> = F extends (this: infer R) => void ? R : never;
            type ExtractedThis = ThisOf<(this: { p: number }) => void>;
            declare const extractedThis: ExtractedThis;
            extractedThis.missing;
            """;
        var conditionalInfer = TestCompiler.CompileDiagnosticsWithPositions(
            conditionalInferSource,
            strict: true);
        Assert.Equal([(5, 15, 2339)], Positions(conditionalInfer));
        Assert.DoesNotContain("unknown", conditionalInfer[0].Message, StringComparison.OrdinalIgnoreCase);

        const string thisParameterTypeSource = """
            export {};
            declare const thisParameterSource: (this: { p: number }) => void;
            const extractedThisParameter = null as unknown as ThisParameterType<typeof thisParameterSource>;
            extractedThisParameter.missing;
            """;
        var thisParameterType = TestCompiler.CompileDiagnosticsWithPositions(
            thisParameterTypeSource,
            strict: true);
        Assert.Equal([(4, 24, 2339)], Positions(thisParameterType));
        Assert.Contains("type '{ p: number; }'", thisParameterType[0].Message, StringComparison.Ordinal);

        const string callableInferenceSource = """
            export {};
            interface CallableWithThisReceiver {
              (this: { p: number }): void;
            }
            declare const callableWithThisReceiver: CallableWithThisReceiver;
            declare function receiverOfCallable<T>(callback: (this: T) => void): T;
            const extractedCallableReceiver = receiverOfCallable(callableWithThisReceiver);
            extractedCallableReceiver.missing;
            """;
        var callableInference = TestCompiler.CompileDiagnosticsWithPositions(
            callableInferenceSource,
            strict: true);
        Assert.Equal([(8, 27, 2339)], Positions(callableInference));
        Assert.Contains("type '{ p: number; }'", callableInference[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void JsxCallablePropertiesBindPolymorphicThisToTheirOwner()
    {
        const string jsxConfig = """
            {
              "compilerOptions": {
                "strict": true,
                "jsx": "preserve",
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": ["index.tsx"]
            }
            """;

        const string componentSource = """
            interface JsxComponentPolyBase {}
            declare namespace JSX {
              interface Element extends JsxComponentPolyBase {}
            }
            interface PolyJsxProps {
              onClick: (this: this) => void;
            }
            declare function PolyJsxComponent(props: PolyJsxProps): JSX.Element;
            const polyJsxElement = <PolyJsxComponent onClick={function () {
              this.missing;
            }} />;
            void polyJsxElement;
            """;
        var component = CompileProjectWithConfig(jsxConfig, ("index.tsx", componentSource));
        Assert.Equal([(10, 8, 2339)], Positions(component));
        Assert.Contains("type 'PolyJsxProps'", component[0].Message, StringComparison.Ordinal);

        const string genericSource = """
            interface JsxGenericPolyBase {}
            declare namespace JSX {
              interface Element extends JsxGenericPolyBase {}
            }
            interface GenericPolyJsxProps<T> {
              onClick: (this: this, value: T) => void;
            }
            declare function GenericPolyJsxComponent<T>(props: GenericPolyJsxProps<T>): JSX.Element;
            const genericPolyJsxElement = <GenericPolyJsxComponent<number> onClick={function (value) {
              void value;
              this.missing;
            }} />;
            void genericPolyJsxElement;
            """;
        var generic = CompileProjectWithConfig(jsxConfig, ("index.tsx", genericSource));
        Assert.Equal([(11, 8, 2339)], Positions(generic));
        Assert.Contains("type 'GenericPolyJsxProps<number>'", generic[0].Message, StringComparison.Ordinal);

        const string intrinsicSource = """
            interface JsxIntrinsicPolyBase {}
            interface IntrinsicPolyProps {
              onClick: (this: this) => void;
            }
            declare namespace JSX {
              interface Element extends JsxIntrinsicPolyBase {}
              interface IntrinsicElements {
                polyButton: IntrinsicPolyProps;
              }
            }
            const intrinsicPolyElement = <polyButton onClick={function () {
              this.missing;
            }} />;
            void intrinsicPolyElement;
            """;
        var intrinsic = CompileProjectWithConfig(jsxConfig, ("index.tsx", intrinsicSource));
        Assert.Equal([(12, 8, 2339)], Positions(intrinsic));
        Assert.Contains("type 'IntrinsicPolyProps'", intrinsic[0].Message, StringComparison.Ordinal);

        const string namedOwnerSource = """
            interface JsxCallableOwnerBase {}
            declare namespace JSX {
              interface Element extends JsxCallableOwnerBase {}
            }
            interface JsxCallablePropertyTarget {
              callOnly: number;
              (this: this): void;
            }
            interface JsxCallableOwnerProps {
              own: number;
              onClick: JsxCallablePropertyTarget;
            }
            declare function JsxCallableOwnerComponent(props: JsxCallableOwnerProps): JSX.Element;
            const jsxCallableOwnerElement = <JsxCallableOwnerComponent onClick={function () {
              this.callOnly;
              this.own;
              this.missing;
            }} />;
            void jsxCallableOwnerElement;
            """;
        var namedOwner = CompileProjectWithConfig(jsxConfig, ("index.tsx", namedOwnerSource));
        Assert.Equal([(14, 60, 2741), (16, 8, 2339), (17, 8, 2339)], Positions(namedOwner));
        Assert.All(namedOwner.Skip(1), static diagnostic =>
            Assert.Contains("type 'JsxCallablePropertyTarget'", diagnostic.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void CrossModulePolymorphicReceiversRemainDistinctAndIllegalThisAliasStillReports()
    {
        const string crossModuleConfig = """
            {
              "compilerOptions": {
                "strict": true,
                "module": "esnext",
                "moduleResolution": "bundler",
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": ["left.ts", "right.ts", "index.ts"]
            }
            """;
        const string left = """
            export interface SameReceiver {
              a: number;
            }
            """;
        const string right = """
            export interface SameReceiver {
              b: number;
            }
            """;
        const string index = """
            import type { SameReceiver as LeftSameReceiver } from "./left";
            import type { SameReceiver as RightSameReceiver } from "./right";
            type LeftCallable = (this: LeftSameReceiver) => void;
            type RightCallable = (this: RightSameReceiver) => void;
            type CombinedCallable = LeftCallable & RightCallable;
            declare function acceptCombinedCallable(callback: CombinedCallable): void;
            acceptCombinedCallable(function () {
              this.a;
              this.b;
              this.missing;
            });
            """;
        var crossModule = CompileProjectWithConfig(
            crossModuleConfig,
            ("left.ts", left),
            ("right.ts", right),
            ("index.ts", index));
        Assert.Equal([(8, 8, 2339), (9, 8, 2339), (10, 8, 2339)], Positions(crossModule));
        Assert.All(crossModule, static diagnostic =>
            Assert.Contains("SameReceiver | SameReceiver", diagnostic.Message, StringComparison.Ordinal));

        const string illegalAlias = """
            export {};
            type AliasWithPolymorphicThis = {
              m(this: this): void;
            };
            const aliasLiteral: AliasWithPolymorphicThis = {
              m() {
                this.missing;
              },
            };
            """;
        var alias = TestCompiler.CompileDiagnosticsWithPositions(illegalAlias, strict: true);
        Assert.Equal([(3, 11, 2526)], Positions(alias));
    }

    [Fact]
    public void DirectUnionIntersectionArrayTupleAndGenericThisPropertiesBindToReceiver()
    {
        const string source = """
            interface Box<T> {
              value: T;
            }
            interface Holder {
              value: number;
              tag: number;
              self: this;
              maybe: this | null;
              combined: this & { tag: number };
              list: this[];
              matrix: this[][];
              pair: [this, this[]];
              box: Box<this>;
            }
            declare const holder: Holder;
            holder.self = holder;
            holder.maybe = holder;
            holder.maybe = null;
            holder.combined = holder;
            holder.list = [holder];
            holder.matrix = [[holder]];
            holder.pair = [holder, [holder]];
            holder.box = { value: holder };
            declare const wrong: { value: number; tag: number };
            holder.self = wrong;
            holder.list = [wrong];
            holder.box = { value: {} };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal([(25, 1, 2740), (26, 16, 2740), (27, 16, 2740)], Positions(diagnostics));
    }

    [Fact]
    public void IndexSignatureNumericIndexAndIndexedAccessThisTargetsBindToReceiver()
    {
        const string source = """
            interface IndexedSignature {
              value: number;
              [key: string]: this | number;
            }
            declare const indexed: IndexedSignature;
            indexed["dynamic"] = indexed;
            indexed["dynamic"] = 1;
            indexed["dynamic"] = { value: 1 };
            indexed["dynamic"] = "bad";

            interface NumericIndex {
              value: number;
              [index: number]: this | number;
            }
            declare const numeric: NumericIndex;
            numeric[0] = numeric;
            numeric[0] = "bad";

            interface IndexedAccessHolder {
              value: number;
              self: this;
              alias: this["self"];
            }
            declare const accessed: IndexedAccessHolder;
            accessed.alias = accessed;
            accessed.alias = { value: 1 };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal([(9, 1, 2322), (17, 1, 2322), (26, 1, 2739)], Positions(diagnostics));
    }

    [Fact]
    public void RecursivePolymorphicThisPropertiesStayFiniteAndBound()
    {
        const string source = """
            interface Box<T> {
              value: T;
            }
            interface RecursiveSelf {
              value: number;
              self: this;
              next: RecursiveSelf;
              children: this[];
              box: Box<this>;
            }
            declare const recursive: RecursiveSelf;
            recursive.self = recursive;
            recursive.next.self = recursive;
            recursive.next.children = [recursive];
            recursive.children = [recursive];
            recursive.box = { value: recursive };

            interface RecursiveGeneric<T> {
              value: T;
              self: this;
              next: RecursiveGeneric<T>;
              children: Array<this>;
              box: Box<this>;
            }
            declare const generic: RecursiveGeneric<number>;
            generic.self = generic;
            generic.next.self = generic;
            generic.next.children = [generic];
            generic.children = [generic];
            generic.box = { value: generic };
            generic.self = { value: 1 };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal([(31, 1, 2739)], Positions(diagnostics));
    }

    [Fact]
    public void MethodAndFunctionPropertyAssignmentsUseGoReceiverFallbackAndGate()
    {
        const string source = """
            interface Chain {
              value: number;
              next(): this;
              withThis: (this: this, value: number) => this;
            }
            declare let chain: Chain;
            chain.next = function () {
              this.value;
              this.missing;
              return this;
            };
            chain.withThis = function (value) {
              this.missing;
              return this;
            };
            chain["next"] = function () {
              this.value;
              this.missing;
              return this;
            };
            interface GenericChain {
              value: number;
              next(): this;
            }
            declare let genericChain: GenericChain;
            genericChain["next"] = function <T>() {
              this.value;
              this.missing;
              return this;
            };
            """;

        var strictDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [(9, 8, 2339), (13, 8, 2339), (18, 8, 2339), (28, 8, 2339)],
            Positions(strictDiagnostics));

        var noImplicitThisDisabled = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            noImplicitThis: false);
        Assert.Equal([(13, 8, 2339)], Positions(noImplicitThisDisabled));
    }

    [Fact]
    public void CallablePropertyThisStaysScopedToCallableOwnerInAssignmentsAndObjectMethods()
    {
        const string source = """
            interface CallableOwner {
              callOnly?: number;
              (this: this): this;
            }
            interface Outer {
              outerOnly: number;
              call: CallableOwner;
            }
            declare const outer: Outer;
            outer.call = function () {
              this.callOnly;
              this.outerOnly;
              this.missing;
              return this;
            };
            const literal: Outer = {
              outerOnly: 1,
              call() {
                this.callOnly;
                this.outerOnly;
                this.missing;
                return this;
              },
            };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [(12, 8, 2339), (13, 8, 2339), (20, 10, 2339), (21, 10, 2339)],
            Positions(diagnostics));
        Assert.All(diagnostics, static diagnostic =>
            Assert.Contains("type 'CallableOwner'", diagnostic.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void OverloadedAndIntersectionCallableAssignmentsCombineContextualThis()
    {
        const string overloadedCallableSource = """
            export {};
            interface OverloadedCallable {
              (this: { a: number }): void;
              (this: { b: string }): void;
            }
            interface Receiver {
              a: number;
              b: string;
              m: OverloadedCallable;
            }
            declare const receiver: Receiver;
            receiver.m = function () {
              this.a;
              this.b;
            };
            """;
        var overloaded = TestCompiler.CompileDiagnosticsWithPositions(
            overloadedCallableSource,
            strict: true);
        Assert.Equal([(13, 8, 2339), (14, 8, 2339)], Positions(overloaded));
        Assert.All(overloaded, static diagnostic =>
            Assert.Contains("type '{ a: number; } | { b: string; }'", diagnostic.Message, StringComparison.Ordinal));

        const string annotatedOverloadedSource = """
            export {};
            interface OverloadedCallable {
              (this: { a: number }, value: string): void;
              (this: { b: string }, value: number): void;
            }
            interface Receiver {
              a: number;
              b: string;
              m: OverloadedCallable;
            }
            declare const receiver: Receiver;
            receiver.m = function (value: string | number) {
              void value;
              this.a;
              this.b;
            };
            """;
        var annotatedOverloaded = TestCompiler.CompileDiagnosticsWithPositions(
            annotatedOverloadedSource,
            strict: true);
        Assert.Equal([(14, 8, 2339), (15, 8, 2339)], Positions(annotatedOverloaded));
        Assert.All(annotatedOverloaded, static diagnostic =>
            Assert.Contains("type '{ a: number; } | { b: string; }'", diagnostic.Message, StringComparison.Ordinal));

        const string intersectionSource = """
            export {};
            type CallableIntersection =
              & { (this: { a: number }): void }
              & { (this: { b: string }): void };
            interface Receiver {
              a: number;
              b: string;
              m: CallableIntersection;
            }
            declare const receiver: Receiver;
            receiver.m = function () {
              this.a;
              this.b;
            };
            """;
        var intersection = TestCompiler.CompileDiagnosticsWithPositions(
            intersectionSource,
            strict: true);
        Assert.Equal([(12, 8, 2339), (13, 8, 2339)], Positions(intersection));
        Assert.All(intersection, static diagnostic =>
            Assert.Contains("type '{ a: number; } | { b: string; }'", diagnostic.Message, StringComparison.Ordinal));

        const string intersectionWithPropertiesSource = """
            export {};
            type CallableIntersection =
              & { a: number; (this: { a: number }): void }
              & { b: string; (this: { b: string }): void };
            interface Receiver {
              a: number;
              b: string;
              m: CallableIntersection;
            }
            declare const receiver: Receiver;
            receiver.m = function () {
              this.a;
              this.b;
            };
            """;
        var intersectionWithProperties = TestCompiler.CompileDiagnosticsWithPositions(
            intersectionWithPropertiesSource,
            strict: true);
        Assert.Equal(
            [(11, 1, 2322), (12, 8, 2339), (13, 8, 2339)],
            Positions(intersectionWithProperties));
        Assert.All(
            intersectionWithProperties.Skip(1),
            static diagnostic => Assert.Contains(
                "type '{ a: number; } | { b: string; }'",
                diagnostic.Message,
                StringComparison.Ordinal));
    }

    [Fact]
    public void IntersectionCallableOwnersAndNamedObjectBoundariesKeepGoReceivers()
    {
        const string namedBoundarySource = """
            export {};
            interface NamedInner {
              innerOnly: number;
              self: this;
            }
            interface OuterWithNamedInner {
              outerOnly: number;
              inner: NamedInner;
              boxed: { inner: NamedInner };
            }
            declare const outer: OuterWithNamedInner;
            outer.inner.self = outer.inner;
            outer.inner.self = outer;
            outer.boxed.inner.self = outer.boxed.inner;
            outer.boxed.inner.self = outer;
            """;
        var namedBoundary = TestCompiler.CompileDiagnosticsWithPositions(
            namedBoundarySource,
            strict: true);
        Assert.Equal([(13, 1, 2739), (15, 1, 2739)], Positions(namedBoundary));
        Assert.All(namedBoundary, static diagnostic =>
            Assert.Contains("from type 'NamedInner'", diagnostic.Message, StringComparison.Ordinal));

        const string intersectionOwnerSource = """
            export {};
            interface LeftCallableOwner {
              leftOnly: number;
              (this: this): void;
            }
            interface RightCallableOwner {
              rightOnly: string;
              (this: this): void;
            }
            interface OuterWithExtra {
              outerOnly: boolean;
              leftOnly: number;
              rightOnly: string;
              call: LeftCallableOwner & RightCallableOwner;
            }
            declare const receiver: OuterWithExtra;
            receiver.call = function () {
              this.leftOnly;
              this.rightOnly;
              this.outerOnly;
              this.missing;
            };
            """;
        var intersectionOwner = TestCompiler.CompileDiagnosticsWithPositions(
            intersectionOwnerSource,
            strict: true);
        Assert.Equal(
            [(17, 1, 2322), (20, 8, 2339), (21, 8, 2339)],
            Positions(intersectionOwner));
        Assert.Contains(
            "LeftCallableOwner & RightCallableOwner",
            intersectionOwner[0].Message,
            StringComparison.Ordinal);
        Assert.All(intersectionOwner.Skip(1), static diagnostic =>
        {
            Assert.False(diagnostic.Message.Contains("OuterWithExtra", StringComparison.Ordinal));
            Assert.Contains("leftOnly", diagnostic.Message, StringComparison.Ordinal);
            Assert.Contains("rightOnly", diagnostic.Message, StringComparison.Ordinal);
        });

        const string explicitIntersectionSource = """
            export {};
            interface LeftExplicitOwner {
              a: number;
              (this: LeftExplicitOwner): void;
            }
            interface RightExplicitOwner {
              b: string;
              (this: RightExplicitOwner): void;
            }
            interface ExplicitIntersectionReceiver {
              a: number;
              b: string;
              call: LeftExplicitOwner & RightExplicitOwner;
            }
            declare const receiver: ExplicitIntersectionReceiver;
            receiver.call = function () {
              this.a;
              this.b;
            };
            """;
        var explicitIntersection = TestCompiler.CompileDiagnosticsWithPositions(
            explicitIntersectionSource,
            strict: true);
        Assert.Equal(
            [(16, 1, 2322), (17, 8, 2339), (18, 8, 2339)],
            Positions(explicitIntersection));
        Assert.All(explicitIntersection.Skip(1), static diagnostic =>
            Assert.Contains(
                "type 'LeftExplicitOwner | RightExplicitOwner'",
                diagnostic.Message,
                StringComparison.Ordinal));

        const string singleIntersectionOwnerSource = """
            export {};
            interface CallableLeftOwner {
              leftOnly: number;
              (this: this): void;
            }
            interface PlainRightOwner {
              rightOnly: string;
            }
            interface OuterWithExtraSingle {
              outerOnly: boolean;
              leftOnly: number;
              rightOnly: string;
              call: CallableLeftOwner & PlainRightOwner;
            }
            declare const receiver: OuterWithExtraSingle;
            receiver.call = function () {
              this.leftOnly;
              this.rightOnly;
              this.outerOnly;
              this.missing;
            };
            """;
        var singleIntersectionOwner = TestCompiler.CompileDiagnosticsWithPositions(
            singleIntersectionOwnerSource,
            strict: true);
        Assert.Equal(
            [(16, 1, 2322), (19, 8, 2339), (20, 8, 2339)],
            Positions(singleIntersectionOwner));
        Assert.All(singleIntersectionOwner.Skip(1), static diagnostic =>
        {
            Assert.False(diagnostic.Message.Contains("OuterWithExtraSingle", StringComparison.Ordinal));
            Assert.Contains("leftOnly", diagnostic.Message, StringComparison.Ordinal);
            Assert.Contains("rightOnly", diagnostic.Message, StringComparison.Ordinal);
        });

        const string crossModuleConfig = """
            {
              "compilerOptions": {
                "strict": true,
                "module": "esnext",
                "moduleResolution": "bundler",
                "noEmit": true,
                "skipDefaultLibCheck": true
              },
              "files": ["left.ts", "right.ts", "index.ts"]
            }
            """;
        const string left = """
            export interface SameReceiver {
              a: number;
              (this: this): void;
            }
            """;
        const string right = """
            export interface SameReceiver {
              b: string;
              (this: this): void;
            }
            """;
        const string index = """
            import type { SameReceiver as LeftSameReceiver } from "./left";
            import type { SameReceiver as RightSameReceiver } from "./right";
            type CombinedCallable = LeftSameReceiver & RightSameReceiver;
            declare function acceptCombinedCallable(callback: CombinedCallable): void;
            acceptCombinedCallable(function () {
              this.a;
              this.b;
              this.missing;
            });
            """;
        var crossModule = CompileProjectWithConfig(
            crossModuleConfig,
            ("left.ts", left),
            ("right.ts", right),
            ("index.ts", index));
        Assert.Equal([(5, 24, 2345), (8, 8, 2339)], Positions(crossModule));
        Assert.DoesNotContain(crossModule, static diagnostic => diagnostic.Code == 2683);
        Assert.Contains("a: number", crossModule[1].Message, StringComparison.Ordinal);
        Assert.Contains("b: string", crossModule[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ComputedPropertyThisUsesGoBinderTraversalAndArrowParameterBoundary()
    {
        const string computedPropertySource = """
            export {};
            interface O {
              (this: { a: number }): void;
              (this: { b: string }): void;
            }
            interface R {
              a: number;
              b: string;
              key: "computedName";
              m: O;
            }
            declare const r: R;
            r.m = function () {
              return { [this.key]: 1 };
            };
            """;
        var computedProperty = TestCompiler.CompileDiagnosticsWithPositions(
            computedPropertySource,
            strict: true);
        Assert.Equal([(14, 18, 2339)], Positions(computedProperty));
        Assert.Contains(
            "type '{ a: number; } | { b: string; }'",
            computedProperty[0].Message,
            StringComparison.Ordinal);

        const string arrowBodySource = """
            export {};
            interface O {
              (this: { a: number }): void;
              (this: { b: string }): void;
            }
            interface R {
              a: number;
              b: string;
              key: "computedName";
              m: O;
            }
            declare const r: R;
            r.m = function () {
              const make = () => ({ [this.key]: 1 });
              return make();
            };
            """;
        var arrowBody = TestCompiler.CompileDiagnosticsWithPositions(
            arrowBodySource,
            strict: true);
        Assert.Equal([(14, 31, 2339)], Positions(arrowBody));
        Assert.Contains(
            "type '{ a: number; } | { b: string; }'",
            arrowBody[0].Message,
            StringComparison.Ordinal);

        const string arrowDefaultSource = """
            export {};
            interface O {
              (this: { a: number }): void;
              (this: { b: string }): void;
            }
            interface R {
              a: number;
              b: string;
              key: "computedName";
              m: O;
            }
            declare const r: R;
            r.m = function () {
              const f = (v = { [this.key]: 1 }) => v;
              return f();
            };
            """;
        var arrowDefault = TestCompiler.CompileDiagnosticsWithPositions(
            arrowDefaultSource,
            strict: true);
        Assert.Equal([(14, 21, 2683)], Positions(arrowDefault));
        Assert.Contains(
            "'this' implicitly has type 'any'",
            arrowDefault[0].Message,
            StringComparison.Ordinal);

        const string nestedRegularSource = """
            export {};
            interface O {
              (this: { a: number }): void;
              (this: { b: string }): void;
            }
            interface R {
              a: number;
              b: string;
              key: "computedName";
              m: O;
            }
            declare const r: R;
            r.m = function () {
              return function () { return this.key; };
            };
            """;
        var nestedRegular = TestCompiler.CompileDiagnosticsWithPositions(
            nestedRegularSource,
            strict: true);
        Assert.Equal([(14, 31, 2683)], Positions(nestedRegular));
    }

    [Fact]
    public void ComputedObjectMethodNamesFollowGoReturnContextSensitivity()
    {
        const string returnedMethodSource = """
            export {};
            interface O {
              (this: { a: number }): void;
              (this: { b: string }): void;
            }
            interface R {
              a: number;
              b: string;
              key: "computedName";
              m: O;
            }
            declare const r: R;
            r.m = function () {
              return { [this.key]() { return 1; } };
            };
            """;
        var returnedMethod = TestCompiler.CompileDiagnosticsWithPositions(
            returnedMethodSource,
            strict: true);
        Assert.Equal([(14, 18, 2339)], Positions(returnedMethod));
        Assert.Contains(
            "type '{ a: number; } | { b: string; }'",
            returnedMethod[0].Message,
            StringComparison.Ordinal);

        const string localMethodSource = """
            export {};
            interface O {
              (this: { a: number }): void;
              (this: { b: string }): void;
            }
            interface R {
              a: number;
              b: string;
              key: "computedName";
              m: O;
            }
            declare const r: R;
            r.m = function () {
              const o = { [this.key]() { return 1; } };
              return o;
            };
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            localMethodSource,
            strict: true));

        const string accessorSource = """
            export {};
            interface O {
              (this: { a: number }): void;
              (this: { b: string }): void;
            }
            interface R {
              a: number;
              b: string;
              key: "computedName";
              m: O;
            }
            declare const r: R;
            r.m = function () {
              return { get [this.key]() { return 1; } };
            };
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            accessorSource,
            strict: true));
    }

    [Fact]
    public void ArrowParameterInitializersUseEnclosingNonArrowReceiverPolicy()
    {
        const string objectMethodSource = """
            interface Receiver {
              x: number;
              run: (this: { x: number }) => number;
            }
            const receiver: Receiver = {
              x: 1,
              run() {
                const f = (value = this.x) => value;
                return f();
              },
            };
            """;
        var objectMethod = TestCompiler.CompileDiagnosticsWithPositions(
            objectMethodSource,
            strict: true);
        Assert.Equal([(8, 24, 2683)], Positions(objectMethod));

        const string classMethodSource = """
            class C {
              x = 1;
              m() {
                const f = (value = this.x) => value;
                return f();
              }
            }
            void new C().m();
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            classMethodSource,
            strict: true));

        const string explicitThisObjectMethodSource = """
            interface Receiver {
              x: number;
            }
            const receiver = {
              x: 1,
              run(this: Receiver, value = this.x) {
                const f = (fallback = this.x) => fallback;
                return f(value);
              },
            };
            void receiver;
            """;
        Assert.Empty(TestCompiler.CompileDiagnosticsWithPositions(
            explicitThisObjectMethodSource,
            strict: true));
    }

    private static (CompilerOptions Options, IReadOnlyList<Diagnostic> Diagnostics) LoadAndCompile(
        params (string Path, string Content)[] files)
    {
        using var project = new TemporaryProject();
        foreach (var (path, content) in files)
        {
            project.Write(path, content);
        }

        var loaded = ProjectLoader.Load(project.ConfigPath);
        var result = Compiler.CompileProject(loaded, emit: false);
        return (loaded.Options, result.Diagnostics.ToArray());
    }

    private static (int Line, int Column, int Code, string Message)[] CompileProjectWithConfig(
        string config,
        params (string Path, string Content)[] files)
    {
        using var project = new TemporaryProject();
        project.Write("tsconfig.json", config);
        foreach (var (path, content) in files)
        {
            project.Write(path, content);
        }

        var loaded = ProjectLoader.Load(project.ConfigPath);
        var result = Compiler.CompileProject(loaded, emit: false);
        return result.Diagnostics
            .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
            .ThenBy(static diagnostic => diagnostic.Span.Start)
            .ThenBy(static diagnostic => diagnostic.Code)
            .Select(diagnostic =>
            {
                var file = result.Files.First(candidate => candidate.Source.FilePath == diagnostic.FilePath);
                var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                return (position.Line + 1, position.Character + 1, diagnostic.Code, diagnostic.Message);
            })
            .ToArray();
    }

    private static (int Line, int Column, int Code)[] Positions(
        (int Line, int Column, int Code, string Message)[] diagnostics) =>
        diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray();

    private sealed class TemporaryProject : IDisposable
    {
        public TemporaryProject()
        {
            Root = Path.Combine(Path.GetTempPath(), "typescriptcs-noimplicitthis", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public string ConfigPath => Path.Combine(Root, "tsconfig.json");

        public string PathOf(string relativePath) =>
            Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));

        public void Write(string relativePath, string content)
        {
            var path = PathOf(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
