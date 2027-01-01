namespace TypeScriptCS.Tests;

public sealed class ObjectLiteralAccessorExcessRegressionTests
{
    [Fact]
    public void DirectCallReportsExcessAccessorsAsTS2353()
    {
        const string source = """
            interface Options { required: boolean; }
            declare function accept(options: Options): void;
            accept({
              required: true,
              get extra() { return 1; },
            });
            accept({
              required: true,
              set extra(value: number) { void value; },
            });
            accept({
              required: true,
              get ['computed']() { return 1; },
            });
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [(5, 2353), (9, 2353), (13, 2353)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Contains("extra", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("extra", diagnostics[1].Message, StringComparison.Ordinal);
        Assert.Contains("computed", diagnostics[2].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void KnownAndDynamicComputedAccessorsStayAccepted()
    {
        const string source = """
            interface Options { required: boolean; known?: string; }
            declare function accept(options: Options): void;
            declare const key: string;
            accept({required: true, get known() { return 'ok' as const; }});
            accept({required: true, set known(value: string) { void value; }});
            accept({required: true, get [key]() { return 1; }});
            accept({required: true, set [key](value: number) { void value; }});
            const annotated: Options = {
              required: true,
              get [key]() { return 1; },
            };
            void annotated;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void AnnotationsPairsAndExpectDirectivesDoNotDuplicateOrLeak()
    {
        const string source = """
            interface Options { required: boolean; }
            declare const key: string;
            declare function accept(options: Options): void;
            const annotated: Options = {
              required: true,
              get extra() { return 1; },
            };
            const annotatedComputed: Options = {
              required: true,
              get [key]() { return 1; },
            };
            accept({
              required: true,
              get paired() { return 1; },
              set paired(value: number) { void value; },
            });
            accept({
              required: true,
              // @ts-expect-error expected excess getter
              get suppressed() { return 1; },
            });
            void annotated;
            void annotatedComputed;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [(6, 2353), (14, 2353)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Contains("extra", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("paired", diagnostics[1].Message, StringComparison.Ordinal);
        Assert.DoesNotContain(diagnostics, static diagnostic => diagnostic.Code == 2578);
    }

    [Fact]
    public void KnownAccessorTypeMismatchRemainsARelationError()
    {
        const string source = """
            interface Options { required: boolean; known: string; }
            declare function accept(options: Options): void;
            accept({
              required: true,
              get known() { return 1; },
            });
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));
        Assert.Equal((5, 2322), (diagnostic.Line, diagnostic.Code));
    }

    [Fact]
    public void ComputedLiteralTypedAccessorKeysReportExcessAndPreserveDynamicBoundary()
    {
        const string source = """
            interface Options { required: boolean; known?: string; }
            declare function accept(options: Options): void;
            const literalKey: 'extra' = 'extra';
            type AliasKey = 'extra';
            const aliasKey: AliasKey = 'extra';
            const copiedKey = literalKey;
            const unionKey: 'extra' | 'other' = 'extra';
            declare const declaredKey: 'extra';
            let mutableLiteralKey: 'extra' = 'extra';
            let dynamicKey: string = 'extra';
            const knownKey: 'known' = 'known';
            accept({required: true, get [literalKey]() { return 1; }});
            const annotatedLiteral: Options = {
              required: true,
              get [literalKey]() { return 1; },
            };
            accept({required: true, set [aliasKey](value: number) { void value; }});
            const annotatedUnion: Options = {
              required: true,
              get [unionKey]() { return 1; },
            };
            accept({required: true, get [copiedKey]() { return 1; }});
            accept({required: true, get [declaredKey]() { return 1; }});
            accept({required: true, get [mutableLiteralKey]() { return 1; }});
            accept({required: true, get [dynamicKey]() { return 1; }});
            const annotatedDynamic: Options = {
              required: true,
              get [dynamicKey]() { return 1; },
            };
            accept({required: true, get [knownKey]() { return 'ok' as const; }});
            const annotatedKnown: Options = {
              required: true,
              set [knownKey](value: string) { void value; },
            };
            void annotatedLiteral;
            void annotatedUnion;
            void annotatedDynamic;
            void annotatedKnown;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [(12, 2353), (15, 2353), (17, 2353), (20, 2353), (22, 2353), (23, 2353), (24, 2353)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        var expectedNames = new[]
        {
            "[literalKey]", "[literalKey]", "[aliasKey]", "[unionKey]",
            "[copiedKey]", "[declaredKey]", "[mutableLiteralKey]",
        };
        for (var i = 0; i < expectedNames.Length; i++)
        {
            Assert.Contains(expectedNames[i], diagnostics[i].Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ComputedAccessorDiagnosticsPreserveSourceNamesAndDeclarationOrder()
    {
        const string source = """
            interface Options { required: boolean; }
            declare function accept(options: Options): void;
            const literalKey: 'extra' = 'extra';
            const aliasKey: 'extra' = 'extra';
            accept({required: true, get ['extra']() { return 1; }});
            const annotatedDouble: Options = {
              required: true,
              get ["extra"]() { return 1; },
            };
            const templateKey = `extra` as const;
            const annotatedTemplateIdentifier: Options = {
              required: true,
              get [templateKey]() { return 1; },
            };
            const annotatedTemplateLiteral: Options = {
              required: true,
              get [`extra`]() { return 1; },
            };
            const numberKey: 1 = 1;
            accept({required: true, get [numberKey]() { return 1; }});
            const pairedGetterFirst: Options = {
              required: true,
              get [literalKey]() { return 1; },
              set [literalKey](value: number) { void value; },
            };
            const pairedSetterFirst: Options = {
              required: true,
              set [aliasKey](value: number) { void value; },
              get [aliasKey]() { return 1; },
            };
            const twoUnknownKeys: Options = {
              required: true,
              get [literalKey]() { return 1; },
              get ['second']() { return 1; },
            };
            void annotatedDouble;
            void annotatedTemplateIdentifier;
            void annotatedTemplateLiteral;
            void pairedGetterFirst;
            void pairedSetterFirst;
            void twoUnknownKeys;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [(5, 2353), (8, 2353), (13, 2353), (17, 2353), (20, 2353), (23, 2353), (28, 2353), (33, 2353)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        var expectedNames = new[]
        {
            "['extra']", "[\"extra\"]", "[templateKey]", "[`extra`]",
            "[numberKey]", "[literalKey]", "[aliasKey]", "[literalKey]",
        };
        for (var i = 0; i < expectedNames.Length; i++)
        {
            Assert.Contains(expectedNames[i], diagnostics[i].Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MutableUnionAccessorKeysFollowDeclaredUnionBoundary()
    {
        const string source = """
            interface Options { required: boolean; known?: string; }
            declare function accept(options: Options): void;
            const knownUnion: 'known' | 'other' = 'known';
            accept({required: true, get [knownUnion]() { return 'ok' as const; }});
            const annotatedKnownUnion: Options = {
              required: true,
              get [knownUnion]() { return 'ok' as const; },
            };
            const unknownUnion: 'extra' | 'other' = 'extra';
            accept({required: true, get [unknownUnion]() { return 1; }});
            const annotatedUnknownUnion: Options = {
              required: true,
              get [unknownUnion]() { return 1; },
            };
            let reassigned: 'extra' | 'other' = 'extra';
            reassigned = 'other';
            accept({required: true, get [reassigned]() { return 1; }});
            const annotatedReassigned: Options = {
              required: true,
              get [reassigned]() { return 1; },
            };
            declare const dynamicUnion: 'extra' | 'other';
            accept({required: true, get [dynamicUnion]() { return 1; }});
            const annotatedDynamicUnion: Options = {
              required: true,
              get [dynamicUnion]() { return 1; },
            };
            void annotatedKnownUnion;
            void annotatedUnknownUnion;
            void annotatedReassigned;
            void annotatedDynamicUnion;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [(10, 2353), (13, 2353)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.All(diagnostics, static diagnostic => Assert.Contains("[unknownUnion]", diagnostic.Message, StringComparison.Ordinal));
    }
}
