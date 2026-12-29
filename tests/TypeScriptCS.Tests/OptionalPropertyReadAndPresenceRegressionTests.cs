using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Project;
using TypeScriptCS.Session;

namespace TypeScriptCS.Tests;

/// <summary>
/// Behavioral probes pinned to typescript-go addOptionalityEx / propertyRelatedTo:
/// optional property reads gain an implicit undefined only when strictNullChecks is
/// enabled, while optional-to-required presence remains a missing-property constraint
/// in both strict and non-strict modes.
/// </summary>
public sealed class OptionalPropertyReadAndPresenceRegressionTests
{
    [Fact]
    public void NonStrictOptionalReadsStayCallableAndPresenceStillFails()
    {
        const string source = """
            interface Action { next?: Function; }
            interface Required { next: Function; }
            declare const action: Action;
            declare const required: Required;
            action.next();
            action.next(1);
            const alias = action.next;
            alias();
            const { next } = action;
            next();
            action["next"]();
            type Indexed = Action["next"];
            declare const indexed: Indexed;
            indexed();
            type Queried = typeof action.next;
            declare const queried: Queried;
            queried();
            const requiredFromRequired: Required = required;
            const optionalFromRequired: Action = required;
            const optionalFromOptional: Action = action;
            const requiredFromOptional: Required = action;
            declare function acceptRequired(value: Required): void;
            acceptRequired(action);
            """;

        var nonStrictDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: false);
        Assert.Equal(
            [(21, 2322), (23, 2345)],
            nonStrictDiagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Type 'Action' is not assignable to type 'Required'.\n" +
            "  Property 'next' is optional in type 'Action' but required in type 'Required'.",
            nonStrictDiagnostics[0].Message);
        Assert.Equal(
            "Argument of type 'Action' is not assignable to parameter of type 'Required'.\n" +
            "  Property 'next' is optional in type 'Action' but required in type 'Required'.",
            nonStrictDiagnostics[1].Message);

        var strictDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        foreach (var line in new[] { 5, 6, 8, 10, 11, 14, 17 })
        {
            Assert.Contains(strictDiagnostics, diagnostic => diagnostic.Line == line);
        }

