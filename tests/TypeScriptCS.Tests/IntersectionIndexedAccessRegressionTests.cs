namespace TypeScriptCS.Tests;

public sealed class IntersectionIndexedAccessRegressionTests
{
    [Fact]
    public void IndexedAccessOverIntersectionsKeepsMostSpecificPropertyType()
    {
        const string source = """
            type Fetch = (input: string) => Promise<number>;
            interface OptionsBase {
              fetch?: Fetch | undefined;
              untouched?: string | undefined;
            }
            type InternalOptions = Omit<OptionsBase, 'untouched'> & {
              fetch: NonNullable<OptionsBase['fetch']>;
              timeout: number | false;
            };
            type TimeoutOptions = {
              fetch: InternalOptions['fetch'];
            };
            type OptionalFetch = {fetch?: Fetch | undefined};
            type RequiredFetch = {fetch: Fetch};
            type BothFetch = OptionalFetch & RequiredFetch;
            type NarrowBase = {value: string; unused?: number};
            type NarrowValue = Omit<NarrowBase, 'unused'> & {value: 'narrow'};
            declare const timeout: TimeoutOptions;
            declare const internal: InternalOptions;
            declare const both: BothFetch['fetch'];
            declare const narrow: NarrowValue['value'];
            const timeoutCall: Fetch = timeout.fetch;
            const internalCall: Fetch = internal.fetch;
            const bothCall: Fetch = both;
            const narrowValue: 'narrow' = narrow;
            const destructured = ({fetch}: TimeoutOptions) => fetch('x').then(value => value + 1);
            """;

        Assert.Empty(TestCompiler.CompileDiagnostics(
            source,
            strict: true,
            exactOptionalPropertyTypes: true));
    }

    [Fact]
    public void OptionalAndUnrelatedIntersectionAccessRetainsChecks()
    {
        const string source = """
            type Fetch = (input: string) => Promise<number>;
            type OptionalFetch = {fetch?: Fetch | undefined};
            type RawFetch = OptionalFetch['fetch'];
            type Left = {payload: {left: string}};
            type Right = {payload: {right: number}};
            type Combined = (Left & Right)['payload'];
            declare const raw: RawFetch;
            declare const combined: Combined;
            const rejected: Fetch = raw;
            const left: string = combined.left;
            const right: number = combined.right;
            const wrongRight: string = combined.right;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [(9, 2322), (12, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
        Assert.Contains("undefined", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.DoesNotContain(diagnostics, static diagnostic => diagnostic.Code == 2353);
    }

    [Fact]
    public void UnionIndexOverIntersectionPreservesDistributedResult()
    {
        const string source = """
            type Fetch = (input: string) => Promise<number>;
            type Pair = {fetch?: Fetch | undefined; value: string} & {fetch: Fetch; value: 'narrow'};
            type SelectionKey = 'fetch' | 'value';
            type Selected = Pair[SelectionKey];
            declare const selected: Selected;
            const valid: Fetch | 'narrow' = selected;
            const invalid: Fetch = selected;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal(
            [(7, 2322)],
            diagnostics.Select(static diagnostic => (diagnostic.Line, diagnostic.Code)).ToArray());
    }
}
