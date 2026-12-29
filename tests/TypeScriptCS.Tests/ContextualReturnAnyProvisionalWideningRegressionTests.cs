using System.Collections.Concurrent;

namespace TypeScriptCS.Tests;

public sealed class ContextualReturnAnyProvisionalWideningRegressionTests
{
    private const string UseStatePreamble = """
        type UpdateStateFunction<T> = (newState: T | ((currentState: T) => T)) => void;
        type UseStateType = {
          <T>(initialState: T | (() => T)): [T, UpdateStateFunction<T>];
          <T = undefined>(): [T | undefined, UpdateStateFunction<T | undefined>];
        };
        declare const useState: UseStateType;
        """;

    private const string SimpleTwoBindingUpdaterSource = UseStatePreamble + """

        const [, setCount] = useState(0);
        setCount((count) => count + 1);
        """;

    private const string WrongReturnSource = """
        type UpdateStateFunction<T> = (newState: T | ((currentState: T) => T)) => void;
        type UseStateType = {
          <T>(initialState: T | (() => T)): [T, UpdateStateFunction<T>];
          <T = undefined>(): [T | undefined, UpdateStateFunction<T | undefined>];
        };
        declare const useState: UseStateType;const [, setCount] = useState(0);
        setCount((count) => count.toString());
        """;

    private const string WrongDirectSource = """
        type UpdateStateFunction<T> = (newState: T | ((currentState: T) => T)) => void;
        type UseStateType = {
          <T>(initialState: T | (() => T)): [T, UpdateStateFunction<T>];
          <T = undefined>(): [T | undefined, UpdateStateFunction<T | undefined>];
        };
        declare const useState: UseStateType;const [, setCount] = useState(0);
        setCount("x");
        """;

    private const string ExplicitLiteralInvalidSource = """
        type UpdateStateFunction<T> = (newState: T | ((currentState: T) => T)) => void;
        type UseStateType = {
          <T>(initialState: T | (() => T)): [T, UpdateStateFunction<T>];
          <T = undefined>(): [T | undefined, UpdateStateFunction<T | undefined>];
        };
        declare const useState: UseStateType;const [, setCount] = useState<0>(0);
        setCount((value) => value + 1);
        """;

    private const string NonFreshLiteralSource = """
        type UpdateStateFunction<T> = (newState: T | ((currentState: T) => T)) => void;
        type UseStateType = {
          <T>(initialState: T | (() => T)): [T, UpdateStateFunction<T>];
          <T = undefined>(): [T | undefined, UpdateStateFunction<T | undefined>];
        };
        declare const useState: UseStateType;declare const zero: 0;
        const [, setCount] = useState(zero);
        setCount((value) => value + 1);
        """;

    private const string AsConstSource = """
        type UpdateStateFunction<T> = (newState: T | ((currentState: T) => T)) => void;
        type UseStateType = {
          <T>(initialState: T | (() => T)): [T, UpdateStateFunction<T>];
          <T = undefined>(): [T | undefined, UpdateStateFunction<T | undefined>];
        };
        declare const useState: UseStateType;const [, setCount] = useState(0 as const);
        setCount((value) => value + 1);
        """;

    private const string NegativeExplicitInitSource = """
        type UpdateStateFunction<T> = (newState: T | ((currentState: T) => T)) => void;
        type UseStateType = {
          <T>(initialState: T | (() => T)): [T, UpdateStateFunction<T>];
          <T = undefined>(): [T | undefined, UpdateStateFunction<T | undefined>];
        };
        declare const useState: UseStateType;const [, setCount] = useState<number>("x");
        setCount(1);
        """;

    private const string ConstraintNumberSource = """
        declare function useState<T extends number>(
          initialState: T | (() => T)
        ): [T, (next: T | ((current: T) => T)) => void];
        const [count, setCount] = useState(0);
        let next = count;
        next = 1;
        setCount((value) => value + 1);
        void next;
        """;

    private const string NegativeLiteralConstraintSource = """
        declare function lit<T extends 0 | 1>(value: T): T;
        const n = lit(0);
        const one: 1 = n;
        void one;
        """;

    // T at the top level of the signature return type must retain the fresh literal
    // unless inference is fixed. The tuple-return control requires actual widening.
    // The second `probe` parameter's conditional type depends on T, so the positive
    // call checks preservation/widening even though the results are assigned to `any`;
    // TopLevelReturnAndFixedProbeControlSource supplies flipped negative controls.
    private const string TopLevelReturnAndFixedControlSource = """
        declare function id<T>(x: T, probe: T extends 0 ? 0 : 1): T;
        declare function box<T>(x: T, probe: T extends 0 ? 1 : 0): [T];
        declare function keep<T>(x: T, callback: (value: T) => void): T;
        const preserved: any = id(0, 0);
        const widened: any = box(0, 0);
        const callbackFixed: any = keep(0, (value) => { value = 1; });
        void [preserved, widened, callbackFixed];
        """;

