namespace TypeScriptCS.Tests;

/// <summary>
/// Pinned-Go regression coverage for hasCorrectTypeArgumentArity during overload
/// selection: explicit type arguments must cover every parameter without a declared
/// default before an overload candidate can be selected.
/// </summary>
public sealed class OverloadExplicitTypeArgumentArityRegressionTests
{
    [Fact]
    public void ExplicitTypeArgumentSelectsMatchingOverloadAndKeepsReturnType()
    {
        const string source = """
            interface ParseBody {
              <Options extends Partial<{ all: boolean; dot: boolean }>, T extends Record<string, unknown>>(
                request: string,
                options?: Options
              ): Promise<T>;
              <T extends Record<string, unknown>>(
                request: string,
                options?: Partial<{ all: boolean; dot: boolean }>
              ): Promise<T>;
            }
            declare const parseBody: ParseBody;
            declare const request: string;
            async function parse() {
              const params = await parseBody<Record<string, string>>(request);
              const method: string = params['method'];
              delete params['method'];
              const body: Record<string, string> = params;
              return [method, body];
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void ExplicitTypeArgumentPreservesDeclaredDefaultsOnMatchingOverload()
    {
        const string source = """
            declare const overloaded: {
              <A, B>(a: A, b: B): [A, B];
              <T, U = T>(a: T, b: U): [T, U];
            };
            const pair = overloaded<string>('a', 'a');
            const first: string = pair[0];
            const second: string = pair[1];
            declare function plain<A, B = A>(a: A, b: B): [A, B];
            const plainPair = plain<number>(1, 2);
            const firstPlain: number = plainPair[0];
            const secondPlain: number = plainPair[1];
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void MatchingOverloadStillReportsIncompatibleValueAfterExplicitTypeArgument()
    {
        const string source = """
            declare const overloaded: {
              <A, B>(a: A, b: B): [A, B];
              <T, U = T>(a: T, b: U): [T, U];
            };
            const wrongValue = overloaded<string>('a', 1);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 44, 2345), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Argument of type 'number' is not assignable to parameter of type 'string'.",
            diagnostic.Message);
    }

    [Fact]
    public void OversuppliedExplicitTypeArgumentsOnOverloadsReportTS2558()
    {
        const string source = """
            declare const parse: {
              <A, T extends Record<string, unknown>>(input: string, options?: A): Promise<T>;
              <T extends Record<string, unknown>>(input: string, options?: { flag?: boolean }): Promise<T>;
            };
            const tooMany = parse<string, number, boolean>('input');
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 23, 2558), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Expected 2 type arguments, but got 3.", diagnostic.Message);
    }

