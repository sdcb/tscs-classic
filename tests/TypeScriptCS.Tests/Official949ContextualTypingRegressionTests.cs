using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;

namespace TypeScriptCS.Tests;

public sealed class Official949ContextualTypingRegressionTests
{
    [Fact]
    public void GenericUnionConstraintContextuallyTypesObjectLiteralMethod()
    {
        const string source = """
            interface Bar {
                bar(a: number): void;
            }

            declare function foo<T extends Bar>(x: string | T): T;

            const y = foo({
                bar(x) {
                    x.toFixed();
                }
            });
            void y;
            """;

        Assert.Empty(CompileDiagnostics("index.ts", source, jsx: false));
    }

    [Fact]
    public void GenericUnionConstraintStillChecksObjectLiteralMethodBody()
    {
        const string source = """
            interface Bar {
                bar(a: number): void;
            }

            declare function foo<T extends Bar>(x: string | T): T;

            foo({
                bar(x) {
                    x.notThere;
                }
            });
            """;

        var diagnostic = Assert.Single(CompileDiagnostics("index.ts", source, jsx: false));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'notThere' does not exist on type 'number'.", diagnostic.Message);
    }

    [Fact]
    public void GenericJsxClassConstraintContextuallyTypesChildrenCallback()
    {
        const string source = """
            interface Component<P = {}, S = {}> { }
            declare class Component<P, S> {
                constructor(props: P, context?: any);
                render(): {};
                props: Readonly<{ children?: {} }> & Readonly<P>;
            }

            declare global {
                namespace JSX {
                    interface Element { }
                    interface ElementClass {
                        render(): {};
                    }
                    interface ElementAttributesProperty { props: {}; }
                    interface ElementChildrenAttribute { children: {}; }
                    interface IntrinsicAttributes { }
                    interface IntrinsicClassAttributes<T> { }
                }
            }

            export interface RouteProps {
                children?: (props: { x: number }) => any;
            }

            export class MyComponent<T extends RouteProps = RouteProps> extends Component<T> { }
            <MyComponent children={({ x }) => { x.toFixed(); }} />;
            """;

        Assert.Empty(CompileDiagnostics("index.tsx", source, jsx: true));
    }

    [Fact]
    public void GenericJsxClassConstraintStillChecksChildrenCallbackBody()
    {
        const string source = """
            interface Component<P = {}, S = {}> { }
            declare class Component<P, S> {
                constructor(props: P, context?: any);
                render(): {};
                props: Readonly<{ children?: {} }> & Readonly<P>;
            }

            declare global {
                namespace JSX {
                    interface Element { }
                    interface ElementClass {
                        render(): {};
                    }
                    interface ElementAttributesProperty { props: {}; }
                    interface ElementChildrenAttribute { children: {}; }
                    interface IntrinsicAttributes { }
                    interface IntrinsicClassAttributes<T> { }
                }
            }

            export interface RouteProps {
                children?: (props: { x: number }) => any;
            }

            export class MyComponent<T extends RouteProps = RouteProps> extends Component<T> { }
            <MyComponent children={({ x }) => { x.notThere; }} />;
            """;

        var diagnostic = Assert.Single(CompileDiagnostics("index.tsx", source, jsx: true));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'notThere' does not exist on type 'number'.", diagnostic.Message);
    }

    [Fact]
    public void JsxIntersectionExplicitPropertyIgnoresIndexSignature()
    {
        const string source = """
            namespace JSX { export interface Element {} }
            interface Explicit { cb: (x: string) => void; }
            interface WithIndex { [key: string]: (x: "a") => void; }

            declare function Comp(props: Explicit & WithIndex): JSX.Element;
            <Comp cb={x => x.toUpperCase()} />;
            """;

        Assert.Empty(CompileDiagnostics("index.tsx", source, jsx: true));
    }

    [Fact]
    public void JsxIntersectionExplicitPropertyTypeChecksCallbackBody()
    {
        const string source = """
            namespace JSX { export interface Element {} }
            interface Explicit { cb: (x: string) => void; }
            interface WithIndex { [key: string]: (x: "a") => void; }

            declare function Comp(props: Explicit & WithIndex): JSX.Element;
            <Comp cb={x => { const mustBeLiteral: "a" = x; void mustBeLiteral; }} />;
            """;

        var diagnostic = Assert.Single(CompileDiagnostics("index.tsx", source, jsx: true));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal("Type 'string' is not assignable to type '\"a\"'.", diagnostic.Message);
    }

    [Fact]
    public void JsxIntersectionExplicitPropertyWinsWhenIndexComesFirst()
    {
        const string source = """
            namespace JSX { export interface Element {} }
            interface Explicit { cb: (x: string) => void; }
            interface WithIndex { [key: string]: (x: "a") => void; }

            declare function Comp(props: WithIndex & Explicit): JSX.Element;
            <Comp cb={x => x.toUpperCase()} />;
            """;

        Assert.Empty(CompileDiagnostics("index.tsx", source, jsx: true));
    }

