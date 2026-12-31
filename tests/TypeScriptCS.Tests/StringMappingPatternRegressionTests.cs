namespace TypeScriptCS.Tests;

// Provenance: pinned typescript-go 89d5d5b internal/checker/checker.go
// getStringMappingType / applyTemplateStringMapping and relater.go string-mapping relations.
public sealed class StringMappingPatternRegressionTests
{
    [Fact]
    public void PreservesStringMappingsAndReportsNestedPatternChains()
    {
        const string source = """
            type A = "aA";
            type B = Uppercase<A>;
            type C = Lowercase<A>;
            type ATemplate = `aA${string}`;
            type BTemplate = Uppercase<ATemplate>;
            type CTemplate = Lowercase<ATemplate>;

            declare let a: A;
            declare let b: B;
            declare let c: C;
            declare let aTemplate: ATemplate;
            declare let bTemplate: BTemplate;
            declare let cTemplate: CTemplate;
            aTemplate = a;
            bTemplate = b;
            cTemplate = c;
            a = aTemplate;
            b = bTemplate;
            c = cTemplate;

            declare let x1: string;
            declare let x2: Uppercase<string>;
            declare let x3: Lowercase<string>;
            x1 = x2;
            x1 = x3;
            x2 = "ABC";
            x3 = "abc";
            x2 = x1;
            x2 = x3;
            x3 = x1;
            x3 = x2;

            declare let u1: Uppercase<string>;
            declare let u2: Uppercase<Uppercase<string>>;
            declare let u3: Uppercase<Lowercase<string>>;
            u1 = u2;
            u1 = u3;
            u2 = u1;
            u2 = u3;
            u3 = u1;
            u3 = u2;

            type NonStringPat = Uppercase<`aA${number}${bigint}${boolean}`>;
            type EquivalentNonStringPat = `AA${Uppercase<`${number}`>}${Uppercase<`${bigint}`>}${Uppercase<`${boolean}`>}`;
            declare let ns1: NonStringPat;
            declare let ns2: EquivalentNonStringPat;
            ns1 = ns2;
            ns2 = ns1;

            declare let capTem: `A${string}`;
            declare let capStr: Capitalize<string>;
            declare let uncapTem: `a${string}`;
            declare let uncapStr: Uncapitalize<string>;
            capStr = capTem;
            capTem = capStr;
            uncapStr = uncapTem;
            uncapTem = uncapStr;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal(
            [
                (17, 1, 2322, "Type '`aA${string}`' is not assignable to type '\"aA\"'."),
                (18, 1, 2322, "Type '`AA${Uppercase<string>}`' is not assignable to type '\"AA\"'.\n  Type '`AA${string}`' is not assignable to type '\"AA\"'."),
                (19, 1, 2322, "Type '`aa${Lowercase<string>}`' is not assignable to type '\"aa\"'.\n  Type '`aa${string}`' is not assignable to type '\"aa\"'."),
                (28, 1, 2322, "Type 'string' is not assignable to type 'Uppercase<string>'."),
                (29, 1, 2322, "Type 'Lowercase<string>' is not assignable to type 'Uppercase<string>'."),
                (30, 1, 2322, "Type 'string' is not assignable to type 'Lowercase<string>'."),
                (31, 1, 2322, "Type 'Uppercase<string>' is not assignable to type 'Lowercase<string>'."),
                (40, 1, 2322, "Type 'Uppercase<string>' is not assignable to type 'Uppercase<Lowercase<string>>'.\n  Type 'string' is not assignable to type 'Lowercase<string>'."),
                (41, 1, 2322, "Type 'Uppercase<string>' is not assignable to type 'Uppercase<Lowercase<string>>'.\n  Type 'string' is not assignable to type 'Lowercase<string>'."),
                (55, 1, 2322, "Type 'Capitalize<string>' is not assignable to type '`A${string}`'.\n  Type 'string' is not assignable to type '`A${string}`'."),
                (57, 1, 2322, "Type 'Uncapitalize<string>' is not assignable to type '`a${string}`'.\n  Type 'string' is not assignable to type '`a${string}`'."),
            ],
            diagnostics.Select(static d => (d.Line, d.Column, d.Code, d.Message)).ToArray());
    }

    [Fact]
    public void PreservesGenericConstraintsAndTemplateMappingPlaceholders()
    {
        const string source = """
            function genericBounds<T extends string>(
              t: T,
              up: Uppercase<T>,
              low: Lowercase<T>,
              mapped: Uppercase<string>,
            ) {
              const upToMapped: Uppercase<string> = up;
              const mappedToUp: Uppercase<T> = mapped;
              const upToLow: Lowercase<string> = up;
              const upToT: T = up;
              const tToMapped: Uppercase<string> = t;
              const upToUp: Uppercase<T> = up;
              const upToString: string = up;
              void low;
              void upToMapped;
              void mappedToUp;
              void upToLow;
              void upToT;
              void tToMapped;
              void upToUp;
              void upToString;
            }

            function mappedConstraint<T extends Uppercase<string>>(value: T, base: Uppercase<string>) {
              const toBase: Uppercase<string> = value;
              const toMapped: T = base;
              const toLower: Lowercase<string> = value;
              void toBase;
              void toMapped;
              void toLower;
            }

            type Pattern = `a${string}`;
            type MappedPattern = Uppercase<Pattern>;
            type CapitalizedPattern = Capitalize<Pattern>;
            type CapitalizedWildcard = Capitalize<`${string}`>;
            type ExistingCapitalized = Capitalize<`A${string}`>;
            type MappedWildcard = Uppercase<`${string}`>;
            type MappedNestedSame = Uppercase<`${Uppercase<string>}`>;
            type MappedNumber = Uppercase<`a${number}`>;

            declare const mp: MappedPattern;
            declare const cp: CapitalizedPattern;
            declare const cw: CapitalizedWildcard;
            declare const ec: ExistingCapitalized;
            declare const mw: MappedWildcard;
            declare const mns: MappedNestedSame;
            declare const mn: MappedNumber;

            const mappedPatternOk: `A${Uppercase<string>}` = mp;
            const capitalizedPatternOk: `A${string}` = cp;
            const wildcardCapOk: Capitalize<string> = cw;
            const existingCapOk: `A${string}` = ec;
            const mappedWildcardOk: Uppercase<string> = mw;
            const mappedNestedSameOk: Uppercase<string> = mns;
            const mappedNumberOk: `A${Uppercase<`${number}`>}` = mn;
            const badMappedPattern: `A${Lowercase<string>}` = mp;
            const badCapitalizedWildcard: `A${string}` = cw;
            void mappedPatternOk;
            void capitalizedPatternOk;
            void wildcardCapOk;
            void existingCapOk;
            void mappedWildcardOk;
            void mappedNestedSameOk;
            void mappedNumberOk;
            void badMappedPattern;
            void badCapitalizedWildcard;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal(
            [
                (8, 9, 2322, "Type 'Uppercase<string>' is not assignable to type 'Uppercase<T>'.\n  Type 'string' is not assignable to type 'T'.\n    'string' is assignable to the constraint of type 'T', but 'T' could be instantiated with a different subtype of constraint 'string'."),
                (9, 9, 2322, "Type 'Uppercase<T>' is not assignable to type 'Lowercase<string>'."),
                (10, 9, 2322, "Type 'Uppercase<T>' is not assignable to type 'T'.\n  'Uppercase<T>' is assignable to the constraint of type 'T', but 'T' could be instantiated with a different subtype of constraint 'string'.\n    Type 'Uppercase<string>' is not assignable to type 'T'.\n      'Uppercase<string>' is assignable to the constraint of type 'T', but 'T' could be instantiated with a different subtype of constraint 'string'.\n        Type 'string' is not assignable to type 'T'.\n          'string' is assignable to the constraint of type 'T', but 'T' could be instantiated with a different subtype of constraint 'string'."),
                (11, 9, 2322, "Type 'T' is not assignable to type 'Uppercase<string>'.\n  Type 'string' is not assignable to type 'Uppercase<string>'."),
                (26, 9, 2322, "Type 'Uppercase<string>' is not assignable to type 'T'.\n  'Uppercase<string>' is assignable to the constraint of type 'T', but 'T' could be instantiated with a different subtype of constraint 'string'.\n    Type 'string' is not assignable to type 'T'.\n      'string' is assignable to the constraint of type 'T', but 'T' could be instantiated with a different subtype of constraint 'string'."),
                (27, 9, 2322, "Type 'T' is not assignable to type 'Lowercase<string>'.\n  Type 'Uppercase<string>' is not assignable to type 'Lowercase<string>'."),
                (57, 7, 2322, "Type '`A${Uppercase<string>}`' is not assignable to type '`A${Lowercase<string>}`'."),
                (58, 7, 2322, "Type 'Capitalize<string>' is not assignable to type '`A${string}`'.\n  Type 'string' is not assignable to type '`A${string}`'."),
            ],
            diagnostics.Select(static d => (d.Line, d.Column, d.Code, d.Message)).ToArray());
    }

