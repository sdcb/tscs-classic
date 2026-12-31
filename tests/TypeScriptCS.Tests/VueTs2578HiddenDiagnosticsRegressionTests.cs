namespace TypeScriptCS.Tests;

public sealed class VueTs2578HiddenDiagnosticsRegressionTests
{
    private const string Ts7015Message =
        "Element implicitly has an 'any' type because index expression is not of type 'number'.";

    private const string Ts2774Message =
        "This condition will always return true since this function is always defined. Did you mean to call it instead?";

    [Fact]
    public void ElementAccessRestoresImplicitAnyDiagnosticsHiddenByVueDirectives()
    {
        const string source = """
            interface AppContext {
              mixins: unknown[]
            }
            interface AppConfig {
              optionMergeStrategies: object
            }
            interface Ref<T> {
              value: T
            }
            declare const array: unknown[]
            declare const method: 'push' | 'notAnArrayMethod'
            declare const context: AppContext
            declare const config: AppConfig
            declare const key: string
            declare const ref: Ref<any>
            array[method]
            context[key]
            config[key]
            ref[Symbol.iterator]
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [
                (16, 7, 7015, Ts7015Message),
                (17, 1, 7053,
                    "Element implicitly has an 'any' type because expression of type 'string' can't be used to index type 'AppContext'.\n" +
                    "  No index signature with a parameter of type 'string' was found on type 'AppContext'."),
                (18, 1, 7053,
                    "Element implicitly has an 'any' type because expression of type 'string' can't be used to index type 'AppConfig'.\n" +
                    "  No index signature with a parameter of type 'string' was found on type 'AppConfig'."),
                (19, 1, 7053,
                    "Element implicitly has an 'any' type because expression of type 'unique symbol' can't be used to index type 'Ref<any>'.\n" +
                    "  Property '[SymbolConstructor.iterator]' does not exist on type 'Ref<any>'."),
            ],
            diagnostics);
    }

    [Fact]
    public void ElementAccessWriteTargetsRestoreBothSidesOfVueCompatAssignments()
    {
        const string source = """
            interface AppContext { mixins: unknown[] }
            interface AppConfig { optionMergeStrategies: object }
            declare const context: AppContext
            declare const otherContext: AppContext
            declare const config: AppConfig
            declare const key: string
            declare const value: unknown
            context[key] = Object.create(otherContext[key])
            config[key] = value
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        const string contextMessage =
            "Element implicitly has an 'any' type because expression of type 'string' can't be used to index type 'AppContext'.\n" +
            "  No index signature with a parameter of type 'string' was found on type 'AppContext'.";
        const string configMessage =
            "Element implicitly has an 'any' type because expression of type 'string' can't be used to index type 'AppConfig'.\n" +
            "  No index signature with a parameter of type 'string' was found on type 'AppConfig'.";
        Assert.Equal(
            [
                (8, 1, 7053, contextMessage),
                (8, 30, 7053, contextMessage),
                (9, 1, 7053, configMessage),
            ],
            diagnostics);
    }

