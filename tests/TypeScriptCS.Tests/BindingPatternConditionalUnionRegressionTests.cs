namespace TypeScriptCS.Tests;

public sealed class BindingPatternConditionalUnionRegressionTests
{
    [Fact]
    public void BindingPatternConditionalReducesExactFreshLiteralIntoAliasedIntersection()
    {
        const string source = """
            type SigAlg = 'HS256' | 'RS256' | 'ES256';
            type VerifyOptions = {
              iss?: string;
              aud?: string | string[];
              nbf?: boolean;
            };
            type VerifyOptionsWithAlg = { alg: SigAlg } & VerifyOptions;

            declare const options: SigAlg | VerifyOptionsWithAlg;
            const { alg, iss, aud, nbf = true } =
              typeof options === 'string' ? { alg: options } : options;

            void alg;
            void iss;
            void aud;
            void nbf;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void BindingPatternConditionalReducesFreshLiteralInFalseBranch()
    {
        const string source = """
            type SigAlg = 'HS256' | 'RS256' | 'ES256';
            type VerifyOptions = {
              iss?: string;
              aud?: string | string[];
              nbf?: boolean;
            };
            type VerifyOptionsWithAlg = { alg: SigAlg } & VerifyOptions;

            declare const options: SigAlg | VerifyOptionsWithAlg;
            const { alg, iss, aud, nbf = true } =
              typeof options !== 'string' ? options : { alg: options };

            void alg;
            void iss;
            void aud;
            void nbf;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void BindingPatternConditionalReducesInstanceofFreshLiteralIntoNullishFallback()
    {
        const string source = """
            class RequestLike {
              private brand = 0;
            }

            type ProxyOptions = {
              raw?: RequestLike;
              customFetch?: (request: RequestLike) => number;
              strictConnectionProcessing?: boolean;
            };

            declare const init: ProxyOptions | RequestLike | undefined;
            const { raw, customFetch, strictConnectionProcessing = false, ...rest } =
              init instanceof RequestLike ? { raw: init } : (init ?? {});

            void raw;
            void customFetch;
            void strictConnectionProcessing;
            void rest;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void BindingPatternConditionalKeepsFreshLiteralWithExcessKnownProperty()
    {
        const string source = """
            type Target = { b: string };
            declare const target: Target;
            declare const flag: boolean;
            declare const b: string;
            const { a, b: outB } = flag ? { a: 'x', b } : target;
            void a;
            void outB;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal(
            "Property 'a' does not exist on type 'Target | { a: string; b: string; }'.",
            diagnostic.Message);
    }

    [Fact]
    public void BindingPatternConditionalKeepsFreshLiteralWithDifferentPropertyType()
    {
        const string source = """
            type Target = { value: string };
            declare const target: Target;
            declare const flag: boolean;
            const { value } = flag ? { value: 1 } : target;
            const mustBeString: string = value;
            void mustBeString;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(
            "Type 'string | number' is not assignable to type 'string'.\n" +
            "  Type 'number' is not assignable to type 'string'.",
            diagnostic.Message);
    }

    [Fact]
    public void BindingPatternConditionalPreservesPrivateSameNameBrandError()
    {
        const string source = """
            class Branded {
              private secret: number = 0;
              common: string = 'common';
              extra?: string;
            }

            declare const target: Branded;
            declare const flag: boolean;
            declare const secret: number;
            declare const common: string;
            const { extra } = flag ? { secret, common } : target;
            void extra;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal(
            "Property 'extra' does not exist on type 'Branded | { secret: number; common: string; }'.",
            diagnostic.Message);
    }

    [Fact]
    public void BindingPatternConditionalPreservesOptionalProtectedMemberError()
    {
        const string source = """
            class ProtectedTarget {
              common: string = 'common';
              protected hidden?: string;
            }

            declare const target: ProtectedTarget;
            declare const flag: boolean;
            declare const common: string;
            const { common: selected, hidden } = flag ? { common } : target;
            void selected;
            void hidden;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'hidden' does not exist on type '{ common: string; }'.", diagnostic.Message);
    }

    [Fact]
    public void BindingPatternConditionalPreservesProtectedIntersectionMemberError()
    {
        const string source = """
            class ProtectedBase {
              protected p = 'p';
            }

            type Target = ProtectedBase & { q?: number };
            declare const target: Target;
            declare const flag: boolean;
            const { p, q } = flag ? { p: 'p' } : target;
            void p;
            void q;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Contains("Target", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("{ p: string; }", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BindingPatternConditionalRejectsNestedPrivateBrandMismatch()
    {
        const string source = """
            class BrandA {
              private secret: number = 0;
              common: string = 'common';
            }

            class BrandB {
              private secret: number = 0;
              common: string = 'common';
            }

            class Holder {
              inner: BrandA = new BrandA();
              extra?: string;
            }

            declare const target: Holder;
            declare const source: BrandB;
            declare const flag: boolean;
            const { extra } = flag ? { inner: source } : target;
            void extra;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'extra' does not exist on type 'Holder | { inner: BrandB; }'.", diagnostic.Message);
    }

    [Fact]
    public void BindingPatternConditionalRejectsNestedProtectedBrandMismatch()
    {
        const string source = """
            class ProtectedA {
              protected secret: number = 0;
              common: string = 'common';
            }

            class ProtectedB {
              protected secret: number = 0;
              common: string = 'common';
            }

            class Holder {
              inner: ProtectedA = new ProtectedA();
              extra?: string;
            }

            declare const target: Holder;
            declare const source: ProtectedB;
            declare const flag: boolean;
            const { extra } = flag ? { inner: source } : target;
            void extra;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'extra' does not exist on type 'Holder | { inner: ProtectedB; }'.", diagnostic.Message);
    }

    [Fact]
    public void BindingPatternConditionalRejectsOptionalNestedPrivateBrandMismatch()
    {
        const string source = """
            class BrandA {
              private secret: number = 0;
              common: string = 'common';
            }

            class BrandB {
              private secret: number = 0;
              common: string = 'common';
            }

            class Holder {
              inner?: BrandA;
              extra?: string;
            }

            declare const target: Holder;
            declare const source: BrandB;
            declare const flag: boolean;
            const { extra } = flag ? { inner: source } : target;
            void extra;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'extra' does not exist on type 'Holder | { inner: BrandB; }'.", diagnostic.Message);
    }

    [Fact]
    public void BindingPatternConditionalStillReducesPublicClassTarget()
    {
        const string source = """
            class PublicTarget {
              common: string = 'common';
              extra?: string;
            }

            declare const target: PublicTarget;
            declare const flag: boolean;
            declare const common: string;
            const { common: selected, extra } = flag ? { common } : target;
            void selected;
            void extra;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void BindingPatternConditionalStillReducesReferenceIdenticalNestedBrand()
    {
        const string source = """
            class BrandA {
              private secret: number = 0;
              common: string = 'common';
            }

            class Holder {
              inner: BrandA = new BrandA();
              extra?: string;
            }

            declare const target: Holder;
            declare const source: BrandA;
            declare const flag: boolean;
            const { extra, inner } = flag ? { inner: source } : target;
            void extra;
            void inner;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void BindingPatternConditionalStillReducesNestedLiteralUnion()
    {
        const string source = """
            type SigAlg = 'HS256' | 'RS256';

            class Holder {
              alg: SigAlg = 'HS256';
              extra?: string;
            }

            declare const target: Holder;
            declare const source: SigAlg;
            declare const flag: boolean;
            const { alg, extra } = flag ? { alg: source } : target;
            void alg;
            void extra;
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }
}