    // Flipped probe controls verify that TopLevelReturnAndFixedControlSource is not
    // vacuous despite the `any` annotations: id preserves 0, box widens T to number,
    // and keep fixes T to number during callback inference.
    private const string TopLevelReturnAndFixedProbeControlSource = """
        declare function idFlip<T>(x: T, probe: T extends 0 ? 1 : 0): T;
        declare function boxFlip<T>(x: T, probe: T extends 0 ? 0 : 1): [T];
        declare function keep<T>(x: T, callback: (value: T) => void): T;
        const preserved: any = idFlip(0, 0);
        const widened: any = boxFlip(0, 0);
        const callbackFixed: any = keep(0, (value) => { const z: 0 = value; void z; });
        void [preserved, widened, callbackFixed];
        """;

    // Binding-pattern contexts contain non-inferrable any in object properties or
    // index signatures. They are fixed and must widen, while an explicit closed
    // literal object context must remain literal.
    private const string BindingObjectAnyProvisionalControlSource = """
        declare function pass<T>(x: T | (() => T)): T;
        declare function pairPass<T>(x: T | (() => T)): [T, (next: T) => void];
        const { nested } = pass({ nested: { value: 0 } });
        nested.value = 1;
        const [{ nested: item }, set] = pairPass({ nested: { value: 0 } });
        item.value = 1;
        set({ nested: { value: 2 } });
        const { ...rest } = pass({ nested: { value: 0 } });
        rest.nested.value = 1;
        const closedBox: { nested: { value: 0 } } = pass({ nested: { value: 0 } });
        void closedBox;
        """;

    private const string ConstrainedTupleZeroSource = """
        declare function useState<T extends number>(
          initialState: T
        ): [T, (next: T) => void];
        const pair = useState(0);
        const asZero: 0 = pair[0];
        pair[1](1);
        void asZero;
        """;

    private const string ConstraintUnknownExactSource = """
        type Exact<A, B> = [A] extends [B] ? ([B] extends [A] ? true : false) : false;declare function f<T extends unknown>(value: T): T;
        const n = f(0);
        const isNumber: Exact<typeof n, number> = true;
        void isNumber;
        """;

    private const string CallbackFirstInvalidSource = """
        declare function make<T>(cb: (value: T) => number, initial: T): [T];
        const [state] = make(value => value.toUpperCase(), 0);
        state.toFixed();
        """;

    private const string CallbackFirstValidSource = """
        declare function make<T>(cb: (value: T) => number, initial: T): [T];
        const [state] = make(value => value.toFixed().length, 0);
        state.toFixed();
        """;

    private const string CallbackSecondParamInvalidSource = """
        declare function make<T>(cb: (tag: string, value: T) => number, initial: T): [T];
        const [state] = make((tag, value) => value.toUpperCase().length, 0);
        state.toFixed();
        """;

    private const string CallbackSecondParamValidSource = """
        declare function make<T>(cb: (tag: string, value: T) => number, initial: T): [T];
        const [state] = make((tag, value) => value.toFixed().length, 0);
        state.toFixed();
        """;

    private const string LiteralFirstInvalidSource = """
        declare function makeLiteralFirst<T>(initial: T, cb: (value: T) => number): [T];
        const [state] = makeLiteralFirst(0, value => value.toUpperCase());
        state.toFixed();
        """;

    private const string LiteralFirstValidSource = """
        declare function makeLiteralFirst<T>(initial: T, cb: (value: T) => number): [T];
        const [state] = makeLiteralFirst(0, value => value.toFixed().length);
        state.toFixed();
        """;

    private const string CallbackFirstNonDestructuredSource = """
        declare function make<T>(cb: (value: T) => number, initial: T): [T];
        const result = make(value => value.toUpperCase(), 0);
        result[0].toFixed();
        """;

    private const string ObjectCallbackFirstInvalidSource = """
        declare function make<T>(spec: { cb: (value: T) => number }, initial: T): [T];
        const [state] = make({ cb: value => value.toUpperCase().length }, 0);
        state.toFixed();
        """;

    private const string ObjectCallbackFirstValidSource = """
        declare function make<T>(spec: { cb: (value: T) => number }, initial: T): [T];
        const [state] = make({ cb: value => value.toFixed().length }, 0);
        state.toFixed();
        """;

    private const string ArrayCallbackFirstInvalidSource = """
        declare function make<T>(fns: [(value: T) => number], initial: T): [T];
        const [state] = make([value => value.toUpperCase().length], 0);
        state.toFixed();
        """;

    private const string ArrayCallbackFirstValidSource = """
        declare function make<T>(fns: [(value: T) => number], initial: T): [T];
        const [state] = make([value => value.toFixed().length], 0);
        state.toFixed();
        """;

