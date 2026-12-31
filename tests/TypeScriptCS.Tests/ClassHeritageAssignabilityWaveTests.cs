using System.Text.Json;
using TypeScriptCS.Compilation;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class ClassHeritageAssignabilityWaveTests
{
    [Fact]
    public void ReportsStringIndexerHeritageAndConstraintFailures()
    {
        const string source = """
            // Derived type indexer must be subtype of base type indexer

            interface Base { foo: string; }
            interface Derived extends Base { bar: string; }
            interface Derived2 extends Derived { baz: string; }

            class A {
                [x: string]: Derived;
            }

            class B extends A {
                [x: string]: Base; // error
            }

            class B2 extends A {
                [x: string]: Derived2; // ok
            }

            namespace Generics {
                class A<T extends Derived> {
                    [x: string]: T;
                }

                class B extends A<Base> {
                    [x: string]: Derived; // error
                }

                class B2 extends A<Derived> {
                    [x: string]: Derived2; // ok
                }

                class B3<T extends Derived> extends A<T> {
                    [x: string]: Base; // error
                }

                class B4<T extends Derived> extends A<T> {
                    [x: string]: Derived; // error
                }

                class B5<T extends Derived2> extends A<T> {
                    [x: string]: Derived2; // error
                }
            }
            """ + "\n";

        Assert.Equal(
            [
                (
                    11,
                    7,
                    2415,
                    "Class 'B' incorrectly extends base class 'A'.\n" +
                    "  'string' index signatures are incompatible.\n" +
                    "    Property 'bar' is missing in type 'Base' but required in type 'Derived'."),
                (
                    24,
                    23,
                    2741,
                    "Property 'bar' is missing in type 'Base' but required in type 'Derived'."),
                (
                    32,
                    11,
                    2415,
                    "Class 'B3<T>' incorrectly extends base class 'A<T>'.\n" +
                    "  'string' index signatures are incompatible.\n" +
                    "    Type 'Base' is not assignable to type 'T'.\n" +
                    "      'T' could be instantiated with an arbitrary type which could be unrelated to 'Base'."),
                (
                    36,
                    11,
                    2415,
                    "Class 'B4<T>' incorrectly extends base class 'A<T>'.\n" +
                    "  'string' index signatures are incompatible.\n" +
                    "    Type 'Derived' is not assignable to type 'T'.\n" +
                    "      'Derived' is assignable to the constraint of type 'T', but 'T' could be instantiated with a different subtype of constraint 'Derived'."),
                (
                    40,
                    11,
                    2415,
                    "Class 'B5<T>' incorrectly extends base class 'A<T>'.\n" +
                    "  'string' index signatures are incompatible.\n" +
                    "    Type 'Derived2' is not assignable to type 'T'.\n" +
                    "      'Derived2' is assignable to the constraint of type 'T', but 'T' could be instantiated with a different subtype of constraint 'Derived2'."),
            ],
            CompileCheck(source, strict: false));
    }

    [Fact]
    public void ReportsDeclaredMemberOverrideAsTs2416AndPrivateHeritageAsTs2415()
    {
        const string source = """
            class PropBase { p: string = ""; }
            class PropDerived extends PropBase { p: number = 1; }
            class PrivBase { private p = 1; }
            class PrivDerived extends PrivBase { private p = 2; }
            class VisBase { public v = 1; }
            class VisDerived extends VisBase { private v = 2; }
            """ + "\n";

        Assert.Equal(
            [
                (
                    2,
                    38,
                    2416,
                    "Property 'p' in type 'PropDerived' is not assignable to the same property in base type 'PropBase'.\n" +
                    "  Type 'number' is not assignable to type 'string'."),
                (
                    4,
                    7,
                    2415,
                    "Class 'PrivDerived' incorrectly extends base class 'PrivBase'.\n" +
                    "  Types have separate declarations of a private property 'p'."),
                (
                    6,
                    7,
                    2415,
                    "Class 'VisDerived' incorrectly extends base class 'VisBase'.\n" +
                    "  Property 'v' is private in type 'VisDerived' but not in type 'VisBase'."),
            ],
            CompileCheck(source, strict: false));
    }

    [Fact]
    public void AcceptsCompatibleRecursiveAndMergedClassHeritage()
    {
        const string source = """
            interface Shape { foo: string; }
            interface Narrow extends Shape { bar: string; }

            class Base { [x: string]: Shape; }
            class Compatible extends Base {}
            interface Compatible { extra: Shape; }

            class NarrowBase<T> { [x: string]: T; }
            class SelfIndex extends NarrowBase<SelfIndex> { [x: string]: SelfIndex; }

            declare function Mixin<T extends new (...args: any[]) => any>(base: T): T;
            class MixinGood extends Mixin(Base) { [x: string]: Shape; }

            class CompatibleNarrow extends Base { [x: string]: Narrow; }
            """ + "\n";

        Assert.Empty(CompileCheck(source, strict: false));
    }

    [Fact]
    public void ReportsMultipleMissingPropertiesForClassHeritageConstraint()
    {
        const string source = """
            class Base<T extends { a: string; b: string }> {}
            class Derived extends Base<{}> {}
            """ + "\n";

        Assert.Equal(
            [
                (
                    2,
                    28,
                    2739,
                    "Type '{}' is missing the following properties from type '{ a: string; b: string; }': a, b"),
            ],
            CompileCheck(source, strict: false));
    }

    [Fact]
    public void KeepsTs2344HeadForNonAugmentingDerivedClassConstraint()
    {
        const string source = """
            class Linked<T extends { self: T }> {}
            class GoodLinked extends Linked<GoodLinked> {}
            """ + "\n";

        var diagnostic = Assert.Single(CompileCheck(source, strict: false));
        Assert.Equal((2, 33, 2344), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.StartsWith(
            "Type 'GoodLinked' does not satisfy the constraint '{ self: GoodLinked; }'.",
            diagnostic.Message);
    }

    [Fact]
    public void KeepsTs2344HeadForMergedClassInterfaceBase()
    {
        const string source = """
            interface Base { a: string; }
            class X {}
            interface X extends Base {}
            class Need<T extends { missing: string }> {}
            let v: Need<X>;
            """ + "\n";

        var diagnostic = Assert.Single(CompileCheck(source, strict: false));
        Assert.Equal((5, 13, 2344), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.StartsWith(
            "Type 'X' does not satisfy the constraint '{ missing: string; }'.",
            diagnostic.Message);
    }

    [Fact]
    public void KeepsTs2344HeadForQualifiedBaseAcrossDuplicateNames()
    {
        const string source = """
            namespace A {
                export class Link<T extends { self: T }> {}
            }
            namespace B {
                export class Link<T extends { self: T }> { marker = 1; }
            }
            class Y extends A.Link<Y> {}
            """ + "\n";

        var diagnostic = Assert.Single(CompileCheck(source, strict: false));
        Assert.Equal((7, 24, 2344), (diagnostic.Line, diagnostic.Column, diagnostic.Code));
        Assert.StartsWith(
            "Type 'Y' does not satisfy the constraint '{ self: Y; }'.",
            diagnostic.Message);
    }

    [Fact]
    public void ReportsTs2741ForIndexedMergedThislessAndMultiBaseDerivedTypes()
    {
        const string source = """
            class Base { a: string = ""; }
            interface BaseInterface { a: string; }
            interface Bowl<T extends { missing: string }> {}

            class IndexedDerived extends Base { [key: string]: unknown; }
            let indexed: Bowl<IndexedDerived>;

            class MergedIndex {}
            interface MergedIndex extends Base { [key: string]: unknown; }
            let mergedIndex: Bowl<MergedIndex>;

            interface EmptyInterfaceDerived extends BaseInterface {}
            let emptyInterfaceDerived: Bowl<EmptyInterfaceDerived>;

            class MemberMerged extends Base {}
            interface MemberMerged { extra: string; }
            let memberMerged: Bowl<MemberMerged>;

            interface TwoBasesMergedInterface { a: string; }
            class TwoBasesMerged extends Base {}
            interface TwoBasesMerged extends TwoBasesMergedInterface {}
            let twoBasesMerged: Bowl<TwoBasesMerged>;
            """ + "\n";

        static string Missing(string name) =>
            $"Property 'missing' is missing in type '{name}' but required in type '{{ missing: string; }}'.";

        Assert.Equal(
            [
                (6, 19, 2741, Missing("IndexedDerived")),
                (10, 23, 2741, Missing("MergedIndex")),
                (13, 33, 2741, Missing("EmptyInterfaceDerived")),
                (17, 24, 2741, Missing("MemberMerged")),
                (22, 26, 2741, Missing("TwoBasesMerged")),
            ],
            CompileCheck(source, strict: false));
    }

    [Fact]
    public void KeepsTs2344HeadForNonAugmentingStaticAndSelfReferentialDerivedTypes()
    {
        const string source = """
            class Base { a: string = ""; }
            interface BaseInterface { a: string; }
            interface SelfBase { next: this; }
            interface Bowl<T extends { missing: string }> {}

            class EmptyDerived extends Base {}
            let emptyDerived: Bowl<EmptyDerived>;

            class StaticOnlyDerived extends Base { static extra = 1; }
            let staticOnlyDerived: Bowl<StaticOnlyDerived>;

            class StaticIndexDerived extends Base { static [key: string]: unknown; }
            let staticIndexDerived: Bowl<StaticIndexDerived>;

            class MergedEmpty {}
            interface MergedEmpty extends BaseInterface {}
            let mergedEmpty: Bowl<MergedEmpty>;

            interface EmptySelfDerived extends SelfBase {}
            let emptySelfDerived: Bowl<EmptySelfDerived>;

            interface InterfaceFromClass extends Base {}
            let interfaceFromClass: Bowl<InterfaceFromClass>;
            """ + "\n";

        static string Head(string name) =>
            $"Type '{name}' does not satisfy the constraint '{{ missing: string; }}'.";
        static string FirstLine(string message) => message.Split('\n')[0];

        Assert.Equal(
            [
                (7, 24, 2344, Head("EmptyDerived")),
                (10, 29, 2344, Head("StaticOnlyDerived")),
                (13, 30, 2344, Head("StaticIndexDerived")),
                (17, 23, 2344, Head("MergedEmpty")),
                (20, 28, 2344, Head("EmptySelfDerived")),
                (23, 30, 2344, Head("InterfaceFromClass")),
            ],
            CompileCheck(source, strict: false)
                .Select(static diagnostic =>
                    (diagnostic.Line, diagnostic.Column, diagnostic.Code, FirstLine(diagnostic.Message)))
                .ToArray());
    }

    [Fact]
    public void ReportsTs2741ForDirectGenericDerivedConstraintArguments()
    {
        const string source = """
            interface BaseInterface { a: string; }
            class BaseClass { a: string = ""; }
            interface Bowl<T extends { missing: string }> {}
            interface GenericInterfaceDerived<T> extends BaseInterface {}
            class GenericClassDerived<T> extends BaseClass {}
            interface GenericDefault<T = string> extends BaseInterface {}
            class GenericDefaultClass<T = string> extends BaseClass {}
            let genericInterface: Bowl<GenericInterfaceDerived<string>>;
            let genericClass: Bowl<GenericClassDerived<string>>;
            let genericDefaultInterface: Bowl<GenericDefault>;
            let genericDefaultClass: Bowl<GenericDefaultClass>;
            """ + "\n";

        static string Missing(string name) =>
            $"Property 'missing' is missing in type '{name}' but required in type '{{ missing: string; }}'.";

        Assert.Equal(
            [
                (8, 28, 2741, Missing("GenericInterfaceDerived<string>")),
                (9, 24, 2741, Missing("GenericClassDerived<string>")),
                (10, 35, 2741, Missing("GenericDefault<string>")),
                (11, 31, 2741, Missing("GenericDefaultClass<string>")),
            ],
            CompileCheck(source, strict: false));
    }

    [Fact]
    public void KeepsTs2344ForAliasedConstraintArgumentsAndSuppressesDirectPlainInstantiation()
    {
        const string source = """
            class Plain<T> {}
            type Alias = Plain<string>;
            type GenericAlias<T> = Plain<T>;
            type ChainedAlias = Alias;
            class Base<T extends { missing: string }> {}
            interface Need<T extends { missing: string }> {}

            let direct: Need<Plain<string>>;
            let alias: Need<Alias>;
            let parenthesized: Need<(Alias)>;
            let genericAlias: Need<GenericAlias<number>>;
            let chainedAlias: Need<ChainedAlias>;
            class DirectDerived extends Base<Plain<string>> {}
            class AliasDerived extends Base<Alias> {}
            """ + "\n";

        static string Missing(string name) =>
            $"Property 'missing' is missing in type '{name}' but required in type '{{ missing: string; }}'.";

        var diagnostics = CompileCheck(source, strict: false);
        Assert.Equal(
            [
                (8, 18, 2741),
                (9, 17, 2344),
                (10, 25, 2344),
                (11, 24, 2344),
                (12, 24, 2344),
                (13, 34, 2741),
                (14, 33, 2344),
            ],
            diagnostics
                .Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code))
                .ToArray());
        Assert.Equal(Missing("Plain<string>"), diagnostics[0].Message);
        Assert.Equal(Missing("Plain<string>"), diagnostics[5].Message);
        Assert.All(
            new[] { diagnostics[1], diagnostics[2], diagnostics[3], diagnostics[4], diagnostics[6] },
            static diagnostic => Assert.StartsWith(
                "Type '", diagnostic.Message));
    }

    [Fact]
    public void ChecksResolvedHeritageArgumentsOnceWithoutProjectDiagnosticNormalization()
    {
        const string source = """
            class Base<T> {}
            class Derived extends Base<Missing> {}
            class Outer<T> {}
            class Inner {}
            class NestedDerived extends Outer<Inner<number>> {}
            class Bounded<T extends { a: string; b: string }> {}
            class BoundedDerived extends Bounded<{}> {}
            class Valid extends Base<string> {}
            """ + "\n";

        var diagnostics = CheckWithoutProjectDedup(source);
        var text = SourceText.FromString(source);
        Assert.Equal(
            new (int Line, int Column, int Code, string Message)[]
            {
                (2, 28, 2304, "Cannot find name 'Missing'."),
                (5, 35, 2315, "Type 'Inner' is not generic."),
                (7, 38, 2739, "Type '{}' is missing the following properties from type '{ a: string; b: string; }': a, b"),
            },
            diagnostics
                .Select(diagnostic =>
                {
                    var position = text.GetLinePosition(diagnostic.Span.Start);
                    return (
                        Line: position.Line + 1,
                        Column: position.Character + 1,
                        Code: diagnostic.Code,
                        Message: diagnostic.Message);
                })
                .ToArray());
    }

    [Fact]
    public void KeepsTs2314ForGenericHeritageArgumentCountMismatch()
    {
        const string source = """
            class Generic<T> {}
            class MissingArgument extends Generic {}
            """ + "\n";

        var diagnostics = CheckWithoutProjectDedup(source);
        var text = SourceText.FromString(source);
        var diagnostic = Assert.Single(diagnostics);
        var position = text.GetLinePosition(diagnostic.Span.Start);
        Assert.Equal(
            (2, 31, 2314, "Generic type 'Generic<T>' requires 1 type argument(s)."),
            (position.Line + 1, position.Character + 1, diagnostic.Code, diagnostic.Message));
    }

    [Fact]
    public void SkipsNonConstructorHeritageAndKeepsConstructorHeritageAssignability()
    {
        const string source = """
            interface I { x: string; }
            class ExtendsInterface extends I { x: number = 0; }

            class Base { x: string = ""; }
            class ExtendsClass extends Base { x: number = 0; }

            declare const CtorBase: new () => I;
            class ExtendsCtor extends CtorBase { x: number = 0; }

            declare namespace N {
                interface I { x: string; }
                const CtorBase: new () => I;
                class ClassBase { x: string; }
            }
            class ExtendsNamespaceInterface extends N.I { x: number = 0; }
            class ExtendsNamespaceCtor extends N.CtorBase { x: number = 0; }
            class ExtendsNamespaceClass extends N.ClassBase { x: number = 0; }
            """ + "\n";

        var diagnostics = CompileCheck(source, strict: false);
        Assert.Equal(
            [
                (5, 35, 2416),
                (8, 38, 2416),
                (16, 49, 2416),
                (17, 51, 2416),
            ],
            diagnostics
                .Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code))
                .ToArray());
    }

    private static IReadOnlyList<Diagnostic> CheckWithoutProjectDedup(string source)
    {
        var diagnostics = new DiagnosticBag();
        var syntax = Parser.ParseSourceFile(SourceText.FromString(source), diagnostics);
        var model = new Checker(syntax, diagnostics).Check();
        return model.Diagnostics.Diagnostics;
    }

    private static (int Line, int Column, int Code, string Message)[] CompileCheck(
        string source,
        bool strict)
    {
        var config = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["compilerOptions"] = new Dictionary<string, object?>
            {
                ["target"] = "es2015",
                ["strict"] = strict,
                ["noEmit"] = true,
                ["skipDefaultLibCheck"] = true,
                ["noErrorTruncation"] = true,
            },
            ["files"] = new[] { "index.ts" },
        });
        var directory = Path.Combine(Path.GetTempPath(), "typescriptcs-class-heritage", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, "tsconfig.json"), config);
            File.WriteAllText(Path.Combine(directory, "index.ts"), source);
            var result = Compiler.CompileProject(ProjectLoader.Load(directory), emit: false);
            return result.Diagnostics
                .OrderBy(static diagnostic => diagnostic.FilePath, StringComparer.Ordinal)
                .ThenBy(static diagnostic => diagnostic.Span.Start)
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
