using System.Reflection;
using System.Text.Json;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Emit;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class EmitTailRegressionTests
{
    [Fact]
    public void PrivateInstanceMethodSelfReferenceUsesClassAliasOnEs2022()
    {
        const string source =
            "class C {\n" +
            "    #clone() {\n" +
            "        return new C();\n" +
            "    }\n" +
            "}\n" +
            "export { C as CBase };\n";

        Assert.Equal(
            "var _a;\n" +
            "class C {\n" +
            "    #clone() {\n" +
            "        return new _a();\n" +
            "    }\n" +
            "}\n" +
            "_a = C;\n" +
            "export { C as CBase };\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void PrivateFieldSelfReferenceUsesClassAliasOnEs2022()
    {
        const string source =
            "class C {\n" +
            "    #self = C;\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "var _a;\n" +
            "class C {\n" +
            "    #self = _a;\n" +
            "}\n" +
            "_a = C;\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void ClassAliasSubstitutesClassReferencesButNotShadowedParameters()
    {
        const string source =
            "class C {\n" +
            "    #self() {\n" +
            "        return C;\n" +
            "    }\n" +
            "    field = C;\n" +
            "    method(C: any) {\n" +
            "        return C;\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "var _a;\n" +
            "class C {\n" +
            "    #self() {\n" +
            "        return _a;\n" +
            "    }\n" +
            "    field = _a;\n" +
            "    method(C) {\n" +
            "        return C;\n" +
            "    }\n" +
            "}\n" +
            "_a = C;\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void PublicSelfReferenceDoesNotCreateClassAlias()
    {
        const string source =
            "class C {\n" +
            "    clone() {\n" +
            "        return new C();\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "class C {\n" +
            "    clone() {\n" +
            "        return new C();\n" +
            "    }\n" +
            "}\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void PrivateMemberWithoutSelfReferenceDoesNotCreateClassAlias()
    {
        const string source =
            "class C {\n" +
            "    #id() {\n" +
            "        return 1;\n" +
            "    }\n" +
            "    clone() {\n" +
            "        return new C();\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "class C {\n" +
            "    #id() {\n" +
            "        return 1;\n" +
            "    }\n" +
            "    clone() {\n" +
            "        return new C();\n" +
            "    }\n" +
            "}\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void ShadowedParameterInPrivateMemberDoesNotCreateClassAlias()
    {
        const string source =
            "class C {\n" +
            "    #clone(C: { new (): C }) {\n" +
            "        return new C();\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "class C {\n" +
            "    #clone(C) {\n" +
            "        return new C();\n" +
            "    }\n" +
            "}\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void NativeStaticPrivateSelfReferenceDoesNotCreateClassAliasOnEs2022()
    {
        const string source =
            "class C {\n" +
            "    static #self = C;\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "class C {\n" +
            "    static #self = C;\n" +
            "}\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void EsNextDoesNotCreateLegacyClassAliasWhenNativeFieldsAreKept()
    {
        const string source =
            "class C {\n" +
            "    #clone() {\n" +
            "        return new C();\n" +
            "    }\n" +
            "}\n" +
            "export { C as CBase };\n";

        Assert.Equal(
            "class C {\n" +
            "    #clone() {\n" +
            "        return new C();\n" +
            "    }\n" +
            "}\n" +
            "export { C as CBase };\n",
            Emit(source, "esnext"));
    }

    [Fact]
    public void AbstractAndDeclareFieldsAreElidedWhileConcreteFieldsRemainOnEs2022()
    {
        const string source =
            "abstract class A {\n" +
            "    abstract x: number;\n" +
            "    abstract readonly y?: string;\n" +
            "    declare ambient: string;\n" +
            "    concrete: number = 1;\n" +
            "    definite!: number;\n" +
            "    static concreteStatic = 2;\n" +
            "}\n" +
            "class D extends A {\n" +
            "    x = 1;\n" +
            "    y = \"a\";\n" +
            "}\n" +
            "void D;\n" +
            "export {};\n";

        Assert.Equal(
            "class A {\n" +
            "    concrete = 1;\n" +
            "    definite;\n" +
            "    static concreteStatic = 2;\n" +
            "}\n" +
            "class D extends A {\n" +
            "    x = 1;\n" +
            "    y = \"a\";\n" +
            "}\n" +
            "void D;\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void AbstractFieldsStayElidedWhenConcreteFieldsLowerOnEs2020()
    {
        const string source =
            "abstract class A {\n" +
            "    abstract x: number;\n" +
            "    abstract readonly y?: string;\n" +
            "    declare ambient: string;\n" +
            "    concrete: number = 1;\n" +
            "    definite!: number;\n" +
            "    static concreteStatic = 2;\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "class A {\n" +
            "    constructor() {\n" +
            "        this.concrete = 1;\n" +
            "    }\n" +
            "}\n" +
            "A.concreteStatic = 2;\n" +
            "export {};\n",
            Emit(source, "es2020"));
    }

    [Fact]
    public void AssertionParenthesesElideForMemberAccessButRemainForLowPrecedence()
    {
        const string source =
            "declare const ev: any;\n" +
            "ev.currentTarget.form!.dispatchEvent();\n" +
            "(ev.currentTarget! as HTMLInputElement).form!.dispatchEvent(new Event('submit'));\n" +
            "console.log((ev.currentTarget! as any).form, (ev! as any).x);\n" +
            "console.log((ev as any, ev).x);\n" +
            "console.log(((ev! as any)).x);\n" +
            "console.log((typeof ev as any).x);\n" +
            "export {};\n";

        Assert.Equal(
            "ev.currentTarget.form.dispatchEvent();\n" +
            "ev.currentTarget.form.dispatchEvent(new Event('submit'));\n" +
            "console.log(ev.currentTarget.form, ev.x);\n" +
            "console.log((ev, ev).x);\n" +
            "console.log(ev.x);\n" +
            "console.log((typeof ev).x);\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void AssertionParenthesesElideForOptionalChainButRemainForPlainMemberAndCall()
    {
        const string source =
            "declare const a: any;\n" +
            "type Box = {b?: any};\n" +
            "export const optionalAccess = (a?.b as Box)?.b;\n" +
            "export const plainAccess = (a?.b as Box).b;\n" +
            "export const nestedOptionalAccess = ((a?.b as Box))?.b;\n" +
            "export const optionalCall = (a?.c as (() => void) | undefined)?.();\n" +
            "export const plainCall = (a?.c as () => void)();\n" +
            "export const doubleAssertion = (a?.b as unknown as {bytes?: unknown})?.b;\n" +
            "export function typeofOptional() {\n" +
            "    return typeof (a?.b as unknown as {bytes?: unknown})?.bytes === 'function';\n" +
            "}\n";

        Assert.Equal(
            "export const optionalAccess = a?.b?.b;\n" +
            "export const plainAccess = (a?.b).b;\n" +
            "export const nestedOptionalAccess = a?.b?.b;\n" +
            "export const optionalCall = a?.c?.();\n" +
            "export const plainCall = (a?.c)();\n" +
            "export const doubleAssertion = a?.b?.b;\n" +
            "export function typeofOptional() {\n" +
            "    return typeof a?.b?.bytes === 'function';\n" +
            "}\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void OptionalChainAssertionElisionPreservesErasedWrapperComments()
    {
        const string source =
            "declare const a: any;\n" +
            "type Box = {b?: unknown};\n" +
            "\n" +
            "export const afterType = (a?.b as Box /*after-type*/)?.b;\n" +
            "export const bothSides = (a?.b /*before-as*/ as Box /*after-type*/)?.b;\n" +
            "export const doubleAssert = (a?.b as unknown /*first-type*/ as Box /*after-type*/)?.b;\n" +
            "export const nestedParens = ((a?.b as Box /*inner-after*/) /*outer-after*/)?.b;\n" +
            "export const mixedParenAssert = ((a?.b as unknown) /*between-paren-as*/ as Box /*after-outer*/)?.b;\n" +
            "export const nonNullComment = (a?.b /*before-bang*/ ! as Box /*after-bang*/)?.b;\n" +
            "export const angleAssert = (<Box>a?.b /*after-angle*/)?.b;\n" +
            "export const lineComment = (a?.b as Box // line-after-type\n" +
            ")?.b;\n" +
            "export const dropInsideAs = (a?.b as /*drop-as-type*/ Box /*keep-after*/)?.b;\n" +
            "export const plainMember = (a?.b as Box /*keep-member*/).b;\n" +
            "export const plainCall = (a?.c as () => void /*keep-call*/)();\n";

        Assert.Equal(
            "export const afterType = a?.b /*after-type*/?.b;\n" +
            "export const bothSides = a?.b /*before-as*/ /*after-type*/?.b;\n" +
            "export const doubleAssert = a?.b /*first-type*/ /*after-type*/?.b;\n" +
            "export const nestedParens = a?.b /*inner-after*/ /*outer-after*/?.b;\n" +
            "export const mixedParenAssert = a?.b /*between-paren-as*/ /*after-outer*/?.b;\n" +
            "export const nonNullComment = a?.b /*before-bang*/ /*after-bang*/?.b;\n" +
            "export const angleAssert = a?.b /*after-angle*/?.b;\n" +
            "export const lineComment = a?.b // line-after-type\n" +
            "?.b;\n" +
            "export const dropInsideAs = a?.b /*keep-after*/?.b;\n" +
            "export const plainMember = (a?.b /*keep-member*/).b;\n" +
            "export const plainCall = (a?.c /*keep-call*/)();\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void OptionalChainAssertionElisionPreservesCommentsAndSourceMap()
    {
        const string source =
            "declare const a: any;\n" +
            "type Box = {b?: unknown};\n" +
            "\n" +
            "export const afterType = (a?.b as Box /*after-type*/)?.b;\n" +
            "export const bothSides = (a?.b /*before-as*/ as Box /*after-type*/)?.b;\n" +
            "export const doubleAssert = (a?.b as unknown /*first-type*/ as Box /*after-type*/)?.b;\n" +
            "export const nestedParens = ((a?.b as Box /*inner-after*/) /*outer-after*/)?.b;\n" +
            "export const optionalCall = (a?.c as (() => void) /*after-type-call*/)?.();\n";

        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(source, "map.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        var result = new JavaScriptEmitter(new JavaScriptEmitOptions("esnext", "es2022"))
            .EmitWithSourceMap(file, "map.js", "map.ts");

        Assert.Equal(
            "export const afterType = a?.b /*after-type*/?.b;\n" +
            "export const bothSides = a?.b /*before-as*/ /*after-type*/?.b;\n" +
            "export const doubleAssert = a?.b /*first-type*/ /*after-type*/?.b;\n" +
            "export const nestedParens = a?.b /*inner-after*/ /*outer-after*/?.b;\n" +
            "export const optionalCall = a?.c /*after-type-call*/?.();\n" +
            "//# sourceMappingURL=map.js.map",
            result.JavaScript);
        using var document = JsonDocument.Parse(result.SourceMap);
        Assert.Equal(
            "AAGA,MAAM,CAAC,MAAM,SAAS,GAAI,CAAC,EAAE,CAAQ,CAAC,cAAe,EAAE,CAAC,CAAC;" +
            "AACzD,MAAM,CAAC,MAAM,SAAS,GAAI,CAAC,EAAE,CAAC,CAAC,aAAoB,CAAC,cAAe,EAAE,CAAC,CAAC;" +
            "AACvE,MAAM,CAAC,MAAM,YAAY,GAAI,CAAC,EAAE,CAAY,CAAC,cAAqB,CAAC,cAAe,EAAE,CAAC,CAAC;" +
            "AACtF,MAAM,CAAC,MAAM,YAAY,GAAK,CAAC,EAAE,CAAQ,CAAC,eAAgB,CAAC,eAAgB,EAAE,CAAC,CAAC;" +
            "AAC/E,MAAM,CAAC,MAAM,YAAY,GAAI,CAAC,EAAE,CAAiB,CAAC,mBAAoB,EAAE,EAAE,CAAC",
            document.RootElement.GetProperty("mappings").GetString());
    }

    [Fact]
    public void LocalEnumInPrivateMemberShadowsClassAliasOnEs2022()
    {
        const string source =
            "class C {\n" +
            "    #m() {\n" +
            "        enum C { X }\n" +
            "        return C;\n" +
            "    }\n" +
            "    static run() {\n" +
            "        return new C().#m();\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "class C {\n" +
            "    #m() {\n" +
            "        let C;\n" +
            "        (function (C) {\n" +
            "            C[C[\"X\"] = 0] = \"X\";\n" +
            "        })(C || (C = {}));\n" +
            "        return C;\n" +
            "    }\n" +
            "    static run() {\n" +
            "        return new C().#m();\n" +
            "    }\n" +
            "}\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void EnumDeclarationShadowsClassAliasBeforeItsStatement()
    {
        const string source =
            "class C {\n" +
            "    #trigger() {\n" +
            "        return C;\n" +
            "    }\n" +
            "    #m() {\n" +
            "        return C;\n" +
            "        enum C { X }\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "var _a;\n" +
            "class C {\n" +
            "    #trigger() {\n" +
            "        return _a;\n" +
            "    }\n" +
            "    #m() {\n" +
            "        return C;\n" +
            "        let C;\n" +
            "        (function (C) {\n" +
            "            C[C[\"X\"] = 0] = \"X\";\n" +
            "        })(C || (C = {}));\n" +
            "    }\n" +
            "}\n" +
            "_a = C;\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void EnumMemberInitializerUsesClassAliasOnEs2022()
    {
        const string source =
            "class C {\n" +
            "    #m() {\n" +
            "        enum E { X = C.length }\n" +
            "        return E;\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "var _a;\n" +
            "class C {\n" +
            "    #m() {\n" +
            "        let E;\n" +
            "        (function (E) {\n" +
            "            E[E[\"X\"] = _a.length] = \"X\";\n" +
            "        })(E || (E = {}));\n" +
            "        return E;\n" +
            "    }\n" +
            "}\n" +
            "_a = C;\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void EnumMemberNameShadowsClassAliasInsideInitializerOnEs2022()
    {
        const string source =
            "class C {\n" +
            "    #m() {\n" +
            "        enum E { C = Date.now(), X = C }\n" +
            "        enum F { \"C\" = Date.now(), X = C }\n" +
            "        return E.X + F.X;\n" +
            "    }\n" +
            "    static run() {\n" +
            "        return new C().#m();\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "class C {\n" +
            "    #m() {\n" +
            "        let E;\n" +
            "        (function (E) {\n" +
            "            E[E[\"C\"] = Date.now()] = \"C\";\n" +
            "            E[E[\"X\"] = E.C] = \"X\";\n" +
            "        })(E || (E = {}));\n" +
            "        let F;\n" +
            "        (function (F) {\n" +
            "            F[F[\"C\"] = Date.now()] = \"C\";\n" +
            "            F[F[\"X\"] = F.C] = \"X\";\n" +
            "        })(F || (F = {}));\n" +
            "        return E.X + F.X;\n" +
            "    }\n" +
            "    static run() {\n" +
            "        return new C().#m();\n" +
            "    }\n" +
            "}\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void PrivateAutoAccessorSelfReferenceDoesNotCreateClassAliasOnEs2022()
    {
        const string source =
            "class C {\n" +
            "    accessor #x = C;\n" +
            "    static inst = new C();\n" +
            "    static value() {\n" +
            "        return C.inst.#x;\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "class C {\n" +
            "    #_a_accessor_storage = C;\n" +
            "    get #x() { return this.#_a_accessor_storage; }\n" +
            "    set #x(value) { this.#_a_accessor_storage = value; }\n" +
            "    static inst = new C();\n" +
            "    static value() {\n" +
            "        return C.inst.#x;\n" +
            "    }\n" +
            "}\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void StaticBlockVarShadowsClassAliasOnEs2022()
    {
        const string source =
            "class C {\n" +
            "    #trigger() {\n" +
            "        return C;\n" +
            "    }\n" +
            "    static seen: unknown;\n" +
            "    static {\n" +
            "        var C = 1;\n" +
            "        this.seen = C;\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "var _a;\n" +
            "class C {\n" +
            "    #trigger() {\n" +
            "        return _a;\n" +
            "    }\n" +
            "    static seen;\n" +
            "    static {\n" +
            "        var C = 1;\n" +
            "        this.seen = C;\n" +
            "    }\n" +
            "}\n" +
            "_a = C;\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void ObjectShorthandAndBindingFallbacksUseClassAliasOnEs2022()
    {
        const string source =
            "class C {\n" +
            "    #m(o: any) {\n" +
            "        const { C: x = C } = o;\n" +
            "        const y = { C };\n" +
            "        return { C: x, [C]: y };\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "var _a;\n" +
            "class C {\n" +
            "    #m(o) {\n" +
            "        const { _a: x = _a } = o;\n" +
            "        const y = { _a };\n" +
            "        return { _a: x, [_a]: y };\n" +
            "    }\n" +
            "}\n" +
            "_a = C;\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void DestructuringAssignmentPropertyNamesUseClassAliasOnEs2022()
    {
        const string source =
            "class C {\n" +
            "    #m(o: any) {\n" +
            "        let x: any;\n" +
            "        ({ C: x = C } = o);\n" +
            "        return x;\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "var _a;\n" +
            "class C {\n" +
            "    #m(o) {\n" +
            "        let x;\n" +
            "        ({ _a: x = _a } = o);\n" +
            "        return x;\n" +
            "    }\n" +
            "}\n" +
            "_a = C;\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void ConstructorParameterDefaultUsesClassAliasOnEs2022()
    {
        const string source =
            "class C {\n" +
            "    #trigger() {\n" +
            "        return C;\n" +
            "    }\n" +
            "    constructor(x = C) {\n" +
            "        void x;\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "var _a;\n" +
            "class C {\n" +
            "    #trigger() {\n" +
            "        return _a;\n" +
            "    }\n" +
            "    constructor(x = _a) {\n" +
            "        void x;\n" +
            "    }\n" +
            "}\n" +
            "_a = C;\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void NestedClassInheritsOuterClassAliasOnEs2022()
    {
        const string source =
            "class C {\n" +
            "    #trigger() {\n" +
            "        return C;\n" +
            "    }\n" +
            "    #m() {\n" +
            "        return class D extends C {\n" +
            "            m() {\n" +
            "                return C;\n" +
            "            }\n" +
            "        };\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "var _a;\n" +
            "class C {\n" +
            "    #trigger() {\n" +
            "        return _a;\n" +
            "    }\n" +
            "    #m() {\n" +
            "        return class D extends _a {\n" +
            "            m() {\n" +
            "                return _a;\n" +
            "            }\n" +
            "        };\n" +
            "    }\n" +
            "}\n" +
            "_a = C;\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void ClassAliasScopeAndBindingSourceMapMatchesPinnedGo()
    {
        const string source =
            "class C {\n" +
            "    #m(o: any) {\n" +
            "        const { C: x = C } = o;\n" +
            "        const y = { C };\n" +
            "        return { C: x, [C]: y };\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(source, "index.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        var result = new JavaScriptEmitter(new JavaScriptEmitOptions("esnext", "es2022"))
            .EmitWithSourceMap(file, "index.js", "index.ts");

        using var document = JsonDocument.Parse(result.SourceMap);
        Assert.Equal(
            ";AAAA,MAAM,CAAC;IACH,EAAE,CAAC,CAAM;QACL,MAAM,EAAE,EAAC,EAAE,CAAC,GAAG,EAAC,EAAE,GAAG,CAAC,CAAC;QACvB,MAAM,CAAC,GAAG,EAAE,EAAC,EAAE,CAAC;QAChB,OAAO,EAAE,EAAC,EAAE,CAAC,EAAE,CAAC,EAAC,CAAC,EAAE,CAAC,EAAE,CAAC;IAC5B,CAAC;CACJ",
            document.RootElement.GetProperty("mappings").GetString());
    }

    [Fact]
    public void ClassAliasPendingAssignmentKeepsOracleEmptySourceMapLine()
    {
        const string source =
            "class C {\n" +
            "    #clone() {\n" +
            "        return new C();\n" +
            "    }\n" +
            "}\n" +
            "export { C as CBase };\n";

        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(source, "index.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        var result = new JavaScriptEmitter(new JavaScriptEmitOptions("esnext", "es2022"))
            .EmitWithSourceMap(file, "index.js", "index.ts");

        using var document = JsonDocument.Parse(result.SourceMap);
        Assert.Equal(
            ";AAAA,MAAM,CAAC;IACH,MAAM;QACF,OAAO,IAAI,EAAC,EAAE,CAAC;IACnB,CAAC;CACJ;;AACD,OAAO,EAAE,CAAC,IAAI,KAAK,EAAE,CAAC",
            document.RootElement.GetProperty("mappings").GetString());
    }

    [Fact]
    public void EscapedIdentifierSpellingsRemainRawWhenNoClassAliasPlanIsActive()
    {
        const string source =
            "const value = { \\u0063ount: 1, \\u0074ext: 'x' };\n" +
            "export { value };\n";

        Assert.Equal(
            "const value = { \\u0063ount: 1, \\u0074ext: 'x' };\n" +
            "export { value };\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void EscapedClassReferenceStillUsesAliasWhenClassPlanIsActive()
    {
        const string source =
            "class C {\n" +
            "    #m() {\n" +
            "        return \\u0043;\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "var _a;\n" +
            "class C {\n" +
            "    #m() {\n" +
            "        return _a;\n" +
            "    }\n" +
            "}\n" +
            "_a = C;\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void EscapedClassDeclarationNameScopesAndSourceMapMatchPinnedGo()
    {
        const string source =
            "class \\u0043 {\n" +
            "    #make() {\n" +
            "        return \\u0043;\n" +
            "    }\n" +
            "    #shadow(C: unknown) {\n" +
            "        return \\u0043;\n" +
            "    }\n" +
            "    #block() {\n" +
            "        {\n" +
            "            let C = 1;\n" +
            "            return \\u0043;\n" +
            "        }\n" +
            "    }\n" +
            "    #field = \\u0043;\n" +
            "    #nested = class D extends \\u0043 {\n" +
            "        m() {\n" +
            "            return \\u0043;\n" +
            "        }\n" +
            "    };\n" +
            "}\n" +
            "export {};\n";

        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(source, "index.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        var result = new JavaScriptEmitter(new JavaScriptEmitOptions("esnext", "es2022"))
            .EmitWithSourceMap(file, "index.js", "index.ts");

        Assert.Equal(
            "var _a;\n" +
            "class \\u0043 {\n" +
            "    #make() {\n" +
            "        return _a;\n" +
            "    }\n" +
            "    #shadow(C) {\n" +
            "        return \\u0043;\n" +
            "    }\n" +
            "    #block() {\n" +
            "        {\n" +
            "            let C = 1;\n" +
            "            return \\u0043;\n" +
            "        }\n" +
            "    }\n" +
            "    #field = _a;\n" +
            "    #nested = class D extends _a {\n" +
            "        m() {\n" +
            "            return _a;\n" +
            "        }\n" +
            "    };\n" +
            "}\n" +
            "_a = C;\n" +
            "export {};\n" +
            "//# sourceMappingURL=index.js.map",
            result.JavaScript);

        using var document = JsonDocument.Parse(result.SourceMap);
        Assert.Equal(
            ";AAAA,MAAM,MAAM;IACR,KAAK;QACD,OAAO,EAAM,CAAC;IAClB,CAAC;IACD,OAAO,CAAC,CAAU;QACd,OAAO,MAAM,CAAC;IAClB,CAAC;IACD,MAAM;QACF,CAAC;YACG,IAAI,CAAC,GAAG,CAAC,CAAC;YACV,OAAO,MAAM,CAAC;QAClB,CAAC;IACL,CAAC;IACD,MAAM,GAAG,EAAM,CAAC;IAChB,OAAO,GAAG,MAAM,CAAE,SAAQ,EAAM;QAC5B,CAAC;YACG,OAAO,EAAM,CAAC;QAClB,CAAC;KACJ,CAAC;CACL",
            document.RootElement.GetProperty("mappings").GetString());
    }

    [Fact]
    public void EscapedClassReferenceScopesMatchPinnedGo()
    {
        const string source =
            "class C {\n" +
            "    #trigger() {\n" +
            "        return C;\n" +
            "    }\n" +
            "    #param(C: unknown) {\n" +
            "        return \\u0043;\n" +
            "    }\n" +
            "    #catch() {\n" +
            "        try {\n" +
            "            throw 1;\n" +
            "        } catch (C) {\n" +
            "            return \\u0043;\n" +
            "        }\n" +
            "    }\n" +
            "    #local() {\n" +
            "        const C = 1;\n" +
            "        return \\u0043;\n" +
            "    }\n" +
            "    #var() {\n" +
            "        if (true) {\n" +
            "            var C = 1;\n" +
            "        }\n" +
            "        return C;\n" +
            "    }\n" +
            "    #nested() {\n" +
            "        return class C {\n" +
            "            m() {\n" +
            "                return C;\n" +
            "            }\n" +
            "        };\n" +
            "    }\n" +
            "    #arrow(C: unknown) {\n" +
            "        return () => \\u0043;\n" +
            "    }\n" +
            "    #namedFn() {\n" +
            "        return function C() {\n" +
            "            return \\u0043;\n" +
            "        };\n" +
            "    }\n" +
            "}\n" +
            "export {};\n";

        Assert.Equal(
            "var _a;\n" +
            "class C {\n" +
            "    #trigger() {\n" +
            "        return _a;\n" +
            "    }\n" +
            "    #param(C) {\n" +
            "        return \\u0043;\n" +
            "    }\n" +
            "    #catch() {\n" +
            "        try {\n" +
            "            throw 1;\n" +
            "        }\n" +
            "        catch (C) {\n" +
            "            return \\u0043;\n" +
            "        }\n" +
            "    }\n" +
            "    #local() {\n" +
            "        const C = 1;\n" +
            "        return \\u0043;\n" +
            "    }\n" +
            "    #var() {\n" +
            "        if (true) {\n" +
            "            var C = 1;\n" +
            "        }\n" +
            "        return C;\n" +
            "    }\n" +
            "    #nested() {\n" +
            "        return class C {\n" +
            "            m() {\n" +
            "                return C;\n" +
            "            }\n" +
            "        };\n" +
            "    }\n" +
            "    #arrow(C) {\n" +
            "        return () => \\u0043;\n" +
            "    }\n" +
            "    #namedFn() {\n" +
            "        return function C() {\n" +
            "            return \\u0043;\n" +
            "        };\n" +
            "    }\n" +
            "}\n" +
            "_a = C;\n" +
            "export {};\n",
            Emit(source, "es2022"));
    }

    [Fact]
    public void EscapedNoClassIdentifiersRemainUndecodedWithSourceMap()
    {
        const string source =
            "const \\u0076alue = 1;\n" +
            "const result = { \\u0063ount: \\u0076alue, \\u0074ext: 'x', \\u0076alue };\n" +
            "export { result };\n";
        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(source, "index.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);

        var resultDeclaration = Assert.IsType<VariableStatementSyntax>(file.Statements[1])
            .DeclarationList.Declarations[0];
        var objectLiteral = Assert.IsType<ObjectLiteralExpressionSyntax>(resultDeclaration.Initializer);
        var countProperty = Assert.IsType<PropertyAssignmentSyntax>(objectLiteral.Properties[0]);
        var countName = Assert.IsType<IdentifierNameSyntax>(countProperty.Name);
        var valueExpression = Assert.IsType<IdentifierExpressionSyntax>(countProperty.Initializer);
        var shorthand = Assert.IsType<ShorthandPropertyAssignmentSyntax>(objectLiteral.Properties[2]);

        var result = new JavaScriptEmitter(new JavaScriptEmitOptions("esnext", "es2022"))
            .EmitWithSourceMap(file, "index.js", "index.ts");

        var nameField = typeof(IdentifierNameSyntax).GetField(
            "_decodedText", BindingFlags.Instance | BindingFlags.NonPublic);
        var expressionField = typeof(IdentifierExpressionSyntax).GetField(
            "_decodedText", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(nameField);
        Assert.NotNull(expressionField);
        Assert.Null(nameField.GetValue(countName));
        Assert.Null(nameField.GetValue(shorthand.Name));
        Assert.Null(expressionField.GetValue(valueExpression));

        Assert.Equal(
            "const \\u0076alue = 1;\n" +
            "const result = { \\u0063ount: \\u0076alue, \\u0074ext: 'x', \\u0076alue };\n" +
            "export { result };\n" +
            "//# sourceMappingURL=index.js.map",
            result.JavaScript);
        using var document = JsonDocument.Parse(result.SourceMap);
        Assert.Equal(
            "AAAA,MAAM,UAAU,GAAG,CAAC,CAAC;AACrB,MAAM,MAAM,GAAG,EAAE,UAAU,EAAE,UAAU,EAAE,SAAS,EAAE,GAAG,EAAE,UAAU,EAAE,CAAC;AACtE,OAAO,EAAE,MAAM,EAAE,CAAC",
            document.RootElement.GetProperty("mappings").GetString());
    }

    private static string Emit(string text, string target, bool? useDefineForClassFields = null)
    {
        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(text, "index.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        var options = new JavaScriptEmitOptions("esnext", target) { UseDefineForClassFields = useDefineForClassFields };
        return new JavaScriptEmitter(options).Emit(file);
    }
}