    private const string NestedCallCallbackFirstInvalidSource = """
        declare function wrap<T>(f: (value: T) => number): (value: T) => number;
        declare function make<T>(cb: (value: T) => number, initial: T): [T];
        const [state] = make(wrap(value => value.toUpperCase().length), 0);
        state.toFixed();
        """;

    private const string NestedCallCallbackFirstValidSource = """
        declare function wrap<T>(f: (value: T) => number): (value: T) => number;
        declare function make<T>(cb: (value: T) => number, initial: T): [T];
        const [state] = make(wrap(value => value.toFixed().length), 0);
        state.toFixed();
        """;

    // Provenance: pinned typescript-go internal/checker/checker.go isContextSensitive
    // does not recurse into CallExpression, and only generic functions returning a
    // function are deferred by CheckModeSkipGenericFunctions.
    private const string NestedNonGenericCallLiteralSource = """
        declare function make<T>(f: () => T, initial: T): [T, (next: T) => void];
        declare function get(cb: (x: string) => number): () => string;
        declare const literal: "abc";
        const [state, setState] = make(get(x => x.length), literal);
        void [state, setState];
        """;

    private const string NestedNonGenericCallNumberMismatchSource = """
        declare function make<T>(f: () => T, initial: T): [T];
        declare function get(cb: (x: string) => number): () => string;
        const [state] = make(get(x => x.length), 0);
        void state;
        """;

    // Exact review counterexample: the inner wrap call is a generic function returning
    // a function, but it sits inside the arguments of the single-signature non-generic
    // call get, whose arguments Go checks with CheckModeNormal.
    private const string NestedNonGenericWrapLiteralSource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function get(f: (x: string) => number): () => string;
        declare function make<T>(f: () => T, initial: T): [T, (next: T) => void];
        declare const literal: "abc";
        const [state, setState] = make(get(wrap(x => x.length)), literal);
        void [state, setState];
        """;

    private const string NestedNonGenericWrapNumberSource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function get(f: (x: string) => number): () => string;
        declare function make<T>(f: () => T, initial: T): [T, (next: T) => void];
        const [state, setState] = make(get(wrap(x => x.length)), 0);
        void [state, setState];
        """;

    private const string NestedOrdinaryMultiLayerLiteralSource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function get(f: (x: string) => number): () => string;
        declare function ordinary(f: () => string): () => string;
        declare function make<T>(f: () => T, initial: T): [T, (next: T) => void];
        declare const literal: "abc";
        const [state, setState] = make(ordinary(get(wrap(x => x.length))), literal);
        void [state, setState];
        """;

    private const string DeepAlternatingCallLiteralSource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function get(f: (x: string) => number): () => string;
        declare function ordinary(f: () => string): () => string;
        declare function id<U extends () => string>(value: U): U;
        declare function make<T>(f: () => T, initial: T): [T, (next: T) => void];
        declare const literal: "abc";
        const [state, setState] = make(id(id(ordinary(get(wrap(x => x.length))))), literal);
        void [state, setState];
        """;

    private const string NestedNonGenericNonNullLiteralSource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function get(f: (x: string) => number): () => string;
        declare function make<T>(f: () => T, initial: T): [T, (next: T) => void];
        declare const literal: "abc";
        const [state, setState] = make(get(wrap(x => x.length))!, literal);
        void [state, setState];
        """;

    private const string PropertyBoundaryOrdinaryWrapNumberSource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function ordinary(f: (x: string) => number): (x: string) => number;
        declare function box<F>(value: F): { value: F };
        declare function make<T>(cb: (x: T) => number, initial: T): [T];
        const [state] = make(box(ordinary(wrap(x => x.toUpperCase().length))).value, 0);
        void state;
        """;

    private const string ElementBoundaryOrdinaryWrapNumberSource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function ordinary(f: (x: string) => number): (x: string) => number;
        declare function pack<F>(value: F): [F];
        declare function make<T>(cb: (x: T) => number, initial: T): [T];
        const [state] = make(pack(ordinary(wrap(x => x.toUpperCase().length)))[0], 0);
        void state;
        """;

    private const string ObjectDirectWrapPropagationSource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function make<T>(spec: { cb: (x: T) => number }, initial: T): [T];
        const [state] = make({ cb: wrap(x => x.toFixed().length) }, 0);
        void state;
        """;

    private const string ObjectOrdinaryWrapBoundarySource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function ordinary(f: (x: string) => number): (x: string) => number;
        declare function make<T>(spec: { cb: (x: T) => number }, initial: T): [T];
        const [state] = make({ cb: ordinary(wrap(x => x.toUpperCase().length)) }, 0);
        void state;
        """;

    private const string ArrayDirectWrapPropagationSource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function make<T>(fns: [(x: T) => number], initial: T): [T];
        const [state] = make([wrap(x => x.toFixed().length)], 0);
        void state;
        """;