        Assert.Contains(
            strictDiagnostics,
            diagnostic => diagnostic.Line == 21 && diagnostic.Code == 2322);
        Assert.Contains(
            strictDiagnostics,
            diagnostic => diagnostic.Line == 23 && diagnostic.Code == 2345);
    }

    [Fact]
    public void StrictNullChecksOverridesStrictFlagForReadsAndPresence()
    {
        const string source = """
            interface Action { next?: Function; }
            interface Required { next: Function; }
            declare const action: Action;
            action.next();
            const required: Required = action;
            """;

        var explicitSncDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: false,
            strictNullChecks: true);
        Assert.Equal(
            [4, 5],
            explicitSncDiagnostics.Select(static diagnostic => diagnostic.Line).OrderBy(static line => line).ToArray());
        Assert.Contains(explicitSncDiagnostics, diagnostic => diagnostic.Line == 5 && diagnostic.Code == 2322 &&
            diagnostic.Message.Contains("Type 'Function | undefined' is not assignable to type 'Function'", StringComparison.Ordinal));

        var sncOffDiagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            strictNullChecks: false);
        var onlyPresence = Assert.Single(sncOffDiagnostics);
        Assert.Equal((5, 2322), (onlyPresence.Line, onlyPresence.Code));
        Assert.Equal(
            "Type 'Action' is not assignable to type 'Required'.\n" +
            "  Property 'next' is optional in type 'Action' but required in type 'Required'.",
            onlyPresence.Message);
    }

    [Fact]
    public void ExactOptionalReadsAndPresenceRemainStrict()
    {
        const string source = """
            interface Action { next?: Function; }
            interface Required { next: Function; }
            interface Explicit { next?: Function | undefined; }
            declare const action: Action;
            const read: Function = action.next;
            const required: Required = action;
            const wrongTarget: { next: number } = action;
            const explicitOk: Explicit = { next: undefined };
            const writable: Action = {};
            writable.next = 1;
            writable.next = null;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [(5, 2322), (6, 2322), (7, 2322), (10, 2322), (11, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Contains("Function | undefined", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Equal(
            "Type 'Action' is not assignable to type 'Required'.\n" +
            "  Property 'next' is optional in type 'Action' but required in type 'Required'.",
            diagnostics[1].Message);
        Assert.Contains("incompatible", diagnostics[2].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NonStrictOptionalPresenceAcrossShapes()
    {
        const string source = """
            interface Opt { next?: Function; }
            interface Req { next: Function; }
            interface OptMethod { run?(): void; }
            interface ReqMethod { run(): void; }
            interface OptStr { x?: string; }
            interface ReqNum { x: number; }
            declare const opt: Opt;
            declare const optMethod: OptMethod;
            declare const optStr: OptStr;
            declare const interMixed: Opt & Req;
            declare const interOptional: Opt & { tag: string };
            declare const mappedPartial: Partial<{ next: Function }>;
            declare const mappedRequired: Required<Opt>;
            const fromMapped: Req = mappedPartial;
            const fromMappedRequired: Req = mappedRequired;
            const fromSpread: Req = { ...opt };
            declare function acceptReq(value: Req): void;
            acceptReq({ ...opt });
            const fromMixedIntersection: Req = interMixed;
            const fromOptionalIntersection: Req = interOptional;
            const fromMethod: ReqMethod = optMethod;
            const fromWrongType: ReqNum = optStr;
            type Pattern = Opt extends { next: infer R } ? "present" : "none";
            declare const pattern: Pattern;
            const patternIsNone: "none" = pattern;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: false);
        Assert.Equal(
            [(14, 2322), (16, 2322), (18, 2345), (20, 2322), (21, 2322), (22, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        foreach (var index in new[] { 0, 1, 2, 3, 4 })
        {
            Assert.Contains(
                "is optional in type",
                diagnostics[index].Message,
                StringComparison.Ordinal);
            Assert.Contains(
                "but required in type",
                diagnostics[index].Message,
                StringComparison.Ordinal);
        }

        Assert.Contains(
            "Type 'string' is not assignable to type 'number'.",
            diagnostics[5].Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("is optional in type", diagnostics[5].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OptionalPropertyWritesKeepTypeAndMissingChecks()
    {
        const string source = """
            interface W { next?: Function; required: Function; }
            declare const w: W;
            w.next = () => {};
            w.next = undefined;
            w.next = 1;
            w.required = () => {};
            w.required = undefined;
            w.required = 1;
            const missing: W = { next: () => {} };
            const wrongProp: W = { required: () => {}, next: 1 };
            """;

        var nonStrict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: false);
        Assert.Equal(
            [(5, 2322), (8, 2322), (9, 2741), (10, 2322)],
            nonStrict.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());

        var strict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [(5, 2322), (7, 2322), (8, 2322), (9, 2741), (10, 2322)],
            strict.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());

        var exact = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [(4, 2412), (5, 2322), (7, 2322), (8, 2322), (9, 2741), (10, 2322)],
            exact.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Type 'undefined' is not assignable to type 'Function' with 'exactOptionalPropertyTypes: true'. " +
            "Consider adding 'undefined' to the type of the target.",
            exact[0].Message);
    }

    [Fact]
    public void ExactOptionalPropertyWritesUseDeclaredWriteType()
    {
        const string source = """
            interface W { next?: Function; explicit?: Function | undefined; required: Function; }
            interface MethodW { next?(): void; }
            type M = { [K in "next"]?: Function };
            type MExplicit = { [K in "next"]?: Function | undefined };
            type UnionMixed = { next?: Function } | { next: Function };
            type InterOptional = { next?: Function } & { next?: Function };
            declare const w: W;
            declare const mw: MethodW;
            declare const m: M;
            declare const mExplicit: MExplicit;
            declare const interOptional: InterOptional;
            declare const maybe: Function | undefined;
            declare const unionMixed: UnionMixed;
            w.next = undefined;
            w.next = maybe;
            w.next = void 0;
            w["next"] = undefined;
            w.explicit = undefined;
            w.required = undefined;
            mw.next = undefined;
            m.next = undefined;
            m["next"] = undefined;
            mExplicit.next = undefined;
            interOptional.next = undefined;
            unionMixed.next = undefined;
            w.next = () => {};
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [(14, 2412), (15, 2412), (16, 2412), (17, 2322), (19, 2322), (20, 2412),
             (21, 2412), (22, 2322), (24, 2412), (25, 2412)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Type 'Function | undefined' is not assignable to type 'Function' with 'exactOptionalPropertyTypes: true'. " +
            "Consider adding 'undefined' to the type of the target.\n" +
            "  Type 'undefined' is not assignable to type 'Function'.",
            diagnostics[1].Message);
        Assert.Equal(
            "Type 'undefined' is not assignable to type 'Function'.",
            diagnostics[3].Message);
        Assert.All(
            new[] { diagnostics[0], diagnostics[1], diagnostics[2], diagnostics[5], diagnostics[6], diagnostics[8], diagnostics[9] },
            static diagnostic => Assert.Contains("with 'exactOptionalPropertyTypes: true'", diagnostic.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void MappedOptionalReadsRespectStrictNullChecks()
    {
        const string source = """
            interface Action { next?: Function; }
            type M = { [K in "next"]?: Function };
            type MReq = { [K in "next"]: Function };
            type PartialAction = Partial<Action>;
            type PickAction = Pick<Action, "next">;
            type RequiredAction = Required<Action>;
            type Homomorphic<T> = { [K in keyof T]?: T[K] };
            type GenericMapped<K extends string> = { [K2 in K]?: Function };
            declare const m: M;
            declare const mReq: MReq;
            declare const pa: PartialAction;
            declare const pick: PickAction;
            declare const reqMapped: RequiredAction;
            declare const hom: Homomorphic<Action>;
            declare const gm: GenericMapped<"next">;
            m.next();
            mReq.next();
            pa.next();
            pick.next();
            reqMapped.next();
            hom.next();
            gm.next();
            const toReq: { next: Function } = m;
            const toReqFromRequired: { next: Function } = reqMapped;
            """;

        var nonStrict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: false);
        var presence = Assert.Single(nonStrict);
        Assert.Equal((23, 2322), (presence.Line, presence.Code));
        Assert.Equal(
            "Type 'M' is not assignable to type '{ next: Function; }'.\n" +
            "  Property 'next' is optional in type 'M' but required in type '{ next: Function; }'.",
            presence.Message);

        var strict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        var errorLines = strict.Select(static diagnostic => diagnostic.Line).Distinct().OrderBy(static line => line).ToArray();
        Assert.Equal([16, 18, 19, 21, 22, 23], errorLines);
        Assert.DoesNotContain(strict, diagnostic => diagnostic.Line is 17 or 20 or 24);
    }

    [Fact]
    public void JsxOptionalPropReadsAndSpreadPresence()
    {
        const string source = """
            export {};
            declare global {
              namespace JSX {
                interface Element {}
                interface IntrinsicElements {
                  div: { next?: Function };
                }
              }
            }
            interface Action { next?: Function; }
            interface RequiredAction { next: Function; }
            function OptComp(props: Action): JSX.Element {
              props.next();
              props.next?.();
              return <div />;
            }
            function ReqComp(props: RequiredAction): JSX.Element {
              return <div />;
            }
            declare const maybe: Action;
            const okOpt = <OptComp next={() => {}} />;
            const badOpt = <OptComp next={1} />;
            const missingReq = <ReqComp />;
            const spreadOptToReq = <ReqComp {...maybe} />;
            const spreadOptToOpt = <OptComp {...maybe} />;
            """;

        var nonStrict = CompileJsxDiagnostics(source, strict: false);
        Assert.Equal(
            [(22, 2322), (23, 2741), (24, 2322)],
            nonStrict.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Contains(
            "Property 'next' is optional in type '{ next?: Function; }' but required in type 'RequiredAction'.",
            nonStrict[2].Message,
            StringComparison.Ordinal);

        var strict = CompileJsxDiagnostics(source, strict: true);
        Assert.Equal(
            [13, 22, 23, 24],
            strict.Select(static diagnostic => diagnostic.Line).Distinct().OrderBy(static line => line).ToArray());
        Assert.DoesNotContain(strict, diagnostic => diagnostic.Line is 14 or 21 or 25);
    }

    [Fact]
    public void SetonlyAccessorSpreadUsesUndefinedReadTypeWhileDirectAccessUsesSetterType()
    {
        const string source = """
            const o1: { foo: number, bar: undefined } = { foo: 1, ... { set bar(_v: number) { } } };
            const o2: { foo: undefined } = { foo: 1, ... { set foo(_v: number) { } } };
            const setterOnly = { set bar(_v: number) { } };
            const directRead: number = setterOnly.bar;
            setterOnly.bar = 1;
            const spread = { ...setterOnly };
            const spreadRead: undefined = spread.bar;
            const spreadTarget: { bar: undefined } = spread;
            setterOnly.bar = "bad";
            spread.bar = undefined;
            spread.bar = 1;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true,
            noErrorTruncation: true);
        Assert.Equal(
            [(2, 34, 2783), (9, 1, 2322), (11, 1, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "'foo' is specified more than once, so this usage will be overwritten.",
            diagnostics[0].Message);
        Assert.Equal("Type 'string' is not assignable to type 'number'.", diagnostics[1].Message);
        Assert.Equal("Type '1' is not assignable to type 'undefined'.", diagnostics[2].Message);
    }

    [Fact]
    public void SetonlyAccessorIntersectionSpreadMergesPropertiesBeforeNormalization()
    {
        const string source = """
            interface ReadNumber { get x(): number; }
            interface WriteNumber { set x(v: number); }
            declare const readWrite: ReadNumber & WriteNumber;
            const readWriteSpread = { ...readWrite };
            const rwNumber: number = readWriteSpread.x;
            declare const writeRead: WriteNumber & ReadNumber;
            const writeReadSpread = { ...writeRead };
            const wrNumber: number = writeReadSpread.x;

            interface SetterOnlyNumber { set y(v: number); }
            interface SetterOnlyString { set y(v: string); }
            interface DataNumber { y: number; }
            declare const setterPair: SetterOnlyNumber & SetterOnlyString;
            const setterPairSpread = { ...setterPair };
            const pairUndefined: undefined = setterPairSpread.y;
            declare const setterData: SetterOnlyNumber & DataNumber;
            const setterDataSpread = { ...setterData };
            const dataNumber: number = setterDataSpread.y;

            interface GetterOnly { get z(): number; }
            declare const getterSetter: GetterOnly & { set z(v: number); };
            const getterSetterSpread = { ...getterSetter };
            const gsNumber: number = getterSetterSpread.z;

            interface PairSetterFirst { set p(v: number); get p(): number; }
            declare const pairSetterFirst: PairSetterFirst;
            const pairSetterFirstSpread = { ...pairSetterFirst };
            const psfNumber: number = pairSetterFirstSpread.p;

            const pairBad: number = setterPairSpread.y;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true);
        Assert.Equal(
            [(30, 7, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal("Type 'undefined' is not assignable to type 'number'.", diagnostics[0].Message);
    }

    [Fact]
    public void SetonlyAccessorIntersectionSpreadInSimpleReturnInferenceUsesMergedGetterType()
    {
        const string source = """
            interface ReadNumber { get x(): number; }
            interface WriteNumber { set x(v: number); }
            declare const both: ReadNumber & WriteNumber;

            class Holder {
              value = { ...both };
            }
            const holder = new Holder();
            const fromField: number = holder.value.x;

            function make() {
              return { ...both };
            }
            const made = make();
            const fromReturn: number = made.x;
            const badField: string = holder.value.x;
            const badReturn: string = made.x;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true);
        Assert.Equal(
            [(16, 7, 2322), (17, 7, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal("Type 'number' is not assignable to type 'string'.", diagnostics[0].Message);
        Assert.Equal("Type 'number' is not assignable to type 'string'.", diagnostics[1].Message);
    }

    [Fact]
    public void IntersectionSpreadOrdersMergedPropertiesByFirstDeclaration()
    {
        const string source = """
            interface A { a: string; shared: number; }
            interface B { b: boolean; shared: string; }
            declare const ab: A & B;
            const abSpread = { ...ab };
            const abTarget: { z: number } = abSpread;

            declare const ba: B & A;
            const baSpread = { ...ba };
            const baTarget: { z: number } = baSpread;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true,
            noErrorTruncation: true);
        Assert.Equal(
            [(5, 7, 2741), (9, 7, 2741)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Property 'z' is missing in type '{ a: string; shared: never; b: boolean; }' but required in type '{ z: number; }'.",
            diagnostics[0].Message);
        Assert.Equal(
            "Property 'z' is missing in type '{ a: string; b: boolean; shared: never; }' but required in type '{ z: number; }'.",
            diagnostics[1].Message);
    }

    [Fact]
    public void OptionalUnionIntersectionSpreadWithArrayKeepsConcreteObjectProperties()
    {
        const string source = """
            declare const v: ({ a: number } & number[]) | undefined;
            const s = { ...v };
            const ok: number | undefined = s.a;
            const bad: { q: 0 } = s;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true,
            noErrorTruncation: true);
        Assert.Equal(
            [(4, 7, 2741)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Property 'q' is missing in type '{ a?: number | undefined; }' but required in type '{ q: 0; }'.",
            diagnostics[0].Message);
    }

    [Fact]
    public void OptionalUnionIntersectionSpreadWithTypeParameterKeepsConcreteObjectProperties()
    {
        const string source = """
            function f<T extends object>(v: ({ a: number } & T) | undefined) {
              const s = { ...v };
              const ok: number | undefined = s.a;
              const bad: { q: 0 } = s;
            }
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true,
            noErrorTruncation: true);
        Assert.Equal(
            [(4, 9, 2741)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Property 'q' is missing in type '{ a?: number | undefined; }' but required in type '{ q: 0; }'.",
            diagnostics[0].Message);
    }

    [Fact]
    public void UnionBranchIntersectionSpreadWithArrayKeepsConcreteObjectProperties()
    {
        const string source = """
            declare const v: ({ a: number } & number[]) | { b: string };
            const s = { ...v };
            const ok: { a: number } | { b: string } = s;
            const bad: { q: 0 } = s;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true,
            noErrorTruncation: true);
        Assert.Equal(
            [(4, 7, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.StartsWith(
            "Type '{ b: string; } | { a: number; }' is not assignable to type '{ q: 0; }'.",
            diagnostics[0].Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void IntersectionSpreadOrdersObjectLiteralPropertiesByFirstDeclaration()
    {
        const string source = """
            const x = { z: 1, a: 2 };
            const y = { m: 3 };
            declare const both: typeof x & typeof y;
            const s = { ...both };
            const bad: { q: 0 } = s;

            function make() {
              return { ...both };
            }
            const badReturn: { q: 0 } = make();
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true,
            noErrorTruncation: true);
        Assert.Equal(
            [(5, 7, 2741), (10, 7, 2741)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Property 'q' is missing in type '{ z: number; a: number; m: number; }' but required in type '{ q: 0; }'.",
            diagnostics[0].Message);
        Assert.Equal(
            "Property 'q' is missing in type '{ z: number; a: number; m: number; }' but required in type '{ q: 0; }'.",
            diagnostics[1].Message);
    }

    [Fact]
    public void IntersectionSpreadPreservesFirstDeclarationOrderAcrossNestedSpreads()
    {
        const string source = """
            const x = { z: 1, a: 2 };
            const y = { m: 3 };
            declare const both: typeof x & typeof y;
            const first = { ...both };
            declare const second: typeof first & { q: boolean };
            const s = { ...second };
            const bad: { w: 0 } = s;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true,
            noErrorTruncation: true);
        Assert.Equal(
            [(7, 7, 2741)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Property 'w' is missing in type '{ z: number; a: number; m: number; q: boolean; }' but required in type '{ w: 0; }'.",
            diagnostics[0].Message);
    }

    [Fact]
    public void IntersectionSpreadOrdersOptionalMergedPropertyByLeftDeclaration()
    {
        const string source = """
            declare const a: { x?: number; y: number };
            declare const b: { x?: string; z: string };
            const s = { ...a, ...b };
            declare const both: typeof s & { w: boolean };
            const t = { ...both };
            const bad: { k: 0 } = t;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true,
            noErrorTruncation: true);
        Assert.Equal(
            [(6, 7, 2741)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Property 'k' is missing in type '{ x?: string | number | undefined; y: number; z: string; w: boolean; }' but required in type '{ k: 0; }'.",
            diagnostics[0].Message);
    }

    [Fact]
    public void IntersectionSpreadOrdersSetterFirstPropertiesByFirstDeclaration()
    {
        const string source = """
            interface A {
              set p(v: number);
              q: string;
              get p(): number;
            }
            interface B {
              m: boolean;
            }
            declare const both: A & B;
            const s = { ...both };
            const badInterface: { z: 0 } = s;

            const x = { set p(v: number) { }, q: "s", get p(): number { return 1; } };
            const y = { m: true };
            declare const literals: typeof x & typeof y;
            const literalSpread = { ...literals };
            const badLiteral: { z: 0 } = literalSpread;

            function make() {
              return { ...literals };
            }
            const badReturn: { z: 0 } = make();
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true,
            noErrorTruncation: true);
        Assert.Equal(
            [(11, 7, 2741), (17, 7, 2741), (22, 7, 2741)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.All(
            diagnostics,
            diagnostic => Assert.Equal(
                "Property 'z' is missing in type '{ p: number; q: string; m: boolean; }' but required in type '{ z: 0; }'.",
                diagnostic.Message));
    }

    [Fact]
    public void IntersectionSpreadOrdersInheritedSetterFirstPropertiesByFirstDeclaration()
    {
        const string source = """
            interface Base {
              set p(v: number);
              q: string;
              get p(): number;
            }
            interface Derived extends Base {}
            interface Grandchild extends Derived {}
            declare const both: Grandchild & { m: boolean };
            const s = { ...both };
            const bad: { z: 0 } = s;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "esnext",
            strict: true,
            noErrorTruncation: true);
        Assert.Equal(
            [(10, 7, 2741)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Equal(
            "Property 'z' is missing in type '{ p: number; q: string; m: boolean; }' but required in type '{ z: 0; }'.",
            diagnostics[0].Message);
    }

    [Fact]
    public void IntersectionSpreadOrdersExplicitFilesByConfigOrderWhileKeepingProjectSourceOrder()
    {
        const string configWithBFirst = """
            {
              "compilerOptions": {
                "target": "esnext",
                "strict": true,
                "noEmit": true,
                "noErrorTruncation": true
              },
              "files": ["b.ts", "a.d.ts"]
            }
            """;
        const string configWithAFirst = """
            {
              "compilerOptions": {
                "target": "esnext",
                "strict": true,
                "noEmit": true,
                "noErrorTruncation": true
              },
              "files": ["a.d.ts", "b.ts"]
            }
            """;
        const string declaration = """
            interface A {
              a: string;
            }
            """;
        const string consumer = """
            interface B {
              b: number;
            }
            declare const both: B & A;
            const s = { ...both };
            const bad: { z: 0 } = s;
            """;

        var bFirst = CompileMultiFileProject(
            ("tsconfig.json", configWithBFirst),
            ("a.d.ts", declaration),
            ("b.ts", consumer));
        Assert.Equal(
            ["a.d.ts", "b.ts"],
            bFirst.Project.SourceFiles.Select(static path => Path.GetFileName(path)).ToArray());
        AssertSingleTs2741(
            bFirst,
            "b.ts",
            6,
            7,
            "Property 'z' is missing in type '{ b: number; a: string; }' but required in type '{ z: 0; }'.");

        var aFirst = CompileMultiFileProject(
            ("tsconfig.json", configWithAFirst),
            ("a.d.ts", declaration),
            ("b.ts", consumer));
        Assert.Equal(
            ["a.d.ts", "b.ts"],
            aFirst.Project.SourceFiles.Select(static path => Path.GetFileName(path)).ToArray());
        AssertSingleTs2741(
            aFirst,
            "b.ts",
            6,
            7,
            "Property 'z' is missing in type '{ a: string; b: number; }' but required in type '{ z: 0; }'.");
    }

    [Fact]
    public void IntersectionSpreadOrdersModuleDependenciesBeforeImporters()
    {
        const string configWithAppFirst = """
            {
              "compilerOptions": {
                "target": "esnext",
                "module": "esnext",
                "strict": true,
                "noEmit": true,
                "noErrorTruncation": true
              },
              "files": ["app.ts", "zeta.ts"]
            }
            """;
        const string configWithZetaFirst = """
            {
              "compilerOptions": {
                "target": "esnext",
                "module": "esnext",
                "strict": true,
                "noEmit": true,
                "noErrorTruncation": true
              },
              "files": ["zeta.ts", "app.ts"]
            }
            """;
        const string dependency = """
            export interface Zeta {
              zeta: string;
            }
            """;
        const string consumer = """
            import type { Zeta } from "./zeta";
            interface App {
              app: number;
            }
            declare const both: App & Zeta;
            const s = { ...both };
            const bad: { missing: 0 } = s;
            """;

        foreach (var config in new[] { configWithAppFirst, configWithZetaFirst })
        {
            var result = CompileMultiFileProject(
                ("tsconfig.json", config),
                ("app.ts", consumer),
                ("zeta.ts", dependency));
            Assert.Equal(
                ["app.ts", "zeta.ts"],
                result.Project.SourceFiles.Select(static path => Path.GetFileName(path)).ToArray());
            AssertSingleTs2741(
                result,
                "app.ts",
                7,
                7,
                "Property 'missing' is missing in type '{ zeta: string; app: number; }' but required in type '{ missing: 0; }'.");
        }
    }

    [Fact]
    public void IntersectionSpreadOrdersTransitiveDependenciesBeforeImporters()
    {
        const string config = """
            {
              "compilerOptions": {
                "target": "esnext",
                "module": "esnext",
                "strict": true,
                "noEmit": true,
                "noErrorTruncation": true
              },
              "files": ["a-entry.ts", "m-middle.ts", "z-leaf.ts"]
            }
            """;

        var result = CompileMultiFileProject(
            ("tsconfig.json", config),
            ("a-entry.ts", """
                import type { Middle } from "./m-middle";
                interface Entry {
                  entry: boolean;
                }
                declare const both: Entry & Middle;
                const s = { ...both };
                const bad: { missing: 0 } = s;
                """),
            ("m-middle.ts", """
                import type { Leaf } from "./z-leaf";
                export interface Middle extends Leaf {
                  middle: number;
                }
                """),
            ("z-leaf.ts", """
                export interface Leaf {
                  leaf: string;
                }
                """));
        Assert.Equal(
            ["a-entry.ts", "m-middle.ts", "z-leaf.ts"],
            result.Project.SourceFiles.Select(static path => Path.GetFileName(path)).ToArray());
        AssertSingleTs2741(
            result,
            "a-entry.ts",
            7,
            7,
            "Property 'missing' is missing in type '{ leaf: string; middle: number; entry: boolean; }' but required in type '{ missing: 0; }'.");
    }

    [Fact]
    public void IntersectionSpreadOrdersReferencePathDependencyBeforeReferencingFile()
    {
        const string config = """
            {
              "compilerOptions": {
                "target": "esnext",
                "strict": true,
                "noEmit": true,
                "noErrorTruncation": true
              },
              "files": ["b.ts", "a.d.ts"]
            }
            """;

        var result = CompileMultiFileProject(
            ("tsconfig.json", config),
            ("a.d.ts", """
                interface A {
                  a: string;
                }
                """),
            ("b.ts", """
                /// <reference path="./a.d.ts" />
                interface B {
                  b: number;
                }
                declare const both: B & A;
                const s = { ...both };
                const bad: { missing: 0 } = s;
                """));
        Assert.Equal(
            ["a.d.ts", "b.ts"],
            result.Project.SourceFiles.Select(static path => Path.GetFileName(path)).ToArray());
        AssertSingleTs2741(
            result,
            "b.ts",
            7,
            7,
            "Property 'missing' is missing in type '{ a: string; b: number; }' but required in type '{ missing: 0; }'.");
    }

    [Fact]
    public void IntersectionSpreadOrdersExplicitFilesBeforeGlobMatches()
    {
        const string config = """
            {
              "compilerOptions": {
                "target": "esnext",
                "strict": true,
                "noEmit": true,
                "noErrorTruncation": true
              },
              "files": ["z-explicit.ts"],
              "include": ["glob/**/*.d.ts"]
            }
            """;

        var result = CompileMultiFileProject(
            ("tsconfig.json", config),
            ("glob/a.d.ts", """
                interface A {
                  alpha: string;
                }
                """),
            ("glob/m.d.ts", """
                interface M {
                  mike: number;
                }
                """),
            ("z-explicit.ts", """
                interface Z {
                  zed: string;
                }
                declare const both: Z & A & M;
                const s = { ...both };
                const bad: { missing: 0 } = s;
                """));
        Assert.Equal(
            ["a.d.ts", "m.d.ts", "z-explicit.ts"],
            result.Project.SourceFiles.Select(static path => Path.GetFileName(path)).ToArray());
        AssertSingleTs2741(
            result,
            "z-explicit.ts",
            6,
            7,
            "Property 'missing' is missing in type '{ zed: string; alpha: string; mike: number; }' but required in type '{ missing: 0; }'.");
    }

    [Fact]
    public void IntersectionSpreadOrdersGlobMatchesInOrdinalRootOrder()
    {
        const string config = """
            {
              "compilerOptions": {
                "target": "esnext",
                "strict": true,
                "noEmit": true,
                "noErrorTruncation": true
              },
              "include": ["src/**/*"]
            }
            """;

        var result = CompileMultiFileProject(
            ("tsconfig.json", config),
            ("src/a-consumer.ts", """
                interface Local {
                  local: boolean;
                }
                declare const both: Local & M & Z;
                const s = { ...both };
                const bad: { missing: 0 } = s;
                """),
            ("src/m.d.ts", """
                interface M {
                  mike: number;
                }
                """),
            ("src/z.d.ts", """
                interface Z {
                  zed: string;
                }
                """));
        Assert.Equal(
            ["a-consumer.ts", "m.d.ts", "z.d.ts"],
            result.Project.SourceFiles.Select(static path => Path.GetFileName(path)).ToArray());
        AssertSingleTs2741(
            result,
            "a-consumer.ts",
            6,
            7,
            "Property 'missing' is missing in type '{ local: boolean; mike: number; zed: string; }' but required in type '{ missing: 0; }'.");
    }

    [Fact]
    public void IntersectionSpreadKeepsLegacyCrossFileTs2304WithoutExpandingDiagnostics()
    {
        const string config = """
            {
              "compilerOptions": {
                "target": "esnext",
                "strict": true,
                "noEmit": true,
                "noErrorTruncation": true
              },
              "files": ["b.ts", "a.ts"]
            }
            """;

        var result = CompileMultiFileProject(
            ("tsconfig.json", config),
            ("a.ts", """
                interface A {
                  a: string;
                }
                """),
            ("b.ts", """
                interface B {
                  b: number;
                }
                declare const both: B & A;
                const s = { ...both };
                const bad: { z: 0 } = s;
                """));
        Assert.Equal(
            ["a.ts", "b.ts"],
            result.Project.SourceFiles.Select(static path => Path.GetFileName(path)).ToArray());
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal((2304, "Cannot find name 'A'."), (diagnostic.Code, diagnostic.Message));
        Assert.Equal("b.ts", Path.GetFileName(diagnostic.FilePath));
        var file = result.Files.Single(candidate => candidate.Source.FilePath == diagnostic.FilePath);
        var position = file.Source.GetLinePosition(diagnostic.Span.Start);
        Assert.Equal((4, 25), (position.Line + 1, position.Character + 1));
    }

    [Fact]
    public void ProjectSnapshotPreservesExplicitFileDiagnosticOrder()
    {
        var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), """
                {
                  "compilerOptions": {
                    "target": "esnext",
                    "strict": true,
                    "noEmit": true,
                    "noErrorTruncation": true
                  },
                  "files": ["b.ts", "a.d.ts"]
                }
                """);
            File.WriteAllText(Path.Combine(directory, "a.d.ts"), "interface A { a: string; }\n");
            File.WriteAllText(Path.Combine(directory, "b.ts"), """
                interface B {
                  b: number;
                }
                declare const both: B & A;
                const s = { ...both };
                const bad: { z: 0 } = s;
                """);

            using var snapshot = ProjectSnapshot.Create(directory);
            var result = snapshot.CompileSnapshot(emit: false);
            Assert.Equal(
                ["a.d.ts", "b.ts"],
                snapshot.Project.SourceFiles.Select(static path => Path.GetFileName(path)).ToArray());
            AssertSingleTs2741(
                result,
                "b.ts",
                6,
                7,
                "Property 'z' is missing in type '{ b: number; a: string; }' but required in type '{ z: 0; }'.");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void AssertSingleTs2741(
        CompilationResult result,
        string fileName,
        int line,
        int column,
        string message)
    {
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(2741, diagnostic.Code);
        Assert.Equal(message, diagnostic.Message);
        Assert.Equal(fileName, Path.GetFileName(diagnostic.FilePath));
        var file = result.Files.Single(candidate => candidate.Source.FilePath == diagnostic.FilePath);
        var position = file.Source.GetLinePosition(diagnostic.Span.Start);
        Assert.Equal((line, column), (position.Line + 1, position.Character + 1));
    }

    private static CompilationResult CompileMultiFileProject(params (string Path, string Content)[] files)
    {
        var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            foreach (var (path, content) in files)
            {
                var fullPath = Path.Combine(directory, path);
                var parent = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }

                File.WriteAllText(fullPath, content);
            }

            return Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static (int Line, int Column, int Code, string Message)[] CompileJsxDiagnostics(
        string source,
        bool strict,
        bool exactOptionalPropertyTypes = false)
    {
        var compilerOptions = new Dictionary<string, object?>
        {
            ["target"] = "es2022",
            ["noEmit"] = true,
            ["skipLibCheck"] = true,
            ["jsx"] = "preserve",
            ["strict"] = strict,
        };
        if (exactOptionalPropertyTypes)
        {
            compilerOptions["exactOptionalPropertyTypes"] = true;
        }

        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = compilerOptions,
            ["files"] = new[] { "index.tsx" },
        });
        var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            File.WriteAllText(Path.Combine(directory, "index.tsx"), source);
            var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
            return result.Diagnostics
                .OrderBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Code)
                .Select(diagnostic =>
                {
                    var file = result.Files.First(candidate => candidate.Source.FilePath == diagnostic.FilePath);
                    var position = file.Source.GetLinePosition(diagnostic.Span.Start);
                    return (position.Line + 1, position.Character + 1, diagnostic.Code, diagnostic.Message);
                })
                .ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