    [Fact]
    public void AnyPropertyAssignmentPreservesUnionForObjectAssignConstraintCheck()
    {
        const string source = """
            type Compat = Partial<Record<'a' | 'b', boolean | 'suppress-warning'>> & {
              MODE?: 2 | 3
            }
            interface Options {
              compatConfig?: Compat
            }
            declare const extend: typeof Object.assign
            declare const options: Options
            declare const source: Compat | undefined
            if (source) {
              options.compatConfig = Object.create({} as Compat)
              extend(options.compatConfig, source)
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [
                (12, 10, 2769,
                    "No overload matches this call.\n" +
                    "  The last overload gave the following error.\n" +
                    "    Argument of type 'Compat | undefined' is not assignable to parameter of type 'object'.\n" +
                    "      Type 'undefined' is not assignable to type 'object'."),
            ],
            diagnostics);
    }

    [Fact]
    public void EmptyObjectConstraintRejectsNullishInferenceDirectlyAndAfterAnyVariableAssignment()
    {
        const string source = """
            type Compat = Partial<Record<'a' | 'b', boolean | 'suppress-warning'>> & { MODE?: 2 | 3 }
            declare const extend: typeof Object.assign
            declare const source: Compat | undefined
            declare const direct: Compat | undefined
            let first: Compat | undefined
            if (source) {
              extend(direct, source)
              first = Object.create({} as Compat)
              extend(first, source)
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        const string message =
            "No overload matches this call.\n" +
            "  The last overload gave the following error.\n" +
            "    Argument of type 'Compat | undefined' is not assignable to parameter of type 'object'.\n" +
            "      Type 'undefined' is not assignable to type 'object'.";
        Assert.Equal(
            [
                (7, 10, 2769, message),
                (9, 10, 2769, message),
            ],
            diagnostics);
    }

    [Fact]
    public void CallableTruthinessReportsOnlyWhenTrueBranchDoesNotUseTheTestedFunction()
    {
        const string source = """
            const bad = console.info ? 'info' : 'log'
            function run(fn: () => void) {
              if (fn) fn()
              if (fn) console.log('branch')
              const used = console.info ? console.info('ok') : null
              void used
            }
            void bad
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [
                (1, 13, 2774, Ts2774Message),
                (4, 7, 2774, Ts2774Message),
            ],
            diagnostics);
    }

    [Fact]
    public void TypeAssertionPropertyConditionsAreExemptFromTs2774()
    {
        const string source = """
            interface HasF { f: () => void }
            declare const x: unknown
            declare const known: HasF
            if ((x as HasF).f) {}
            if ((x as HasF).f ? 1 : 2) {}
            if ((<HasF>x).f) {}
            if ((known satisfies HasF).f) {}
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal([(7, 5, 2774, Ts2774Message)], diagnostics);
    }

    [Fact]
    public void TypeQueryReferencesCountAsThenBranchUsesForTs2774()
    {
        const string source = """
            declare const f: () => void
            declare const callable: (() => void) & { nested: { g: () => void } }
            if (f) {
              type Direct = typeof f
              let direct: Direct | undefined
              void direct
            }
            if (f) {
              const derived = (): typeof f => () => {}
              void derived
            }
            if (f) {
              const nested = () => {
                type Inner = (typeof f) | null
                let value: Inner | undefined
                void value
              }
              void nested
            }
            if (f) {
              function nestedFunction(): typeof f {
                return (() => undefined) as never
              }
              void nestedFunction
            }
            if (callable) {
              type QualifiedRoot = typeof callable.nested
              let value: QualifiedRoot | undefined
              void value
            }
            const derivedConditional = f ? ((): typeof f => () => {}) : null
            void derivedConditional
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void TypeQueryPropertiesAndShadowedBindingsDoNotSuppressTs2774()
    {
        const string source = """
            declare const f: () => void
            declare const holder: { f: () => void }
            if (holder.f) {
              type Property = typeof holder.f
              let value: Property | undefined
              void value
            }
            if (f) {
              const shadow = () => {
                const f = (): void => {}
                type Local = typeof f
                let value: Local | undefined
                void value
                return f
              }
              void shadow
            }
            if (f) {
              const parameter = (f: () => void) => {
                type Param = typeof f
                let value: Param | undefined
                void value
                return f
              }
              void parameter
            }
            if (f) {
              void 0
            } else {
              type FalseBranch = typeof f
              let value: FalseBranch | undefined
              void value
            }
            if (f) {
              void 0
            }
            function later(): typeof f {
              return f
            }
            void later
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [
                (3, 5, 2774, Ts2774Message),
                (8, 5, 2774, Ts2774Message),
                (18, 5, 2774, Ts2774Message),
                (27, 5, 2774, Ts2774Message),
                (34, 5, 2774, Ts2774Message),
            ],
            diagnostics);
    }

    [Fact]
    public void LazyTypeQueriesInUnusedAliasesAndUncalledFunctionsSuppressTs2774()
    {
        const string source = """
            declare const f: () => void
            if (f) {
              type UnusedAlias = typeof f
            }
            if (f) {
              const arrow = () => {
                type InArrow = typeof f
              }
              void arrow
            }
            if (f) {
              function inner() {
                type InFunction = typeof f
              }
              void inner
            }
            if (f) {
              type UsedAlias = typeof f
              let value: UsedAlias | undefined
              void value
            }
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void LazyTypeQueriesInShadowedScopesDoNotSuppressTs2774()
    {
        const string source = """
            declare const f: () => void
            declare const g: () => void

            if (g) {
              type OtherSymbol = typeof f
            }

            if (f) {
              {
                const f = (): void => {}
                type ShadowedBlock = typeof f
              }
            }

            if (f) {
              const shadowParameter = (f: () => void) => {
                type ShadowedParameter = typeof f
              }
              void shadowParameter
            }

            if (f) {
              function shadowFunction(f: () => void) {
                type ShadowedFunction = typeof f
              }
              void shadowFunction
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [
                (4, 5, 2774, Ts2774Message),
                (8, 5, 2774, Ts2774Message),
                (15, 5, 2774, Ts2774Message),
                (22, 5, 2774, Ts2774Message),
            ],
            diagnostics);
    }