    [Fact]
    public void UndersuppliedExplicitTypeArgumentsOnOverloadsReportTS2558()
    {
        const string source = """
            declare const bothTwo: {
              <A, B>(a: A, b: B): [A, B];
              <T, U>(a: T, b: U): [T, U];
            };
            const tooFew = bothTwo<string>('a', 'a');
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 24, 2558), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Expected 2 type arguments, but got 1.", diagnostic.Message);
    }

    [Fact]
    public void MatchingArityOverloadStillReportsViolatedConstraint()
    {
        const string source = """
            declare const constrained: {
              <A, B>(a: A): [A, B];
              <T extends string>(a: T): T;
            };
            const bad = constrained<number>(1);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 25, 2344), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Type 'number' does not satisfy the constraint 'string'.", diagnostic.Message);
    }

    [Fact]
    public void TypeArgumentCountBetweenDisjointOverloadRangesReportsTS2743()
    {
        const string source = """
            declare const mixed: {
              <A>(a: A): A;
              <A, B, C>(a: A): [A, B, C];
            };
            const none = mixed<string, number>('x');
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 20, 2743), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "No overload expects 2 type arguments, but overloads do exist that expect either 1 or 3 type arguments.",
            diagnostic.Message);
    }

    [Fact]
    public void ExplicitTypeArgumentConstraintFailureDoesNotHideTooFewValueArguments()
    {
        const string source = """
            declare const f: { <T extends string>(a: T, b: T): T };
            f<number>(1);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((2, 1, 2554), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Expected 2 arguments, but got 1.", diagnostic.Message);
    }

    [Fact]
    public void ExplicitTypeArgumentConstraintFailureDoesNotHideTooManyValueArguments()
    {
        const string source = """
            declare const f: { <T extends string>(a: T, b: T): T };
            f<number>(1, 2, 3);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((2, 17, 2554), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Expected 2 arguments, but got 3.", diagnostic.Message);
    }

    [Fact]
    public void ArgumentTypeFailureTakesPriorityOverEarlierOverloadConstraintFailure()
    {
        const string source = """
            declare const f: {
              <T extends string>(a: T, b: T): T;
              <T>(a: T, b: number): T;
            };
            f<number>(1, 'x');
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 14, 2345), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Argument of type 'string' is not assignable to parameter of type 'number'.",
            diagnostic.Message);
    }

    [Fact]
    public void ArgumentTypeFailureTakesPriorityOverLaterOverloadConstraintFailure()
    {
        const string source = """
            declare const f: {
              <T>(a: T, b: number): T;
              <T extends string>(a: T, b: T): T;
            };
            f<number>(1, 'x');
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 14, 2345), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal(
            "Argument of type 'string' is not assignable to parameter of type 'number'.",
            diagnostic.Message);
    }

    [Fact]
    public void SingleCandidateConstraintFailureStillPrecedesValueTypeFailure()
    {
        const string source = """
            declare const f: { <T extends string>(a: T, b: T): T };
            f<number>(1, 2);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((2, 3, 2344), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Type 'number' does not satisfy the constraint 'string'.", diagnostic.Message);
    }

    [Fact]
    public void ValidArityConstraintFailureSurvivesAnotherOverloadsValueArityFailure()
    {
        const string source = """
            declare const f: {
              <T extends string>(a: T, b: T): T;
              <T>(a: T, b: T, c: T): T;
            };
            f<number>(1, 2);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 3, 2344), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Type 'number' does not satisfy the constraint 'string'.", diagnostic.Message);
    }

    [Fact]
    public void LastArityValidOverloadConstraintFailureMatchesPinnedGo()
    {
        const string source = """
            declare const f: {
              <T extends string>(a: T): T;
              <T extends number>(a: T, b?: T): T;
            };
            f<boolean>(true);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 3, 2344), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Type 'boolean' does not satisfy the constraint 'number'.", diagnostic.Message);
    }

    [Fact]
    public void ExplicitTypeArgumentArityFailurePrecedesValueArgumentArityFailure()
    {
        const string source = """
            declare const f: { <T extends string>(a: T, b: T): T };
            f<number, string>(1);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((2, 3, 2558), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Expected 1 type arguments, but got 2.", diagnostic.Message);
    }

    [Fact]
    public void ExplicitOverloadTooFewValueArgumentsStillSubstitutesReturnType()
    {
        const string source = """
            declare const f: { <T>(a: T, b: T): T };
            const x = f<string>('a');
            x.toUpperCase();
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((2, 11, 2554), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Expected 2 arguments, but got 1.", diagnostic.Message);
    }

    [Fact]
    public void ExplicitOverloadTooManyValueArgumentsStillSubstitutesReturnType()
    {
        const string source = """
            declare const f: { <T>(a: T): T };
            const x = f<number>(1, 2);
            x.toFixed();
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((2, 24, 2554), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Expected 1 arguments, but got 2.", diagnostic.Message);
    }

    [Fact]
    public void OversuppliedExplicitTypeArgumentsStillInstantiateFailureResult()
    {
        const string source = """
            declare const f: { <T>(a: T): T };
            const x = f<string, number>('a');
            x.toUpperCase();
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((2, 13, 2558), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Expected 1 type arguments, but got 2.", diagnostic.Message);
    }

    [Fact]
    public void UndersuppliedExplicitTypeArgumentsKeepUnknownFailureResult()
    {
        const string source = """
            declare const f: { <T, U>(a: T): U };
            const x = f<string>('a');
            x.toString();
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Collection(
            diagnostics,
            diagnostic =>
            {
                Assert.Equal((2, 13, 2558), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
                Assert.Equal("Expected 2 type arguments, but got 1.", diagnostic.Message);
            },
            diagnostic =>
            {
                Assert.Equal((3, 1, 18046), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
                Assert.Equal("'x' is of type 'unknown'.", diagnostic.Message);
            });
    }

    [Fact]
    public void UndersuppliedDefaultFailureCandidatePreservesPinnedGoFallbackType()
    {
        const string source = """
            declare const f: { <T, U = T>(a: T, b: U): [T, U] };
            const x = f<string>('a');
            x[1].toUpperCase();
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Collection(
            diagnostics,
            diagnostic =>
            {
                Assert.Equal((2, 11, 2554), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
                Assert.Equal("Expected 2 arguments, but got 1.", diagnostic.Message);
            },
            diagnostic =>
            {
                Assert.Equal((3, 6, 2339), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
                Assert.Equal("Property 'toUpperCase' does not exist on type 'T'.", diagnostic.Message);
            });
    }

    [Fact]
    public void ConstraintFailureStillSubstitutesReturnTypeForDownstreamChecks()
    {
        const string source = """
            declare const f: { <T extends string>(a: T, b: T): T };
            const x = f<number>(1, 2);
            x.toFixed();
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((2, 13, 2344), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Type 'number' does not satisfy the constraint 'string'.", diagnostic.Message);
    }

    [Fact]
    public void FailedOverloadResultUsesOriginalCandidateBeforeArityFiltering()
    {
        const string source = """
            declare const f: {
              <T, U>(a: T, b: U, c: U): [T, U, 1];
              <T extends number>(a: T, b?: T): T;
            };
            const x = f<boolean>(true);
            const y: [boolean, unknown, 1] = x;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 13, 2344), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Type 'boolean' does not satisfy the constraint 'number'.", diagnostic.Message);
    }

    [Fact]
    public void LiteralParameterOverloadFollowsGoSpecializationOrderFirst()
    {
        const string source = """
            declare const f: {
              <T extends string>(a: T): T;
              <T extends number>(a: 1): T;
            };
            const x = f<boolean>(true);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 13, 2344), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Type 'boolean' does not satisfy the constraint 'string'.", diagnostic.Message);
    }

    [Fact]
    public void LiteralParameterOverloadFollowsGoSpecializationOrderSecond()
    {
        const string source = """
            declare const f: {
              <T extends number>(a: 1): T;
              <T extends string>(a: T): T;
            };
            const x = f<boolean>(true);
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal((5, 13, 2344), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.Equal("Type 'boolean' does not satisfy the constraint 'string'.", diagnostic.Message);
    }

    // Pinned typescript-go getSignatureFromDeclaration sets SignatureFlagsHasLiteralTypes only
    // when Parameter.Type.Kind is directly KindLiteralType. Negative numeric literal syntax is
    // a LiteralType node, while parentheses, aliases, and unions remain distinct type nodes.
    [Fact]
    public void DirectNegativeLiteralParameterFollowsGoSpecializationOrder()
    {
        const string source = """
            declare const f: {
              <T>(a: T): "regular";
              <T>(a: -1): "literal";
            };
            const x: "literal" = f<number>(-1);
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void ParenthesizedLiteralParameterDoesNotFollowGoSpecializationOrder()
    {
        const string source = """
            declare const f: {
              <T>(a: T): "first";
              <T>(a: (1)): "second";
            };
            const x: "first" = f<number>(1);
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void ParenthesizedNegativeLiteralParameterDoesNotFollowGoSpecializationOrder()
    {
        const string source = """
            declare const f: {
              <T>(a: T): "first";
              <T>(a: (-1)): "second";
            };
            const x: "first" = f<number>(-1);
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void LiteralTypeAliasDoesNotFollowGoSpecializationOrder()
    {
        const string source = """
            type Lit = 1;
            declare const f: {
              <T>(a: T): "first";
              <T>(a: Lit): "second";
            };
            const x: "first" = f<number>(1);
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void NegativeLiteralTypeAliasDoesNotFollowGoSpecializationOrder()
    {
        const string source = """
            type Lit = -1;
            declare const f: {
              <T>(a: T): "first";
              <T>(a: Lit): "second";
            };
            const x: "first" = f<number>(-1);
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void UnionLiteralParameterDoesNotFollowGoSpecializationOrder()
    {
        const string source = """
            declare const f: {
              <T>(a: T): "first";
              <T>(a: 1 | 2): "second";
            };
            const x: "first" = f<number>(1);
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }

    [Fact]
    public void RedundantUnionLiteralParameterDoesNotFollowGoSpecializationOrder()
    {
        const string source = """
            declare const f: {
              <T>(a: T): "first";
              <T>(a: 1 | 1): "second";
            };
            const x: "first" = f<number>(1);
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source));
    }
}
