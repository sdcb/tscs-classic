namespace TypeScriptCS.Tests;

public sealed class InstanceofInheritanceRegressionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MixedInterfaceHeritageNarrowsClassBaseAcrossDirectTransitiveIntersectionAndMergedDeclarations(bool strict)
    {
        var diagnostics = TestCompiler.CompileDiagnostics("""
            class Root {
              root = 1;
            }
            class Base extends Root {
              base = 1;
            }
            interface Direct extends Base {
              extra: number;
            }
            interface Transitive extends Direct {
              more: number;
            }

            declare let single: Direct;
            if (single instanceof Base) {
              const retained: Direct = single;
              const base: number = single.base;
              void retained;
              void base;
            } else {
              const impossible: never = single;
              void impossible;
            }

            declare let directUnion: Direct | string;
            if (directUnion instanceof Base) {
              const retained: Direct = directUnion;
              const extra: number = directUnion.extra;
              void retained;
              void extra;
            } else {
              const retained: string = directUnion;
              void retained;
            }

            declare let rootUnion: Direct | string;
            if (rootUnion instanceof Root) {
              const retained: Direct = rootUnion;
              const root: number = rootUnion.root;
              void retained;
              void root;
            } else {
              const retained: string = rootUnion;
              void retained;
            }

            declare let transitiveUnion: Transitive | boolean;
            if (transitiveUnion instanceof Base) {
              const retained: Transitive = transitiveUnion;
              const more: number = transitiveUnion.more;
              void retained;
              void more;
            } else {
              const retained: boolean = transitiveUnion;
              void retained;
            }

            interface OtherInterface {
              other: string;
            }
            type BaseAndOtherInterface = Base & OtherInterface;
            interface ViaIntersection extends BaseAndOtherInterface {
              via: boolean;
            }

            declare let intersectionUnion: ViaIntersection | number;
            if (intersectionUnion instanceof Base) {
              const retained: ViaIntersection = intersectionUnion;
              const via: boolean = intersectionUnion.via;
              void retained;
              void via;
            } else {
              const retained: number = intersectionUnion;
              void retained;
            }

            interface SplitInterface<T> {
              split: T;
            }
            interface SplitInterface<T> extends Base {
              splitExtra: T;
            }

            declare let splitUnion: SplitInterface<number> | string;
            if (splitUnion instanceof Base) {
              const retained: SplitInterface<number> = splitUnion;
              const extra: number = splitUnion.splitExtra;
              void retained;
              void extra;
            } else {
              const retained: string = splitUnion;
              void retained;
            }

            class OtherBase {
              other = 1;
            }
            interface Merged extends Base {
              mergedInterface: number;
            }
            class Merged extends OtherBase {
              mergedClass = 1;
            }

            declare let mergedClassUnion: Merged | boolean;
            if (mergedClassUnion instanceof OtherBase) {
              const retained: Merged = mergedClassUnion;
              const other: number = mergedClassUnion.other;
              void retained;
              void other;
            } else {
              const retained: boolean = mergedClassUnion;
              void retained;
            }

            declare let mergedInterfaceUnion: Merged | string;
            if (mergedInterfaceUnion instanceof Base) {
              const retained: Merged = mergedInterfaceUnion;
              const base: number = mergedInterfaceUnion.base;
              void retained;
              void base;
            } else {
              const retained: string = mergedInterfaceUnion;
              void retained;
            }
            """, strict: strict);

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GenericClassAndInterfaceHeritageUseDeclarationIdentityAcrossTypeArguments(bool strict)
    {
        var diagnostics = TestCompiler.CompileDiagnostics("""
            class GenericBase<T> {
              value!: T;
            }
            class GenericDerived<T> extends GenericBase<T> {
              derived!: T;
            }
            interface GenericDerivedInterface<T> extends GenericBase<T> {
              extra: T;
            }
            interface GenericTransitive<T> extends GenericDerivedInterface<T> {
              more: T;
            }

            declare let derivedUnion: GenericDerived<number> | string;
            if (derivedUnion instanceof GenericBase) {
              const retained: GenericDerived<number> = derivedUnion;
              const value: number = derivedUnion.value;
              void retained;
              void value;
            } else {
              const retained: string = derivedUnion;
              void retained;
            }

            declare let interfaceUnion: GenericDerivedInterface<number> | string;
            if (interfaceUnion instanceof GenericBase) {
              const retained: GenericDerivedInterface<number> = interfaceUnion;
              const extra: number = interfaceUnion.extra;
              void retained;
              void extra;
            } else {
              const retained: string = interfaceUnion;
              void retained;
            }

            declare let transitiveUnion: GenericTransitive<number> | boolean;
            if (transitiveUnion instanceof GenericBase) {
              const retained: GenericTransitive<number> = transitiveUnion;
              const more: number = transitiveUnion.more;
              void retained;
              void more;
            } else {
              const retained: boolean = transitiveUnion;
              void retained;
            }

            declare const BaseNumberCtor: new () => GenericBase<number>;
            declare let genericInterfaceUnion: GenericDerivedInterface<number> | boolean;
            if (genericInterfaceUnion instanceof BaseNumberCtor) {
              const retained: GenericDerivedInterface<number> = genericInterfaceUnion;
              const extra: number = genericInterfaceUnion.extra;
              void retained;
              void extra;
            } else {
              const retained: boolean = genericInterfaceUnion;
              void retained;
            }

            type GenericAlias<T> = GenericBase<T>;
            interface ViaGenericAlias<T> extends GenericAlias<T> {
              aliasExtra: T;
            }

            declare let aliasUnion: ViaGenericAlias<number> | string;
            if (aliasUnion instanceof GenericBase) {
              const retained: ViaGenericAlias<number> = aliasUnion;
              const extra: number = aliasUnion.aliasExtra;
              void retained;
              void extra;
            } else {
              const retained: string = aliasUnion;
              void retained;
            }

            // Go's hasBaseType compares target declarations, so type arguments do not block
            // an otherwise declared inheritance edge for instanceof narrowing.
            declare let mismatchedArgs: GenericDerivedInterface<string> | boolean;
            if (mismatchedArgs instanceof BaseNumberCtor) {
              const retained: GenericDerivedInterface<string> = mismatchedArgs;
              const extra: string = mismatchedArgs.extra;
              void retained;
              void extra;
            } else {
              const retained: boolean = mismatchedArgs;
              void retained;
            }
            """, strict: strict);

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StructuralLookalikesAndImplementedInterfacesRemainUnrelated(bool strict)
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithLineCode("""
            class ShapeA {
              value = 1;
            }
            class ShapeB {
              value = 1;
            }
            declare let classes: ShapeA | ShapeB;
            if (classes instanceof ShapeB) {
              const classTrue: never = classes;
            } else {
              const classFalse: never = classes;
            }

            interface InterfaceA {
              value: number;
            }
            interface InterfaceB {
              value: number;
            }
            declare const InterfaceBCtor: new () => InterfaceB;
            declare let interfaces: InterfaceA | InterfaceB;
            if (interfaces instanceof InterfaceBCtor) {
              const interfaceTrue: never = interfaces;
            } else {
              const interfaceFalse: never = interfaces;
            }

            interface Contract {
              id: number;
            }
            class Impl implements Contract {
              id = 1;
            }
            declare const ContractCtor: new () => Contract;
            declare let implemented: Impl | Contract;
            if (implemented instanceof ContractCtor) {
              const implementedTrue: never = implemented;
            } else {
              const implementedFalse: never = implemented;
            }
            """, strict: strict);

        Assert.Equal(
            [
                (9, 2322, "Type 'ShapeB' is not assignable to type 'never'."),
                (11, 2322, "Type 'ShapeA' is not assignable to type 'never'."),
                (23, 2322, "Type 'InterfaceB' is not assignable to type 'never'."),
                (25, 2322, "Type 'InterfaceA' is not assignable to type 'never'."),
                (37, 2322, "Type 'Contract' is not assignable to type 'never'."),
                (39, 2322, "Type 'Impl' is not assignable to type 'never'."),
            ],
            diagnostics);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StructurallyIdenticalDerivedInterfaceKeepsDirectionalNarrowing(bool strict)
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithLineCode("""
            interface Marker {
              marker: number;
            }
            interface EmptyDerived extends Marker {}
            declare const EmptyDerivedCtor: new () => EmptyDerived;
            declare let markerUnion: Marker | EmptyDerived;
            if (markerUnion instanceof EmptyDerivedCtor) {
              const impossibleTrue: never = markerUnion;
              void impossibleTrue;
            } else {
              const impossibleFalse: never = markerUnion;
              void impossibleFalse;
            }
            """, strict: strict);

        Assert.Equal(
            [
                (8, 2322, "Type 'EmptyDerived' is not assignable to type 'never'."),
                (11, 2322, "Type 'Marker' is not assignable to type 'never'."),
            ],
            diagnostics);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ObjectInstanceofKeepsDeclaredObjectAndObjectKeywordDerived(bool strict)
    {
        var diagnostics = TestCompiler.CompileDiagnostics("""
            interface EmptyNamed {}

            declare let emptyNamed: EmptyNamed;
            if (emptyNamed instanceof Object) {
              const retained: EmptyNamed = emptyNamed;
              void retained;
            } else {
              const impossible: never = emptyNamed;
              void impossible;
            }

            declare let objectKeyword: object;
            if (objectKeyword instanceof Object) {
              const retained: object = objectKeyword;
              void retained;
            } else {
              const impossible: never = objectKeyword;
              void impossible;
            }

            declare let keywordUnion: boolean | object;
            if (keywordUnion instanceof Object) {
              const retained: object = keywordUnion;
              void retained;
            } else {
              const retained: boolean = keywordUnion;
              void retained;
            }
            """, strict: strict);

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ObjectInstanceofEmptyAnonymousAndPrimitiveRetainGoDiagnostics(bool strict)
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithLineCode("""
            declare let emptyAnonymous: {};
            if (emptyAnonymous instanceof Object) {
              const trueType: never = emptyAnonymous;
            } else {
              const falseType: never = emptyAnonymous;
            }

            declare let primitive: boolean;
            if (primitive instanceof Object) {
              const trueType: never = primitive;
            } else {
              const falseType: never = primitive;
            }
            """, strict: strict);

        Assert.Equal(
            [
                (3, 2322, "Type 'Object' is not assignable to type 'never'."),
                (5, 2322, "Type '{}' is not assignable to type 'never'."),
                (9, 2358, "The left-hand side of an 'instanceof' expression must be of type 'any', an object type or a type parameter."),
                (10, 2322, "Type 'boolean' is not assignable to type 'never'."),
                (12, 2322, "Type 'boolean' is not assignable to type 'never'."),
            ],
            diagnostics);
    }
}
