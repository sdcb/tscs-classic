using TypeScriptCS.Compilation;

namespace TypeScriptCS.Tests;

public sealed class MappedTypeConcreteKeyOfModifierRegressionTests
{
    [Fact]
    public void ConcreteKeyOfMappedTypePreservesModifiersWithoutBroadeningOtherMappedForms()
    {
        const string source = """
            interface Source {
              required: string
              optional?: string
              readonly requiredRo: string
              readonly optionalRo?: string
            }

            type Copied = { [K in keyof Source]: [string, string] }
            declare let copied: Copied
            copied.required = ['a', 'b']
            copied.optional = ['a', 'b']
            copied.requiredRo = ['a', 'b']
            copied.optionalRo = ['a', 'b']
            const copiedOk: Copied = { required: ['a', 'b'], requiredRo: ['a', 'b'] }
            const copiedMissing: Copied = { required: ['a', 'b'] }

            type RequiredCopy = { [K in keyof Source]-?: [string, string] }
            const requiredMissing: RequiredCopy = { required: ['a', 'b'], requiredRo: ['a', 'b'] }

            type MutableCopy = { -readonly [K in keyof Source]: [string, string] }
            declare let mutableCopy: MutableCopy
            mutableCopy.requiredRo = ['a', 'b']

            type Plain = { [K in 'required' | 'optional']: [string, string] }
            const plainMissing: Plain = { required: ['a', 'b'] }

            type StringIndex = { [K in keyof Record<string, number>]: string }
            const stringIndex: StringIndex = {}

            type NumberIndex = { [K in keyof { [x: number]: string }]: boolean }
            const numberIndex: NumberIndex = {}

            type Remapped = { [K in keyof Source as `get${Capitalize<K & string>}`]: [string, string] }
            declare let remapped: Remapped
            remapped.getRequiredRo = ['a', 'b']
            const remappedMissing: Remapped = { getRequired: ['a', 'b'], getRequiredRo: ['a', 'b'] }

            type ExplicitReadonly = { readonly [K in keyof Source]: [string, string] }
            declare let explicitReadonly: ExplicitReadonly
            explicitReadonly.required = ['a', 'b']

            type ExplicitOptional = { [K in keyof Source]?: [string, string] }
            const explicitOptional: ExplicitOptional = {}
            """;

        Assert.Equal(
            [
                (12, 8, 2540, "Cannot assign to 'requiredRo' because it is a read-only property."),
                (13, 8, 2540, "Cannot assign to 'optionalRo' because it is a read-only property."),
                (15, 7, 2741, "Property 'requiredRo' is missing in type '{ required: [string, string]; }' but required in type 'Copied'."),
                (18, 7, 2739, "Type '{ required: [string, string]; requiredRo: [string, string]; }' is missing the following properties from type 'RequiredCopy': optional, optionalRo"),
                (25, 7, 2741, "Property 'optional' is missing in type '{ required: [string, string]; }' but required in type 'Plain'."),
                (35, 10, 2540, "Cannot assign to 'getRequiredRo' because it is a read-only property."),
                (40, 18, 2540, "Cannot assign to 'required' because it is a read-only property."),
            ],
            CompileCheck(source));
    }

    [Fact]
    public void DirectKeyOfModifierSourceRejectsConcreteAliasAndCoversInstantiationsAndIndexes()
    {
        const string source = """
            type Source = { readonly maybe?: string }
            type Keys = keyof Source
            type AliasMapped = { [K in Keys]: number }

            declare let aliasMapped: AliasMapped
            aliasMapped.maybe = 1

            const aliasMissing: AliasMapped = {}

            interface Box<T> {
              readonly maybe?: T
            }
            type Instantiated = { [K in keyof Box<string>]: number }

            declare let instantiated: Instantiated
            instantiated.maybe = 1

            const instantiatedOk: Instantiated = {}

            type StringIndex = { readonly [x: string]: number }
            type MappedString = { [K in keyof StringIndex]: string }
            declare let mappedString: MappedString
            mappedString['x'] = 's'

            type NumberIndex = { readonly [x: number]: number }
            type MappedNumber = { [K in keyof NumberIndex]: string }
            declare let mappedNumber: MappedNumber
            mappedNumber[0] = 's'
            """;

        Assert.Equal(
            [
                (8, 7, 2741, "Property 'maybe' is missing in type '{}' but required in type 'AliasMapped'."),
                (16, 14, 2540, "Cannot assign to 'maybe' because it is a read-only property."),
                (23, 1, 2542, "Index signature in type 'MappedString' only permits reading."),
                (28, 1, 2542, "Index signature in type 'MappedNumber' only permits reading."),
            ],
            CompileCheck(source));
    }