    [Fact]
    public void PreservesFreshLiteralMembershipButGeneralizesMismatchDisplay()
    {
        const string source = """
            declare let upper: Uppercase<string>;
            declare let lower: Lowercase<string>;
            upper = "ABC";
            lower = "abc";
            upper = "AbC";
            lower = "AbC";
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal(
            [
                (5, 1, 2322, "Type 'string' is not assignable to type 'Uppercase<string>'."),
                (6, 1, 2322, "Type 'string' is not assignable to type 'Lowercase<string>'."),
            ],
            diagnostics.Select(static d => (d.Line, d.Column, d.Code, d.Message)).ToArray());
    }

    [Fact]
    public void PreservesStringMappingsOverGenericIntersections()
    {
        const string source = """
            function positive<T extends string, U extends string>(
              x: Uppercase<T & U>,
              y: Lowercase<T & U>
            ) {
              const toUpper: Uppercase<string> = x;
              const toUpperT: Uppercase<T> = x;
              const toSelf: Uppercase<T & U> = x;
              const badLower: Lowercase<string> = x;
              const badUpperFromLower: Uppercase<string> = y;
              void toUpper;
              void toUpperT;
              void toSelf;
              void badLower;
              void badUpperFromLower;
            }

            function negative<T extends string, U extends string>(
              upT: Uppercase<T>
            ): Uppercase<T & U> {
              const bad: Uppercase<T & U> = upT;
              return bad;
            }

            type Pattern<T extends string, U extends string> = `id-${Uppercase<T & U>}`;
            function pattern<T extends string, U extends string>(
              value: Pattern<T, U>,
              narrow: `id-${Uppercase<T>}`
            ): Pattern<T, U> {
              const ok: `id-${Uppercase<string>}` = value;
              const bad: Pattern<T, U> = narrow;
              void ok;
              return bad;
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal(
            [(8, 9, 2322), (9, 9, 2322), (20, 9, 2322), (30, 9, 2322)],
            diagnostics.Select(static d => (d.Line, d.Column, d.Code)).ToArray());
        Assert.Equal(
            "Type 'Uppercase<T & U>' is not assignable to type 'Lowercase<string>'.",
            diagnostics[0].Message);
        Assert.Equal(
            "Type 'Lowercase<T & U>' is not assignable to type 'Uppercase<string>'.",
            diagnostics[1].Message);
        Assert.StartsWith(
            "Type 'Uppercase<T>' is not assignable to type 'Uppercase<T & U>'.\n" +
            "  Type 'T' is not assignable to type 'T & U'.",
            diagnostics[2].Message);
        Assert.Equal(
            "Type '`id-${Uppercase<T>}`' is not assignable to type '`id-${Uppercase<T & U>}`'.",
            diagnostics[3].Message);
    }
}