    [Fact]
    public void LazyTypeQueriesInBlockInterfacesAndSwitchAliasesUseSymbolIdentity()
    {
        const string source = """
            declare const f: () => void
            if (f) {
              switch (0) {
                case 0:
                  type UnusedSwitch = typeof f
                  break
              }
            }
            if (f) {
              interface UnusedInterface { value: typeof f }
            }
            declare const g: () => void
            if (g) {
              switch (0) {
                case 0:
                  type OtherSymbol = typeof f
                  break
              }
              interface OtherInterface { value: typeof f }
            }
            if (f) {
              const f = (): void => {}
              interface ShadowedInterface { value: typeof f }
            }
            if (f) {
              switch (0) {
                case 0:
                  const f = (): void => {}
                  type ShadowedSwitch = typeof f
                  break
              }
            }
            if (f) {
              switch (true) {
                case true:
                  type UnusedTrueSwitch = typeof f
                  break
              }
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [
                (13, 5, 2774, Ts2774Message),
                (21, 5, 2774, Ts2774Message),
                (25, 5, 2774, Ts2774Message),
            ],
            diagnostics);
    }

    [Fact]
    public void CallableTruthinessUsesSymbolReferencesInsteadOfSourceText()
    {
        const string source = """
            declare const f: () => void
            declare const a: { f: () => void }
            declare const b: { f: () => void }
            declare function getA(): { f: () => void }
            declare const box: { a: { f: () => void } }

            if (f) {
              \u0066()
            }

            if (\u0066) {
              f()
            }

            if (f) {
              // f intentionally unused
            }

            if (a.f) {
              // .f intentionally unused
            }

            if (a.f) {
              b.f()
            }

            if (a.f) {
              a.f()
            }

            if (getA().f) {
              getA().f()
            }

            if (box.a.f) {
              box.a.f()
            }

            if (f) {
              {
                const f = () => {}
                f()
              }
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [
                (15, 5, 2774, Ts2774Message),
                (19, 5, 2774, Ts2774Message),
                (23, 5, 2774, Ts2774Message),
                (39, 5, 2774, Ts2774Message),
            ],
            diagnostics);
    }

    [Fact]
    public void EscapedReferencesAndAssignmentTargetsCountAsTrueBranchUses()
    {
        const string escapedProperty = """
            declare const a: { f: () => void }
            if (a.f) {
              a.\u0066()
            }
            if (a.\u0066) {
              a.f()
            }
            """;
        Assert.Empty(TestCompiler.CompileDiagnostics(escapedProperty, strict: true));

        const string assignmentAndShorthand = """
            declare let f: () => void
            declare const obj: { f: () => void }
            if (f) {
              f = () => {}
            }
            if (obj.f) {
              obj.f = () => {}
            }
            if (f) {
              const { f: alias } = { f }
              void alias
            }
            """;
        Assert.Equal(
            [(9, 5, 2774, Ts2774Message)],
            TestCompiler.CompileDiagnosticsWithPositions(assignmentAndShorthand, strict: true));
    }

    [Fact]
    public void CallableTruthinessUsesOnlyTrueBranchAndPreservesReceiverShape()
    {
        const string source = """
            declare const a: { f: () => void }
            declare const b: { f: () => void }
            const x = a.f ? a.f() : 0
            const y = a.f ? b.f() : 0
            const z = a.f ? 0 : a.f()
            const p = a.f ? (a).f() : 0
            const q = a.f ? a['f']() : 0
            void x
            void y
            void z
            void p
            void q
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [
                (4, 11, 2774, Ts2774Message),
                (5, 11, 2774, Ts2774Message),
                (5, 23, 2349, "This expression is not callable.\n  Type 'never' has no call signatures."),
                (6, 11, 2774, Ts2774Message),
                (7, 11, 2774, Ts2774Message),
            ],
            diagnostics);
    }

    [Fact]
    public void BrandedNumberArrayIndexesUseTheApplicableNumericSignature()
    {
        const string source = """
            declare const values: unknown[]
            declare const readonlyValues: readonly unknown[]
            type NumericId = number & { readonly __brand: 'id' }
            type StringId = string & { readonly __brand: 'id' }
            declare const numericId: NumericId
            declare const stringId: StringId
            values[numericId]
            readonlyValues[numericId]
            values[stringId]
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal([(9, 8, 7015, Ts7015Message)], diagnostics);
    }