    private const string ArrayOrdinaryWrapBoundarySource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function ordinary(f: (x: string) => number): (x: string) => number;
        declare function make<T>(fns: [(x: T) => number], initial: T): [T];
        const [state] = make([ordinary(wrap(x => x.toUpperCase().length))], 0);
        void state;
        """;

    private const string ConditionalDirectWrapPropagationSource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function make<T>(cb: (x: T) => number, initial: T): [T];
        declare const flag: boolean;
        const [state] = make(flag ? wrap(x => x.toFixed().length) : wrap(x => x.toFixed().length), 0);
        void state;
        """;

    private const string ConditionalOrdinaryWrapBoundarySource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function ordinary(f: (x: string) => number): (x: string) => number;
        declare function make<T>(cb: (x: T) => number, initial: T): [T];
        declare const flag: boolean;
        const [state] = make(flag ? ordinary(wrap(x => x.toUpperCase().length)) : ordinary(wrap(x => x.toUpperCase().length)), 0);
        void state;
        """;

    private const string BinaryDirectWrapPropagationSource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function make<T>(cb: (x: T) => number, initial: T): [T];
        declare const maybe: ((x: number) => number) | undefined;
        const [state] = make(maybe ?? wrap(x => x.toFixed().length), 0);
        void state;
        """;

    private const string BinaryOrdinaryWrapBoundarySource = """
        declare function wrap<T>(f: (x: T) => number): (x: T) => number;
        declare function ordinary(f: (x: string) => number): (x: string) => number;
        declare function make<T>(cb: (x: T) => number, initial: T): [T];
        declare const maybe: ((x: string) => number) | undefined;
        const [state] = make(maybe ?? ordinary(wrap(x => x.toUpperCase().length)), 0);
        void state;
        """;

    private const string BindingPatternNestedReentryValidSource = """
        type UpdateStateFunction<T> = (newState: T | ((currentState: T) => T)) => void;
        type UseStateType = {
          <T>(initialState: T | (() => T)): [T, UpdateStateFunction<T>];
          <T = undefined>(): [T | undefined, UpdateStateFunction<T | undefined>];
        };
        declare const useState: UseStateType;
        const [outer, setOuter] = useState(
          (() => {
            const [inner, setInner] = useState(0);
            setInner((value) => value + 1);
            return 0;
          })()
        );
        setOuter((value) => value + 1);
        void outer;
        """;

    private const string BindingPatternNestedReentryInvalidSource = """
        type UpdateStateFunction<T> = (newState: T | ((currentState: T) => T)) => void;
        type UseStateType = {
          <T>(initialState: T | (() => T)): [T, UpdateStateFunction<T>];
          <T = undefined>(): [T | undefined, UpdateStateFunction<T | undefined>];
        };
        declare const useState: UseStateType;
        const [outer, setOuter] = useState(
          (() => {
            const [inner, setInner] = useState(0);
            setInner((value) => value.toUpperCase());
            return 0;
          })()
        );
        setOuter((value) => value.toUpperCase());
        void outer;
        """;

    // Provenance: pinned typescript-go internal/checker/inference.go
    // hasPrimitiveConstraint and checker.go getDefaultConstraintOfConditionalType.
    private const string ConditionalDefaultConstraintSource = """
        declare function f<U extends string, T extends (U extends string ? number : string)>(u: U, x: T): [U, T];
        const pair = f("x", 0);
        let next = pair[1];
        next = 1;
        """;

    private const string ConditionalDefaultAnyBranchSource = """
        declare function f<U extends string, T extends (U extends string ? any : string)>(u: U, x: T): [U, T];
        const pair = f("x", 0);
        const zero: 0 = pair[1];
        let next = pair[1];
        next = 1;
        void zero;
        """;

    private const string ConditionalDefaultMutableInitializerSource = """
        declare function f<U extends string, T extends (U extends string ? number : string)>(u: U, x: T): [U, T];
        let initial = 0;
        const pair = f("x", initial);
        let next = pair[1];
        next = 1;
        """;

    private const string ConditionalDefaultInferBranchSource = """
        declare function f<U extends string, T extends (U extends infer X ? number : string)>(u: U, x: T): [U, T];
        const pair = f("x", 0);
        let next = pair[1];
        next = 1;
        """;

    private const string ConditionalInferDependentLiteralSource = """
        declare function f<U extends string, T extends (U extends infer X ? X : number)>(u: U, x: T): [U, T];
        const pair = f("x", "x");
        let next = pair[1];
        next = "y";
        """;

    private const string ArrowReturnBeforeLiteralControlSource = """
        declare function f<T>(cb: () => T, initial: T): [T];
        const [state] = f(() => "x", 0);
        void state;
        """;

