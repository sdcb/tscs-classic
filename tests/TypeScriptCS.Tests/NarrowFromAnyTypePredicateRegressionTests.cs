namespace TypeScriptCS.Tests;

public sealed class NarrowFromAnyTypePredicateRegressionTests
{
    [Fact]
    public void TypePredicateNarrowedObjectsAndTypedObjectsReportTs2349()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            declare var x: any;
            declare function isObject(v: unknown): v is Object;
            declare function isFunction(v: unknown): v is Function;
            declare function isAnything(v: unknown): v is {};
            if (isObject(x)) {
                x();
                x.method;
            }
            if (isFunction(x)) {
                x();
                x.prop;
            }
            if (isAnything(x)) {
                x();
                x.method;
            }
            declare const plain: {};
            plain();
            declare const callableUnion: { (): string } | { (): number };
            callableUnion();
            declare const shaped: { a: number };
            shaped();
            """, target: "es2015", strict: false);

        Assert.Equal(
            [(14, 5, 2349), (15, 7, 2339), (18, 1, 2349), (22, 1, 2349)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "This expression is not callable.\n  Type '{}' has no call signatures.",
            diagnostics[0].Message);
        Assert.Equal(
            "Property 'method' does not exist on type '{}'.",
            diagnostics[1].Message);
        Assert.Equal(diagnostics[0].Message, diagnostics[2].Message);
        Assert.Equal(
            "This expression is not callable.\n  Type '{ a: number; }' has no call signatures.",
            diagnostics[3].Message);
    }

    [Fact]
    public void MissingPropertiesReportAccessibleGoSpellingSuggestions()
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            declare var x: any;
            declare function isError(v: unknown): v is Error;
            declare function isDate(v: unknown): v is Date;
            if (isError(x)) {
                x.message;
                x.mesage;
            }
            if (isDate(x)) {
                x.getHuors();
            }
            interface Small { cat: number; alpha: number; }
            declare const small: Small;
            small.Cat;
            small.alpah;
            small.zzzzzzzz;
            class Base {
                private secret: number = 1;
                protected prot: number = 2;
                inside() {
                    this.secrt;
                    this.prott;
                }
            }
            class Derived extends Base {
                insideDerived() {
                    this.secrt;
                    this.prott;
                }
            }
            declare const base: Base;
            base.secrt;
            const direct = { alpha: 1 };
            const { alpah } = direct;
            """, target: "es2015", strict: false);

        Assert.Equal(
            [
                (6, 7, 2551),
                (9, 7, 2551),
                (13, 7, 2551),
                (14, 7, 2551),
                (15, 7, 2339),
                (20, 14, 2551),
                (21, 14, 2551),
                (26, 14, 2339),
                (27, 14, 2551),
                (31, 6, 2339),
                (33, 9, 2339),
            ],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Property 'mesage' does not exist on type 'Error'. Did you mean 'message'?",
            diagnostics[0].Message);
        Assert.Equal(
            "Property 'getHuors' does not exist on type 'Date'. Did you mean 'getHours'?",
            diagnostics[1].Message);
        Assert.Equal(
            "Property 'Cat' does not exist on type 'Small'. Did you mean 'cat'?",
            diagnostics[2].Message);
        Assert.Equal(
            "Property 'alpah' does not exist on type 'Small'. Did you mean 'alpha'?",
            diagnostics[3].Message);
        Assert.Equal(
            "Property 'prott' does not exist on type 'Derived'. Did you mean 'prot'?",
            diagnostics[8].Message);
    }

    [Fact]
    public void MissingPropertySpellingUsesGoUtf8CandidateLengthSemantics()
    {
        var longCandidate = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface U { ééééé: number }
            declare const u: U;
            u.ééééx;
            """));
        Assert.Equal((3, 3, 2339), (longCandidate.Line, longCandidate.Column, longCandidate.Code));
        Assert.Equal("Property 'ééééx' does not exist on type 'U'.", longCandidate.Message);

        var shortCandidate = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface V { éé: number }
            declare const v: V;
            v.ééx;
            """));
        Assert.Equal((3, 3, 2551), (shortCandidate.Line, shortCandidate.Column, shortCandidate.Code));
        Assert.Equal(
            "Property 'ééx' does not exist on type 'V'. Did you mean 'éé'?",
            shortCandidate.Message);

        var thornCandidate = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface T { þþþ: number }
            declare const t: T;
            t.þþþx;
            """));
        Assert.Equal((3, 3, 2551), (thornCandidate.Line, thornCandidate.Column, thornCandidate.Code));
        Assert.Equal(
            "Property 'þþþx' does not exist on type 'T'. Did you mean 'þþþ'?",
            thornCandidate.Message);

        var uppercaseLong = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface CaseLongFive { ÉÉÉÉÉ: number }
            declare const key: CaseLongFive;
            key.ÉÉÉÉx;
            """));
        Assert.Equal((3, 5, 2339), (uppercaseLong.Line, uppercaseLong.Column, uppercaseLong.Code));
        Assert.Equal(
            "Property 'ÉÉÉÉx' does not exist on type 'CaseLongFive'.",
            uppercaseLong.Message);
    }

    [Fact]
    public void MissingPropertySpellingHonorsDistanceLengthAndShortNameBoundaries()
    {
        var distancePositive = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Values { abcde: number; }
            declare const values: Values;
            values.abcye;
            """));
        Assert.Equal((3, 8, 2551), (distancePositive.Line, distancePositive.Column, distancePositive.Code));
        Assert.Equal(
            "Property 'abcye' does not exist on type 'Values'. Did you mean 'abcde'?",
            distancePositive.Message);

        var distanceNegative = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Values { abcde: number; }
            declare const values: Values;
            values.abcyz;
            """));
        Assert.Equal((3, 8, 2339), (distanceNegative.Line, distanceNegative.Column, distanceNegative.Code));
        Assert.Equal(
            "Property 'abcyz' does not exist on type 'Values'.",
            distanceNegative.Message);

        var lengthPositive = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Values { abcdefgh: number; }
            declare const values: Values;
            values.abcdef;
            """));
        Assert.Equal((3, 8, 2551), (lengthPositive.Line, lengthPositive.Column, lengthPositive.Code));
        Assert.Equal(
            "Property 'abcdef' does not exist on type 'Values'. Did you mean 'abcdefgh'?",
            lengthPositive.Message);

        var lengthNegative = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Values { abcdefghi: number; }
            declare const values: Values;
            values.abcdef;
            """));
        Assert.Equal((3, 8, 2339), (lengthNegative.Line, lengthNegative.Column, lengthNegative.Code));
        Assert.Equal(
            "Property 'abcdef' does not exist on type 'Values'.",
            lengthNegative.Message);

        var shortCaseOnly = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Values { ab: number; }
            declare const values: Values;
            values.AB;
            """));
        Assert.Equal((3, 8, 2551), (shortCaseOnly.Line, shortCaseOnly.Column, shortCaseOnly.Code));
        Assert.Equal(
            "Property 'AB' does not exist on type 'Values'. Did you mean 'ab'?",
            shortCaseOnly.Message);

        var shortNonCase = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Values { ab: number; }
            declare const values: Values;
            values.ac;
            """));
        Assert.Equal((3, 8, 2339), (shortNonCase.Line, shortNonCase.Column, shortNonCase.Code));
        Assert.Equal(
            "Property 'ac' does not exist on type 'Values'.",
            shortNonCase.Message);
    }

    [Fact]
    public void MissingPropertySpellingPreservesDeclarationOrderOnTies()
    {
        var forward = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Values { bazzz: number; barzz: number; }
            declare const values: Values;
            values.bauzz;
            """));
        Assert.Equal((3, 8, 2551), (forward.Line, forward.Column, forward.Code));
        Assert.Equal(
            "Property 'bauzz' does not exist on type 'Values'. Did you mean 'bazzz'?",
            forward.Message);

        var reversed = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Values { barzz: number; bazzz: number; }
            declare const values: Values;
            values.bauzz;
            """));
        Assert.Equal((3, 8, 2551), (reversed.Line, reversed.Column, reversed.Code));
        Assert.Equal(
            "Property 'bauzz' does not exist on type 'Values'. Did you mean 'barzz'?",
            reversed.Message);
    }

    [Fact]
    public void MissingPropertySpellingDoesNotLeakNonCommonStaticOrIndexCandidates()
    {
        var missingUnionMember = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Alpha { alpha: number; }
            interface Beta { beta: number; }
            declare const value: Alpha | Beta;
            value.alpah;
            """));
        Assert.Equal((4, 7, 2339), (missingUnionMember.Line, missingUnionMember.Column, missingUnionMember.Code));
        Assert.Equal(
            "Property 'alpah' does not exist on type 'Alpha | Beta'.\n  Property 'alpah' does not exist on type 'Alpha'.",
            missingUnionMember.Message);

        var staticAndInstance = TestCompiler.CompileDiagnosticsWithPositions("""
            class Values {
              static onlyStatic = 1;
              instanceOnly = 2;
            }
            declare const instance: Values;
            declare const ctor: typeof Values;
            instance.onlyStatc;
            ctor.instancOnl;
            """);
        Assert.Equal(
            [(7, 10, 2339), (8, 6, 2339)],
            staticAndInstance.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Property 'onlyStatc' does not exist on type 'Values'.",
            staticAndInstance[0].Message);
        Assert.Equal(
            "Property 'instancOnl' does not exist on type 'typeof Values'.",
            staticAndInstance[1].Message);

        var numberIndexOnly = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions("""
            interface Values { [key: number]: number; }
            declare const values: Values;
            values.alpah;
            """));
        Assert.Equal((3, 8, 2339), (numberIndexOnly.Line, numberIndexOnly.Column, numberIndexOnly.Code));
        Assert.Equal(
            "Property 'alpah' does not exist on type 'Values'.",
            numberIndexOnly.Message);
    }

    [Fact]
    public void MissingPropertySpellingFiltersShadowedProtectedMembersByAccessLocation()
    {
        var overrideShadowing = TestCompiler.CompileDiagnosticsWithPositions("""
            class Base {
              protected value = 1;
            }
            class Derived extends Base {
              protected value = 2;
              inside() {
                return this.vlue;
              }
            }
            declare const outside: Derived;
            outside.vlue;
            """);
        Assert.Equal(
            [(7, 17, 2551), (11, 9, 2339)],
            overrideShadowing.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Property 'vlue' does not exist on type 'Derived'. Did you mean 'value'?",
            overrideShadowing[0].Message);
        Assert.Equal(
            "Property 'vlue' does not exist on type 'Derived'.",
            overrideShadowing[1].Message);

        var receiverBoundary = TestCompiler.CompileDiagnosticsWithPositions("""
            class Base {
              protected prot = 1;
            }
            class Derived extends Base {
              fromBase(base: Base) {
                return base.prott;
              }
              fromDerived(derived: Derived) {
                return derived.prott;
              }
            }
            """);
        Assert.Equal(
            [(6, 17, 2339), (9, 20, 2551)],
            receiverBoundary.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Property 'prott' does not exist on type 'Base'.",
            receiverBoundary[0].Message);
        Assert.Equal(
            "Property 'prott' does not exist on type 'Derived'. Did you mean 'prot'?",
            receiverBoundary[1].Message);
    }
}