    [Fact]
    public void LateBoundComputedClassMembersDoNotReportSpuriousTs7053()
    {
        const string source = """
            const literalKey = 'foo' as const
            const unionKey = Math.random() > 0.5 ? 'a' : 'b'
            declare var suffix: string
            const templateKey = `data-${suffix}` as const
            const stringKey: string = Math.random() > 0.5 ? 'x' : 'y'
            const numericKey: 1 | 2 = Math.random() > 0.5 ? 1 : 2
            const symbolKey: symbol = Symbol()
            class Box {
              [literalKey]() { return 1 }
              static [literalKey] = 2;
              [unionKey]() { return 2 }
              static [unionKey] = 3;
              [templateKey]?() { return 3 }
              [stringKey]() { return 4 }
              [numericKey]() { return 5 }
              static [numericKey] = 6;
              [symbolKey]() { return 7 }
            }
            declare const box: Box
            Box[literalKey]
            Box['foo']
            box[literalKey]
            box['foo']
            Box[unionKey]
            Box['anything']
            box[unionKey]
            box['anything']
            box[templateKey]
            box['data-x']
            box[stringKey]
            box['anything']
            Box[1]
            Box['1']
            box[1]
            box['1']
            declare const someSymbol: symbol
            box[someSymbol]
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void ComputedClassMemberFallbackKeepsMissingKeyAndNumericIndexErrors()
    {
        const string source = """
            const literalKey = 'foo' as const
            class Box {
              [literalKey]() { return 1 }
              static [literalKey] = 2
            }
            Box['bar']
            new Box()['bar']
            const numericKey: 1 | 2 = Math.random() > 0.5 ? 1 : 2
            class NumBox {
              [numericKey]() { return 1 }
              static [numericKey] = 2
            }
            NumBox['x']
            const getKey = () => 'baz' as const
            class CallKey {
              [getKey()]() { return 1 }
            }
            CallKey['baz']
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [
                (6, 1, 7053,
                    "Element implicitly has an 'any' type because expression of type '\"bar\"' can't be used to index type 'typeof Box'.\n" +
                    "  Property 'bar' does not exist on type 'typeof Box'."),
                (7, 1, 7053,
                    "Element implicitly has an 'any' type because expression of type '\"bar\"' can't be used to index type 'Box'.\n" +
                    "  Property 'bar' does not exist on type 'Box'."),
                (13, 8, 7015, Ts7015Message),
                (18, 1, 7053,
                    "Element implicitly has an 'any' type because expression of type '\"baz\"' can't be used to index type 'typeof CallKey'.\n" +
                    "  Property 'baz' does not exist on type 'typeof CallKey'."),
            ],
            diagnostics);
    }

    [Fact]
    public void LateBoundComputedClassMembersInheritButStaticLateIndexDoesNot()
    {
        const string source = """
            declare const key: string;
            class Base { [key]() { return 1 } }
            class Derived extends Base {}
            new Derived()['anything'];

            class StaticBase { static [key] = 1 }
            class StaticDerived extends StaticBase {}
            StaticDerived['anything'];

            const literal = 'foo' as const
            class LiteralBase { [literal]() { return 1 } }
            class LiteralDerived extends LiteralBase {}
            new LiteralDerived()['foo'];
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal(
            [
                (8, 1, 7053,
                    "Element implicitly has an 'any' type because expression of type '\"anything\"' can't be used to index type 'typeof StaticDerived'.\n" +
                    "  Property 'anything' does not exist on type 'typeof StaticDerived'."),
            ],
            diagnostics);
    }

    [Fact]
    public void NumericComputedClassNamesUseCanonicalPropertyNames()
    {
        const string source = """
            const exponent = 1e3 as const
            const hex = 0x3e8 as const
            const underscore = 1_000 as const
            class ExponentBox { [exponent]() { return 1 } static [exponent] = 2 }
            class HexBox { [hex]() { return 1 } static [hex] = 2 }
            class UnderscoreBox { [underscore]() { return 1 } static [underscore] = 2 }
            new ExponentBox()[1000]
            ExponentBox[1000]
            new HexBox()[1000]
            HexBox[1000]
            new UnderscoreBox()[1000]
            UnderscoreBox[1000]
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }

    [Fact]
    public void ValidIndexAndTruthinessAndAssignPatternsRemainDiagnosticFree()
    {
        const string source = """
            enum Mode { A, B }
            interface Dict { [key: string]: unknown }
            interface Numeric { [index: number]: number }
            interface AnyProp { value: any; optional?: string }
            type Compat = Partial<Record<'a' | 'b', boolean | 'suppress-warning'>> & { MODE?: 2 | 3 }
            declare const extend: typeof Object.assign
            declare const dict: Dict
            declare const numeric: Numeric
            declare const anyProp: AnyProp
            declare const record: Record<Mode, string>
            declare const array: unknown[]
            declare const callback: () => void
            declare const compat: Compat
            declare const source: Compat | undefined
            const fromDict = dict['x']
            dict['x'] = fromDict
            numeric[0]
            numeric['0']
            anyProp['value']
            anyProp['optional']
            record[Mode.A]
            array[Symbol.iterator]
            if (callback) callback()
            if (console.info) console.info('ok')
            const label = console.info ? console.info('ok') : null
            void label
            if (source) extend(compat, source)
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, strict: true));
    }
}