    [Fact]
    public void JsxIntersectionCallbacksUseUnionOfParameterTypes()
    {
        const string source = """
            namespace JSX { export interface Element {} }
            interface A { cb: (x: string) => void; }
            interface B { cb: (x: "a") => void; }

            declare function Comp(props: A & B): JSX.Element;
            <Comp cb={x => { const mustBeLiteral: "a" = x; void mustBeLiteral; }} />;
            """;

        var diagnostic = Assert.Single(CompileDiagnostics("index.tsx", source, jsx: true));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal("Type 'string' is not assignable to type '\"a\"'.", diagnostic.Message);
    }

    [Fact]
    public void JsxUnionOfIntersectionsUsesExplicitProperties()
    {
        const string source = """
            namespace JSX { export interface Element {} }
            interface ExplicitA { cb: (x: string) => void; }
            interface IndexA { [key: string]: (x: "a") => void; }
            interface ExplicitB { cb: (x: string) => void; }
            interface IndexB { [key: string]: (x: "a") => void; }

            declare function Comp(props: (IndexA & ExplicitA) | (IndexB & ExplicitB)): JSX.Element;
            <Comp cb={x => { const mustBeLiteral: "a" = x; void mustBeLiteral; }} />;
            """;

        var diagnostic = Assert.Single(CompileDiagnostics("index.tsx", source, jsx: true));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal("Type 'string' is not assignable to type '\"a\"'.", diagnostic.Message);
    }

    [Fact]
    public void JsxIntersectionAnyPropertyUsesSiblingContext()
    {
        const string source = """
            namespace JSX { export interface Element {} }
            interface A { cb: any; }
            interface B { cb: (x: string) => void; }

            declare function Comp(props: A & B): JSX.Element;
            <Comp cb={x => x.toUpperCase()} />;
            """;

        Assert.Empty(CompileDiagnostics("index.tsx", source, jsx: true));
    }

    [Fact]
    public void GenericJsxClassContextuallyTypesChildrenElementCallback()
    {
        const string source = """
            interface Component<P = {}, S = {}> { }
            declare class Component<P, S> {
                constructor(props: P, context?: any);
                render(): {};
                props: Readonly<{ children?: {} }> & Readonly<P>;
            }

            declare global {
                namespace JSX {
                    interface Element { }
                    interface ElementClass {
                        render(): {};
                    }
                    interface ElementAttributesProperty { props: {}; }
                    interface ElementChildrenAttribute { children: {}; }
                    interface IntrinsicAttributes { }
                    interface IntrinsicClassAttributes<T> { }
                }
            }

            export interface RouteProps {
                children?: (props: { x: number }) => any;
            }

            export class MyComponent<T extends RouteProps = RouteProps> extends Component<T> { }
            <MyComponent>{({ x }) => { x.toFixed(); }}</MyComponent>;
            """;

        Assert.Empty(CompileDiagnostics("index.tsx", source, jsx: true));
    }

    [Fact]
    public void GenericJsxClassChildrenElementStillChecksCallbackBody()
    {
        const string source = """
            interface Component<P = {}, S = {}> { }
            declare class Component<P, S> {
                constructor(props: P, context?: any);
                render(): {};
                props: Readonly<{ children?: {} }> & Readonly<P>;
            }

            declare global {
                namespace JSX {
                    interface Element { }
                    interface ElementClass {
                        render(): {};
                    }
                    interface ElementAttributesProperty { props: {}; }
                    interface ElementChildrenAttribute { children: {}; }
                    interface IntrinsicAttributes { }
                    interface IntrinsicClassAttributes<T> { }
                }
            }

            export interface RouteProps {
                children?: (props: { x: number }) => any;
            }

            export class MyComponent<T extends RouteProps = RouteProps> extends Component<T> { }
            <MyComponent>{({ x }) => { x.notThere; }}</MyComponent>;
            """;

        var diagnostic = Assert.Single(CompileDiagnostics("index.tsx", source, jsx: true));
        Assert.Equal(2339, diagnostic.Code);
        Assert.Equal("Property 'notThere' does not exist on type 'number'.", diagnostic.Message);
    }

    private static IReadOnlyList<Diagnostic> CompileDiagnostics(string path, string source, bool jsx)
    {
        var compilerOptions = new Dictionary<string, object?>
        {
            ["target"] = "es2015",
            ["noEmit"] = true,
            ["skipDefaultLibCheck"] = true,
            ["strictNullChecks"] = true,
            ["noImplicitAny"] = true,
        };
        if (jsx)
        {
            compilerOptions["jsx"] = "preserve";
        }

        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = compilerOptions,
            ["files"] = new[] { path },
        });
        var directory = Path.Combine(
            Path.GetTempPath(),
            "typescriptcs-official949-contextual-typing",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            File.WriteAllText(Path.Combine(directory, path), source);
            var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
            return result.Diagnostics
                .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
                .ThenBy(static diagnostic => diagnostic.Span.Start)
                .ThenBy(static diagnostic => diagnostic.Code)
                .ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