    [Fact]
    public void IntersectionModifierSourceUsesSyntheticAggregatePropertyFlags()
    {
        const string source = """
            type ReadonlyA = { readonly x: string }
            type MutableB = { x: string }
            type MutableX = { [K in keyof (ReadonlyA & MutableB)]: number }
            declare let mutableX: MutableX
            mutableX.x = 1

            type ReadonlyB = { readonly x: string }
            type ReadonlyX = { [K in keyof (ReadonlyA & ReadonlyB)]: number }
            declare let readonlyX: ReadonlyX
            readonlyX.x = 1

            type OptionalA = { x?: string }
            type RequiredB = { x: string }
            type RequiredX = { [K in keyof (OptionalA & RequiredB)]: number }
            declare let requiredX: RequiredX
            requiredX.x = 1
            const requiredMissing: RequiredX = {}

            type OptionalB = { x?: string }
            type OptionalX = { [K in keyof (OptionalA & OptionalB)]: number }
            declare let optionalX: OptionalX
            optionalX.x = 1
            const optionalMissing: OptionalX = {}
            """;

        Assert.Equal(
            [
                (10, 11, 2540, "Cannot assign to 'x' because it is a read-only property."),
                (17, 7, 2741, "Property 'x' is missing in type '{}' but required in type 'RequiredX'."),
            ],
            CompileCheck(source));
    }

    [Fact]
    public void ProjectedIndexModifiersRequireKeyOfConstraintOrExplicitMappedModifier()
    {
        const string source = """
            type Source = { readonly [key: string]: number }

            type ProjectedString = { [P in string]: Source[P] }
            declare let projectedString: ProjectedString
            projectedString['x'] = 1

            type ProjectedNumber = { [P in number]: Source[P] }
            declare let projectedNumber: ProjectedNumber
            projectedNumber[0] = 1

            type ExplicitReadonly = { readonly [P in string]: Source[P] }
            declare let explicitReadonly: ExplicitReadonly
            explicitReadonly['x'] = 1

            type DirectKeyOf = { [P in keyof Source]: Source[P] }
            declare let directKeyOf: DirectKeyOf
            directKeyOf['x'] = 1

            type RemovedReadonly = { -readonly [P in keyof Source]: Source[P] }
            declare let removedReadonly: RemovedReadonly
            removedReadonly['x'] = 1
            """;

        Assert.Equal(
            [
                (13, 1, 2542, "Index signature in type 'ExplicitReadonly' only permits reading."),
                (17, 1, 2542, "Index signature in type 'DirectKeyOf' only permits reading."),
            ],
            CompileCheck(source));
    }

    [Fact]
    public void ArgumentKeyOfConstraintDoesNotSupplyModifierSourceWithoutDeclaredKeyOf()
    {
        const string source = """
            type Source = { readonly [key: string]: number }
            type Project<T, K extends PropertyKey> = { [P in K]: number }
            type Alias<T, K extends PropertyKey> = Project<T, K>
            declare function get<U, V extends keyof U>(): Alias<U, V>
            const indexById = get<Source, keyof Source>()
            indexById["x"] = 1
            indexById[1] = 1

            type OrderedProject<K extends PropertyKey, T> = { [P in K]: number }
            declare function getOrdered<V extends keyof U, U>(): OrderedProject<V, U>
            const ordered = getOrdered<keyof Source, Source>()
            ordered["x"] = 1

            type PropertySource = { readonly x?: string }
            type PropertyProject<T, K extends PropertyKey> = { [P in K]: number }
            declare function getProperty<U, V extends keyof U>(): PropertyProject<U, V>
            const property = getProperty<PropertySource, keyof PropertySource>()
            property.x = 1
            const missing: typeof property = {}
            """;

        Assert.Equal(
            [
                (19, 7, 2741, "Property 'x' is missing in type '{}' but required in type 'PropertyProject<PropertySource, \"x\">'."),
            ],
            CompileCheck(source));
    }

    private static (int Line, int Column, int Code, string Message)[] CompileCheck(string source) =>
        TestCompiler.CompileDiagnosticsWithPositions(
            source,
            target: "es2022",
            strict: true,
            noErrorTruncation: true,
            sortByFile: false);
}
