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

    private static string Emit(string text, string target, bool? useDefineForClassFields = null)
    {
        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(text, "index.ts"), diagnostics);
        Assert.Empty(diagnostics.Diagnostics);
        var options = new JavaScriptEmitOptions("esnext", target) { UseDefineForClassFields = useDefineForClassFields };
        return new JavaScriptEmitter(options).Emit(file);
    }
}
