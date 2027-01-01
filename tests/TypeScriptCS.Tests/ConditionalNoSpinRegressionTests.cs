namespace TypeScriptCS.Tests;

public sealed class ConditionalNoSpinRegressionTests
{
    [Fact]
    public void DoesNotForceUnselectedRecursiveConditionalBranch()
    {
        const string source = """
            type A<S> = S extends { a: any } ? {} : { a: <T>(x?: T) => B<S & { a: T }> };
            type B<S> = A<S>;

            const f = <S, T>(x: S & { a: T }) => ({} as B<S & { a: T }>);
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es6"));
    }

    [Fact]
    public void PreservesSameKeyInstantiationGuard()
    {
        const string source = """
            type Loop<T> = T extends string ? Loop<T> : T;
            type X = Loop<string>;
            """;

        Assert.Equal(
            [(2, 10, 2589)],
            TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6", sortByFile: false)
                .Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code))
                .ToArray());
    }

    [Fact]
    public void GenericKeyofArrayAssertionsUseIndexConstraintForComparability()
    {
        const string source = """
            const fromStrings = <T>(values: string[]) => values as (keyof T)[];
            const toStrings = <T>(keys: (keyof T)[]) => keys as string[];
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(source, target: "es6"));
    }

    [Fact]
    public void MergedLibraryObjectKeysFailureUsesLaterDeclarationGroup()
    {
        const string source = """
            const keysOf = <T>(value: T) => Object.keys(value);
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnostics(source, target: "es6"));
        Assert.Equal(2769, diagnostic.Code);
        Assert.Contains("parameter of type 'object'.", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("parameter of type '{}'.", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReportsExpectedDiagnosticsForConditionalTypeDoesntSpinForever()
    {
        const string source = """
            // A *self-contained* demonstration of the problem follows...
            // Test this by running `tsc --target es6` on the command-line, rather than through another build tool such as Gulp, Webpack, etc.

            export enum PubSubRecordIsStoredInRedisAsA {
                redisHash = "redisHash",
                jsonEncodedRedisString = "jsonEncodedRedisString"
              }

              export interface PubSubRecord<NAME extends string, RECORD, IDENTIFIER extends Partial<RECORD>> {
                name: NAME;
                record: RECORD;
                identifier: IDENTIFIER;
                storedAs: PubSubRecordIsStoredInRedisAsA;
                maxMsToWaitBeforePublishing: number;
              }

              type NameFieldConstructor<SO_FAR> =
                SO_FAR extends {name: any} ? {} : {
                  name: <TYPE>(t?: TYPE) => BuildPubSubRecordType<SO_FAR & {name: TYPE}>
                }

              const buildNameFieldConstructor = <SO_FAR>(soFar: SO_FAR) => (
                "name" in soFar ? {} : {
                  name: <TYPE>(instance: TYPE = undefined) =>
                    buildPubSubRecordType(Object.assign({}, soFar, {name: instance as TYPE}) as SO_FAR & {name: TYPE}) as BuildPubSubRecordType<SO_FAR & {name: TYPE}>
                }
              );

              type StoredAsConstructor<SO_FAR> =
                SO_FAR extends {storedAs: any} ? {} : {
                  storedAsJsonEncodedRedisString: () => BuildPubSubRecordType<SO_FAR & {storedAs: PubSubRecordIsStoredInRedisAsA.jsonEncodedRedisString}>;
                  storedRedisHash: () => BuildPubSubRecordType<SO_FAR & {storedAs: PubSubRecordIsStoredInRedisAsA.redisHash}>;
                }

              const buildStoredAsConstructor = <SO_FAR>(soFar: SO_FAR) => (
                "storedAs" in soFar ? {} : {
                  storedAsJsonEncodedRedisString: () =>
                    buildPubSubRecordType(Object.assign({}, soFar, {storedAs: PubSubRecordIsStoredInRedisAsA.jsonEncodedRedisString})) as
                      BuildPubSubRecordType<SO_FAR & {storedAs: PubSubRecordIsStoredInRedisAsA.jsonEncodedRedisString}>,
                  storedAsRedisHash: () =>
                    buildPubSubRecordType(Object.assign({}, soFar, {storedAs: PubSubRecordIsStoredInRedisAsA.redisHash})) as
                      BuildPubSubRecordType<SO_FAR & {storedAs: PubSubRecordIsStoredInRedisAsA.redisHash}>,
                }
              );

              type IdentifierFieldConstructor<SO_FAR> =
                SO_FAR extends {identifier: any} ? {} :
                SO_FAR extends {record: any} ? {
                  identifier: <TYPE extends Partial<SO_FAR["record"]>>(t?: TYPE) => BuildPubSubRecordType<SO_FAR & {identifier: TYPE}>
                } : {}

              const buildIdentifierFieldConstructor = <SO_FAR>(soFar: SO_FAR) => (
                "identifier" in soFar || (!("record" in soFar)) ? {} : {
                  identifier: <TYPE>(instance: TYPE = undefined) =>
                    buildPubSubRecordType(Object.assign({}, soFar, {identifier: instance as TYPE}) as SO_FAR & {identifier: TYPE}) as BuildPubSubRecordType<SO_FAR & {identifier: TYPE}>
                }
              );

              type RecordFieldConstructor<SO_FAR> =
                SO_FAR extends {record: any} ? {} : {
                  record: <TYPE>(t?: TYPE) => BuildPubSubRecordType<SO_FAR & {record: TYPE}>
                }

              const buildRecordFieldConstructor = <SO_FAR>(soFar: SO_FAR) => (
                "record" in soFar ? {} : {
                  record: <TYPE>(instance: TYPE = undefined) =>
                    buildPubSubRecordType(Object.assign({}, soFar, {record: instance as TYPE}) as SO_FAR & {record: TYPE}) as BuildPubSubRecordType<SO_FAR & {record: TYPE}>
                }
              );

              type MaxMsToWaitBeforePublishingFieldConstructor<SO_FAR> =
                SO_FAR extends {maxMsToWaitBeforePublishing: any} ? {} : {
                  maxMsToWaitBeforePublishing: (t: number) => BuildPubSubRecordType<SO_FAR & {maxMsToWaitBeforePublishing: number}>,
                  neverDelayPublishing: () => BuildPubSubRecordType<SO_FAR & {maxMsToWaitBeforePublishing: 0}>,
                }

              const buildMaxMsToWaitBeforePublishingFieldConstructor = <SO_FAR>(soFar: SO_FAR): MaxMsToWaitBeforePublishingFieldConstructor<SO_FAR> => (
                "maxMsToWaitBeforePublishing" in soFar ? {} : {
                  maxMsToWaitBeforePublishing: (instance: number = 0) =>
                    buildPubSubRecordType(Object.assign({}, soFar, {maxMsToWaitBeforePublishing: instance})) as BuildPubSubRecordType<SO_FAR & {maxMsToWaitBeforePublishing: number}>,
                  neverDelayPublishing: () =>
                    buildPubSubRecordType(Object.assign({}, soFar, {maxMsToWaitBeforePublishing: 0})) as BuildPubSubRecordType<SO_FAR & {maxMsToWaitBeforePublishing: 0}>,
                }
              ) as MaxMsToWaitBeforePublishingFieldConstructor<SO_FAR>;

              type TypeConstructor<SO_FAR> =
                SO_FAR extends {identifier: any, record: any, maxMsToWaitBeforePublishing: number, storedAs: PubSubRecordIsStoredInRedisAsA} ? {
                  type: SO_FAR,
                  fields: Set<keyof SO_FAR>,
                  hasField: (fieldName: string | number | symbol) => fieldName is keyof SO_FAR
                } : {}

              const buildType = <SO_FAR>(soFar: SO_FAR) => (
                "identifier" in soFar && "object" in soFar && "maxMsToWaitBeforePublishing" in soFar && "PubSubRecordIsStoredInRedisAsA" in soFar ? {} : {
                  type: soFar,
                  fields: () => new Set(Object.keys(soFar) as (keyof SO_FAR)[]),
                  hasField: (fieldName: string | number | symbol) => fieldName in soFar
                }
              );

              type BuildPubSubRecordType<SO_FAR> =
                NameFieldConstructor<SO_FAR> &
                IdentifierFieldConstructor<SO_FAR> &
                RecordFieldConstructor<SO_FAR> &
                StoredAsConstructor<SO_FAR> & // infinite loop goes away when you comment out this line
                MaxMsToWaitBeforePublishingFieldConstructor<SO_FAR> &
                TypeConstructor<SO_FAR>

              const buildPubSubRecordType = <SO_FAR>(soFar: SO_FAR) => Object.assign(
                {},
                buildNameFieldConstructor(soFar),
                buildIdentifierFieldConstructor(soFar),
                buildRecordFieldConstructor(soFar),
                buildStoredAsConstructor(soFar),
                buildMaxMsToWaitBeforePublishingFieldConstructor(soFar),
                buildType(soFar)
              ) as BuildPubSubRecordType<SO_FAR>;
              const PubSubRecordType = buildPubSubRecordType({});
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, target: "es6");
        Assert.Equal(
            [
                (23, 15, 2322), (24, 20, 2322), (36, 19, 2322),
                (53, 21, 2322), (53, 45, 2322), (54, 26, 2322),
                (65, 17, 2322), (66, 22, 2322), (78, 38, 2322),
                (94, 21, 2322), (96, 41, 2769), (97, 71, 2322),
            ],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Column, diagnostic.Code)).ToArray());

        var overload = Assert.Single(diagnostics, static diagnostic => diagnostic.Code == 2769);
        Assert.Contains("Argument of type 'SO_FAR' is not assignable to parameter of type 'object'.", overload.Message, StringComparison.Ordinal);
    }
}
