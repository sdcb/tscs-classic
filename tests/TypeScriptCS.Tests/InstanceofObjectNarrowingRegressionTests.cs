namespace TypeScriptCS.Tests;

public sealed class InstanceofObjectNarrowingRegressionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RoutingObjectInstanceofPatternKeepsBooleanBranchAndObjectAssertion(bool strict)
    {
        var diagnostics = TestCompiler.CompileDiagnostics("""
            interface ValidatorOptions {
              whitelist?: boolean;
            }
            interface ValidationOptions {
              each?: boolean;
            }
            interface ParamMetadata {
              validate?: boolean | ValidatorOptions;
            }
            declare const paramMetadata: ParamMetadata;
            declare const enableValidation: boolean;

            const isValidationEnabled =
              paramMetadata.validate instanceof Object ||
              paramMetadata.validate === true ||
              (enableValidation === true && paramMetadata.validate !== false);

            declare const options: { validation?: boolean | ValidatorOptions };
            if (options.validation instanceof Object) {
              const validationOptions = options.validation as ValidationOptions;
              void validationOptions;
            }
            void isValidationEnabled;
            """, strict: strict);

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ObjectInstanceofSeparatesPrimitiveUnionsAndShadowedConstructors(bool strict)
    {
        var diagnostics = TestCompiler.CompileDiagnostics("""
            interface AllOptional {
              value?: boolean;
            }
            interface Empty {}
            class LocalObject {
              local = 1;
            }
            namespace Shadowed {
              export class Object {
                nested = 2;
              }
            }

            declare let optionalUnion: boolean | AllOptional;
            if (optionalUnion instanceof Object) {
              const narrowed: AllOptional = optionalUnion;
              const value: boolean | undefined = optionalUnion.value;
              void narrowed;
              void value;
            } else {
              const narrowed: boolean = optionalUnion;
              void narrowed;
            }

            declare let emptyNamedUnion: boolean | Empty;
            if (emptyNamedUnion instanceof Object) {
              const narrowed: Empty = emptyNamedUnion;
              void narrowed;
            } else {
              const narrowed: boolean = emptyNamedUnion;
              void narrowed;
            }

            declare let anonymousUnion: boolean | { value: boolean };
            if (anonymousUnion instanceof Object) {
              const narrowed: { value: boolean } = anonymousUnion;
              const value: boolean = anonymousUnion.value;
              void narrowed;
              void value;
            } else {
              const narrowed: boolean = anonymousUnion;
              void narrowed;
            }

            declare let nullishUnion: null | undefined | AllOptional;
            if (nullishUnion instanceof Object) {
              const narrowed: AllOptional = nullishUnion;
              void narrowed;
            } else {
              const narrowed: null | undefined = nullishUnion;
              void narrowed;
            }

            declare const OtherCtor: new () => AllOptional;
            declare let constructorUnion: boolean | AllOptional;
            if (constructorUnion instanceof OtherCtor) {
              const narrowed: AllOptional = constructorUnion;
              void narrowed;
            } else {
              const narrowed: boolean = constructorUnion;
              void narrowed;
            }

            declare let localUnion: boolean | LocalObject;
            if (localUnion instanceof LocalObject) {
              const narrowed: LocalObject = localUnion;
              const local: number = localUnion.local;
              void narrowed;
              void local;
            } else {
              const narrowed: boolean = localUnion;
              void narrowed;
            }

            declare let shadowedUnion: boolean | Shadowed.Object;
            if (shadowedUnion instanceof Shadowed.Object) {
              const narrowed: Shadowed.Object = shadowedUnion;
              const nested: number = shadowedUnion.nested;
              void narrowed;
              void nested;
            } else {
              const narrowed: boolean = shadowedUnion;
              void narrowed;
            }

            declare let functionUnion: boolean | (() => void);
            if (functionUnion instanceof Function) {
              const narrowed: () => void = functionUnion;
              void narrowed;
            } else {
              const narrowed: boolean = functionUnion;
              void narrowed;
            }
            """, strict: strict);

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ObjectInstanceofRetainsOnlyTheObjectMemberOfAnAllPrimitiveUnion(bool strict)
    {
        var diagnostics = TestCompiler.CompileDiagnostics("""
            interface Marker {
              marker: string;
            }

            declare let value:
              | string
              | number
              | boolean
              | symbol
              | bigint
              | null
              | undefined
              | Marker;

            if (value instanceof Object) {
              const narrowed: Marker = value;
              const marker: string = value.marker;
              void narrowed;
              void marker;
            } else {
              const narrowed: string | number | boolean | symbol | bigint | null | undefined = value;
              void narrowed;
            }
            """, strict: strict);

        Assert.Empty(diagnostics);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GenuineObjectInstanceofMismatchesStillProduceDiagnostics(bool strict)
    {
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions("""
            interface AllOptional {
              value?: boolean;
            }
            interface ValidationOptions {
              each?: boolean;
            }

            declare let value: boolean | AllOptional;
            if (value instanceof Object) {
              const accepted = value as ValidationOptions;
              const intentional = value === true;
              void accepted;
              void intentional;
            } else {
              const rejected = value as ValidationOptions;
              void rejected;
            }

            declare let only: AllOptional;
            if (only instanceof Object) {
              const stillNoOverlap = only === true;
              void stillNoOverlap;
            }
            """, strict: strict);

        Assert.Equal(
            [(11, 23, 2367), (15, 20, 2352), (21, 26, 2367)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());
        Assert.Contains("'AllOptional'", diagnostics[0].Message);
        Assert.Contains("Conversion of type 'boolean' to type 'ValidationOptions'", diagnostics[1].Message);
        Assert.Contains("'AllOptional'", diagnostics[2].Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LocalObjectClassShadowingUsesTheLocalConstructorIdentity(bool strict)
    {
        var diagnostics = TestCompiler.CompileDiagnostics("""
            function outer() {
              class Object {
                local = 1;
              }
              class Other {
                other = 2;
              }

              function inspectPrimitive(value: boolean | Object) {
                if (value instanceof Object) {
                  const narrowed: Object = value;
                  const local: number = value.local;
                  void narrowed;
                  void local;
                } else {
                  const narrowed: boolean = value;
                  void narrowed;
                }
              }

              function inspectObjects(value: Other | Object) {
                if (value instanceof Object) {
                  const narrowed: Object = value;
                  const local: number = value.local;
                  void narrowed;
                  void local;
                } else {
                  const narrowed: Other = value;
                  const other: number = value.other;
                  void narrowed;
                  void other;
                }
              }

              void inspectPrimitive;
              void inspectObjects;
            }
            void outer;
            """, strict: strict);

        Assert.Empty(diagnostics);
    }
}