    private const string NegativeLiteralFirstInvalidSource = """
        declare function make<T>(cb: (value: T) => number, initial: T): [T];
        const [state] = make(value => value.toUpperCase().length, -1);
        state.toFixed();
        """;

    private const string NegativeLiteralFirstValidSource = """
        declare function make<T>(cb: (value: T) => number, initial: T): [T];
        const [state] = make(value => value.toFixed().length, -1);
        state.toFixed();
        """;

    private const string NewExpressionFirstInvalidSource = """
        class Box { value = 0; }
        declare function make<T>(cb: (value: T) => number, initial: T): [T];
        const [state] = make(value => value.value.toUpperCase().length, new Box());
        state.value.toFixed();
        """;

    private const string NewExpressionFirstValidSource = """
        class Box { value = 0; }
        declare function make<T>(cb: (value: T) => number, initial: T): [T];
        const [state] = make(value => value.value.toFixed().length, new Box());
        state.value.toFixed();
        """;

    private const string DeepBindingAny16Source = """
        declare function pass<T>(x: T | (() => T)): T;
        const { a: { b: { c: { d: { e: { f: { g: { h: { i: { j: { k: { l: { m: { n: { o: { p: nested } } } } } } } } } } } } } } } } = pass({ a: { b: { c: { d: { e: { f: { g: { h: { i: { j: { k: { l: { m: { n: { o: { p: { value: 0 } } } } } } } } } } } } } } } } });
        nested.value = 1;
        """;

    private const string DeepBindingAny17Source = """
        declare function pass<T>(x: T | (() => T)): T;
        const { a: { b: { c: { d: { e: { f: { g: { h: { i: { j: { k: { l: { m: { n: { o: { p: { q: nested } } } } } } } } } } } } } } } } } = pass({ a: { b: { c: { d: { e: { f: { g: { h: { i: { j: { k: { l: { m: { n: { o: { p: { q: { value: 0 } } } } } } } } } } } } } } } } } });
        nested.value = 1;
        """;

    private static readonly (int Line, int Column, int Code, string Message) WrongReturnDiagnostic = (
        7,
        10,
        2345,
        "Argument of type '(count: number) => string' is not assignable to parameter of type 'number | ((currentState: number) => number)'.\n" +
        "  Type '(count: number) => string' is not assignable to type '(currentState: number) => number'.\n" +
        "    Type 'string' is not assignable to type 'number'.");

    private static readonly (int Line, int Column, int Code, string Message) WrongDirectDiagnostic = (
        7,
        10,
        2345,
        "Argument of type 'string' is not assignable to parameter of type 'number | ((currentState: number) => number)'.");

    private static readonly (int Line, int Column, int Code, string Message) ExplicitZeroUpdaterDiagnostic = (
        7,
        10,
        2345,
        "Argument of type '(value: 0) => number' is not assignable to parameter of type '0 | ((currentState: 0) => 0)'.\n" +
        "  Type '(value: 0) => number' is not assignable to type '(currentState: 0) => 0'.\n" +
        "    Type 'number' is not assignable to type '0'.");

    [Fact]
    public void TwoBindingUseStateWidensPrimitiveLiteralsForStateSetterAndUpdater()
    {
        const string source = """
            type Exact<A, B> = [A] extends [B] ? ([B] extends [A] ? true : false) : false;
            type UpdateStateFunction<T> = (newState: T | ((currentState: T) => T)) => void;
            type UseStateType = {
              <T>(initialState: T | (() => T)): [T, UpdateStateFunction<T>];
              <T = undefined>(): [T | undefined, UpdateStateFunction<T | undefined>];
            };
            declare const useState: UseStateType;
            const [n0, setN0] = useState(0);
            const [n1, setN1] = useState(1);
            const [s0, setS0] = useState("x");
            const [b0, setB0] = useState(true);
            const c0: Exact<typeof n0, number> = true;
            const c1: Exact<typeof n1, number> = true;
            const cs: Exact<typeof s0, string> = true;
            const cb: Exact<typeof b0, boolean> = true;
            setN0(2);
            setN1(3);
            setS0("y");
            setB0(false);
            setN0((value) => value + 1);
            setN1((value) => value + 1);
            setS0((value) => value + "!");
            setB0((value) => !value);
            void [c0, c1, cs, cb];
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void SimpleTupleReturnDistinguishesOneBindingTwoBindingsAndUnpackedControl()
    {
        const string source = """
            type Exact<A, B> = [A] extends [B] ? ([B] extends [A] ? true : false) : false;
            declare function useState<T>(initialState: T): [T, (next: T) => void];
            const [only] = useState(0);
            const onlyIsNumber: Exact<typeof only, number> = true;
            const [value, setValue] = useState(0);
            const valueIsNumber: Exact<typeof value, number> = true;
            const pair = useState(0);
            const pairIsNumber: Exact<typeof pair[0], number> = true;
            let next = value;
            next = 1;
            setValue(1);
            pair[1](1);
            void [onlyIsNumber, valueIsNumber, pairIsNumber, next];
            """;

        Assert.Empty(CompileCheck(source));
        Assert.Empty(CompileCheck(TopLevelReturnAndFixedControlSource));
        Assert.Equal(
            [
                (4, 34, 2345, "Argument of type '0' is not assignable to parameter of type '1'."),
                (5, 33, 2345, "Argument of type '0' is not assignable to parameter of type '1'."),
                (6, 55, 2322, "Type 'number' is not assignable to type '0'."),
            ],
            CompileCheck(TopLevelReturnAndFixedProbeControlSource));
    }

    [Fact]
    public void UnpackedUnionReturnSupportsPrimitiveSetterAndUpdaterControls()
    {
        const string source = """
            declare function useState<T>(
              initialState: T | (() => T)
            ): [T, (next: T | ((current: T) => T)) => void];
            const p0 = useState(0);
            const p1 = useState(1);
            const ps = useState("x");
            const pb = useState(true);
            p0[1](1);
            p0[1]((v) => v + 1);
            p1[1](2);
            p1[1]((v) => v + 1);
            ps[1]("y");
            ps[1]((v) => v + "!");
            pb[1](false);
            pb[1]((v) => !v);
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void ExplicitTypeAndCallbackControlsPreserveDeclaredContexts()
    {
        const string source = UseStatePreamble + """

            const [count, setCount] = useState<number>(0);
            let next = count;
            next = 1;
            setCount((value) => value + 1);
            const [flag, setFlag] = useState<0 | 1>(0);
            setFlag((value) => (value === 0 ? 1 : 0));
            const [, setLiteral] = useState<0>(0);
            setLiteral((value) => value);
            const [fromCallback, setFromCallback] = useState(() => 0);
            let callbackNext = fromCallback;
            callbackNext = 1;
            setFromCallback((value) => value + 1);
            const [, setNoParam] = useState(0);
            setNoParam(() => 0);
            void [next, callbackNext];
            """;

        Assert.Empty(CompileCheck(source));
    }

    [Fact]
    public void FreshObjectAndArrayStatesWidenToTheirEventualPrimitiveMembers()
    {
        const string source = """
            type Exact<A, B> = [A] extends [B] ? ([B] extends [A] ? true : false) : false;
            type UpdateStateFunction<T> = (newState: T | ((currentState: T) => T)) => void;
            type UseStateType = {
              <T>(initialState: T | (() => T)): [T, UpdateStateFunction<T>];
              <T = undefined>(): [T | undefined, UpdateStateFunction<T | undefined>];
            };
            declare const useState: UseStateType;
            const [state, setState] = useState({ count: 0 });
            setState((value) => ({ count: value.count + 1 }));
            const isWidened: Exact<typeof state, { count: number }> = true;
            const [items, setItems] = useState([0]);
            setItems((value) => [...value, 1]);
            const isArrayWidened: Exact<typeof items, number[]> = true;
            void [isWidened, isArrayWidened];
            """;

        Assert.Empty(CompileCheck(source));
        Assert.Empty(CompileCheck(BindingObjectAnyProvisionalControlSource));
    }

    [Fact]
    public void InvalidUpdaterAndDirectSetterReportOracleDiagnosticsAfterWidening()
    {
        Assert.Equal([WrongReturnDiagnostic], CompileCheck(WrongReturnSource));
        Assert.Equal([WrongDirectDiagnostic], CompileCheck(WrongDirectSource));
    }

    [Fact]
    public void LiteralPreservationControlsReportLiteralDiagnostics()
    {
        Assert.Equal([ExplicitZeroUpdaterDiagnostic], CompileCheck(ExplicitLiteralInvalidSource));

        var nonFresh = Assert.Single(CompileCheck(NonFreshLiteralSource));
        Assert.Equal((8, 10, 2345, ExplicitZeroUpdaterDiagnostic.Message), nonFresh);

        Assert.Equal([ExplicitZeroUpdaterDiagnostic], CompileCheck(AsConstSource));
        Assert.Equal(
            (6, 76, 2345, "Argument of type 'string' is not assignable to parameter of type 'number | (() => number)'."),
            Assert.Single(CompileCheck(NegativeExplicitInitSource)));
    }

    [Fact]
    public void ConstraintControlsKeepOracleLiteralErrorsAndRetainTheUpdaterFailure()
    {
        Assert.Equal(
            [
                (6, 1, 2322, "Type '1' is not assignable to type '0'."),
                (7, 10, 2345,
                    "Argument of type '(value: 0) => number' is not assignable to parameter of type '0 | ((current: 0) => 0)'.\n" +
                    "  Type '(value: 0) => number' is not assignable to type '(current: 0) => 0'.\n" +
                    "    Type 'number' is not assignable to type '0'."),
            ],
            CompileCheck(ConstraintNumberSource));

        Assert.Equal(
            [(3, 7, 2322, "Type '0' is not assignable to type '1'.")],
            CompileCheck(NegativeLiteralConstraintSource));
        Assert.Equal(
            [(6, 9, 2345, "Argument of type '1' is not assignable to parameter of type '0'.")],
            CompileCheck(ConstrainedTupleZeroSource));
        Assert.Equal(
            [(3, 7, 2322, "Type 'true' is not assignable to type 'false'.")],
            CompileCheck(ConstraintUnknownExactSource));
    }

    [Fact]
    public void PrimitiveConditionalDefaultConstraintRegularizesLiterals()
    {
        Assert.Equal(
            [(4, 1, 2322, "Type '1' is not assignable to type '0'.")],
            CompileCheck(ConditionalDefaultConstraintSource));
        Assert.Equal(
            [(5, 1, 2322, "Type '1' is not assignable to type '0'.")],
            CompileCheck(ConditionalDefaultAnyBranchSource));
        Assert.Empty(CompileCheck(ConditionalDefaultMutableInitializerSource));
        Assert.Equal(
            [(4, 1, 2322, "Type '1' is not assignable to type '0'.")],
            CompileCheck(ConditionalDefaultInferBranchSource));
        Assert.Equal(
            [(4, 1, 2322, "Type '\"y\"' is not assignable to type '\"x\"'.")],
            CompileCheck(ConditionalInferDependentLiteralSource));
    }

    [Fact]
    public void NestedNonGenericCallDoesNotDeferOuterLiteralInference()
    {
        Assert.Empty(CompileCheck(NestedNonGenericCallLiteralSource));
        Assert.Equal(
            [(3, 42, 2345, "Argument of type 'number' is not assignable to parameter of type 'string'.")],
            CompileCheck(NestedNonGenericCallNumberMismatchSource));
        Assert.Empty(CompileCheck(NestedNonGenericWrapLiteralSource));
        Assert.Equal(
            [(4, 58, 2345, "Argument of type 'number' is not assignable to parameter of type 'string'.")],
            CompileCheck(NestedNonGenericWrapNumberSource));
        Assert.Empty(CompileCheck(NestedOrdinaryMultiLayerLiteralSource));
        Assert.Empty(CompileCheck(DeepAlternatingCallLiteralSource));
        Assert.Empty(CompileCheck(NestedNonGenericNonNullLiteralSource));
        Assert.Equal(
            [(5, 78, 2345, "Argument of type 'number' is not assignable to parameter of type 'string'.")],
            CompileCheck(PropertyBoundaryOrdinaryWrapNumberSource));
        Assert.Equal(
            [(5, 76, 2345, "Argument of type 'number' is not assignable to parameter of type 'string'.")],
            CompileCheck(ElementBoundaryOrdinaryWrapNumberSource));
    }

    [Fact]
    public void GenericCallDeferralFollowsGoExpressionPropagationBoundaries()
    {
        Assert.Empty(CompileCheck(ObjectDirectWrapPropagationSource));
        Assert.Equal(
            [(4, 75, 2345, "Argument of type 'number' is not assignable to parameter of type 'string'.")],
            CompileCheck(ObjectOrdinaryWrapBoundarySource));
        Assert.Empty(CompileCheck(ArrayDirectWrapPropagationSource));
        Assert.Equal(
            [(4, 69, 2345, "Argument of type 'number' is not assignable to parameter of type 'string'.")],
            CompileCheck(ArrayOrdinaryWrapBoundarySource));
        Assert.Empty(CompileCheck(ConditionalDirectWrapPropagationSource));
        Assert.Equal(
            [(5, 120, 2345, "Argument of type 'number' is not assignable to parameter of type 'string'.")],
            CompileCheck(ConditionalOrdinaryWrapBoundarySource));
        Assert.Empty(CompileCheck(BinaryDirectWrapPropagationSource));
        Assert.Equal(
            [(5, 76, 2345, "Argument of type 'number' is not assignable to parameter of type 'string'.")],
            CompileCheck(BinaryOrdinaryWrapBoundarySource));
    }

    [Fact]
    public void BindingPatternMarkerRestoresAcrossNestedCallReentry()
    {
        Assert.Empty(CompileCheck(BindingPatternNestedReentryValidSource));
        Assert.Equal(
            [
                (10, 31, 2339, "Property 'toUpperCase' does not exist on type 'number'."),
                (14, 27, 2339, "Property 'toUpperCase' does not exist on type 'number'."),
            ],
            CompileCheck(BindingPatternNestedReentryInvalidSource));
    }

    [Fact]
    public void BindingPatternCallbacksSeeLaterLiteralArgumentsAcrossParameterOrder()
    {
        Assert.Equal(
            [(2, 37, 2339, "Property 'toUpperCase' does not exist on type 'number'.")],
            CompileCheck(CallbackFirstInvalidSource));
        Assert.Empty(CompileCheck(CallbackFirstValidSource));
        Assert.Equal(
            [(2, 44, 2339, "Property 'toUpperCase' does not exist on type 'number'.")],
            CompileCheck(CallbackSecondParamInvalidSource));
        Assert.Empty(CompileCheck(CallbackSecondParamValidSource));
        Assert.Equal(
            [(2, 52, 2339, "Property 'toUpperCase' does not exist on type 'number'.")],
            CompileCheck(LiteralFirstInvalidSource));
        Assert.Empty(CompileCheck(LiteralFirstValidSource));
        Assert.Equal(
            [(2, 36, 2339, "Property 'toUpperCase' does not exist on type 'number'.")],
            CompileCheck(CallbackFirstNonDestructuredSource));
        Assert.Equal(
            [(2, 43, 2339, "Property 'toUpperCase' does not exist on type 'number'.")],
            CompileCheck(ObjectCallbackFirstInvalidSource));
        Assert.Empty(CompileCheck(ObjectCallbackFirstValidSource));
        Assert.Equal(
            [(2, 38, 2339, "Property 'toUpperCase' does not exist on type 'number'.")],
            CompileCheck(ArrayCallbackFirstInvalidSource));
        Assert.Empty(CompileCheck(ArrayCallbackFirstValidSource));
        Assert.Equal(
            [(3, 42, 2339, "Property 'toUpperCase' does not exist on type 'number'.")],
            CompileCheck(NestedCallCallbackFirstInvalidSource));
        Assert.Empty(CompileCheck(NestedCallCallbackFirstValidSource));
        Assert.Equal(
            [(2, 30, 2345, "Argument of type 'number' is not assignable to parameter of type 'string'.")],
            CompileCheck(ArrowReturnBeforeLiteralControlSource));
        Assert.Equal(
            [(2, 37, 2339, "Property 'toUpperCase' does not exist on type 'number'.")],
            CompileCheck(NegativeLiteralFirstInvalidSource));
        Assert.Empty(CompileCheck(NegativeLiteralFirstValidSource));
        Assert.Equal(
            [(3, 43, 2339, "Property 'toUpperCase' does not exist on type 'number'.")],
            CompileCheck(NewExpressionFirstInvalidSource));
        Assert.Empty(CompileCheck(NewExpressionFirstValidSource));
    }

    [Fact]
    public void DeepBindingPatternAnyProvisionalPropagationHasNoDepthBoundary()
    {
        Assert.Empty(CompileCheck(DeepBindingAny16Source));
        Assert.Empty(CompileCheck(DeepBindingAny17Source));
    }

    [Fact]
    public void InterleavedAndParallelCompilationsKeepAnyProvisionalInferenceIsolated()
    {
        ExpectedCompilation[] cases =
        [
            new(SimpleTwoBindingUpdaterSource, []),
            new(WrongReturnSource, [WrongReturnDiagnostic]),
            new(ExplicitLiteralInvalidSource, [ExplicitZeroUpdaterDiagnostic]),
        ];

        foreach (var index in new[] { 0, 1, 0, 2, 1, 0 })
        {
            Assert.Equal(cases[index].Diagnostics, CompileCheck(cases[index].Source));
        }

        var failures = new ConcurrentQueue<string>();
        Parallel.For(
            0,
            9,
            new ParallelOptions { MaxDegreeOfParallelism = 4 },
            index =>
            {
                var expected = cases[index % cases.Length];
                try
                {
                    var actual = CompileCheck(expected.Source);
                    if (!actual.SequenceEqual(expected.Diagnostics))
                    {
                        failures.Enqueue(
                            $"index={index} expected={FormatDiagnostics(expected.Diagnostics)} actual={FormatDiagnostics(actual)}");
                    }
                }
                catch (Exception exception)
                {
                    failures.Enqueue($"index={index} exception={exception.GetType().Name}: {exception.Message}");
                }
            });

        Assert.Empty(failures);
    }

    private static (int Line, int Column, int Code, string Message)[] CompileCheck(string source) =>
        TestCompiler.CompileDiagnosticsWithPositions(source, target: "es2022", strict: true, sortByFile: false);

    private static string FormatDiagnostics(IEnumerable<(int Line, int Column, int Code, string Message)> diagnostics) =>
        string.Join(" | ", diagnostics);

    private sealed record ExpectedCompilation(
        string Source,
        (int Line, int Column, int Code, string Message)[] Diagnostics);
}
