using System.Runtime.CompilerServices;
using TypeScriptCS.Semantic;

namespace TypeScriptCS.Tests;

public sealed class ZodInstantiationKeyWriterTests
{
    [Fact]
    public void FlatWriterPreservesExactNestedTupleArrayFormat()
    {
        var parameter = new TypeParameterType("T");
        var tuple = new TupleType(
            [parameter],
            isReadonly: true,
            optionalElements: [true],
            declaredElementTypes: [parameter],
            restElements: [false]);
        var array = new ArrayType(tuple, isReadonly: true);

        var identityHash = RuntimeHelpers.GetHashCode(parameter.GetInstantiationKeyIdentity());
        var part = $"roarray<tuple::r[tp:T@{identityHash}]?1!0=tp:T@{identityHash}>";
        var expected = $"{part.Length}:{part};";

        var first = TypeSymbol.BuildInstantiationKey([array]);
        var second = TypeSymbol.BuildInstantiationKey([array]);

        Assert.Equal(expected, first.ToCanonicalString());
        Assert.Equal(first, second);
    }

    [Fact]
    public void SameNamedParametersWithDifferentIdentitiesKeepDistinctKeys()
    {
        var firstIdentity = new object();
        var secondIdentity = new object();
        var first = new TypeParameterType("T", identity: firstIdentity);
        var second = new TypeParameterType("T", identity: secondIdentity);

        var firstPart = $"tp:T@{RuntimeHelpers.GetHashCode(firstIdentity)}";
        var secondPart = $"tp:T@{RuntimeHelpers.GetHashCode(secondIdentity)}";
        var firstKey = TypeSymbol.BuildInstantiationKey([first]);
        var secondKey = TypeSymbol.BuildInstantiationKey([second]);

        Assert.Equal($"{firstPart.Length}:{firstPart};", firstKey.ToCanonicalString());
        Assert.Equal($"{secondPart.Length}:{secondPart};", secondKey.ToCanonicalString());
        Assert.NotEqual(firstKey, secondKey);
        Assert.Equal(firstKey, TypeSymbol.BuildInstantiationKey([new TypeParameterType("T", identity: firstIdentity)]));
    }

    [Fact]
    public void KeyPartsPreserveLengthPrefixBoundariesAndFullMetadata()
    {
        var first = InstantiationKey.Create(["ab", "c"]);
        var second = InstantiationKey.Create(["a", "bc"]);
        var delimiter = InstantiationKey.Create(["1:a;", "bc"]);
        var same = InstantiationKey.Create(["ab", "c"]);

        Assert.Equal("2:ab;1:c;", first.ToCanonicalString());
        Assert.Equal("1:a;2:bc;", second.ToCanonicalString());
        Assert.Equal("4:1:a;;2:bc;", delimiter.ToCanonicalString());
        Assert.Equal(2, first.PartCount);
        Assert.Equal("ab", first.GetPart(0));
        Assert.Equal("c", first.GetPart(1));
        Assert.Equal(first, same);
        Assert.Equal(first.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(first, second);
        Assert.NotEqual(first, delimiter);

        var map = new Dictionary<InstantiationKey, string>
        {
            [first] = "split",
            [second] = "alternate",
            [delimiter] = "delimiter",
        };
        Assert.Equal("split", map[same]);
        Assert.Equal("alternate", map[InstantiationKey.Create(["a", "bc"])]);
        Assert.Equal("delimiter", map[InstantiationKey.Create(["1:a;", "bc"])]);
        Assert.Equal(string.Empty, InstantiationKey.Empty.ToCanonicalString());
        Assert.Same(InstantiationKey.Empty, TypeSymbol.BuildInstantiationKey([]));

        var mutableParts = new List<string> { "mutable", "tail" };
        var immutable = InstantiationKey.Create(mutableParts);
        mutableParts[0] = "changed";
        Assert.Equal("mutable", immutable.GetPart(0));
        Assert.Equal("7:mutable;4:tail;", immutable.ToCanonicalString());
    }

    [Fact]
    public void EqualHashesStillUseExactPartComparisonAndNeverAlias()
    {
        const int sharedHash = 0x13572468;
        var left = InstantiationKey.Create(["left"], sharedHash);
        var right = InstantiationKey.Create(["right"], sharedHash);

        Assert.Equal(sharedHash, left.GetHashCode());
        Assert.Equal(sharedHash, right.GetHashCode());
        Assert.NotEqual(left, right);

        var map = new Dictionary<InstantiationKey, string>
        {
            [left] = "left-value",
            [right] = "right-value",
        };
        Assert.Equal(2, map.Count);
        Assert.Equal("left-value", map[InstantiationKey.Create(["left"], sharedHash)]);
        Assert.Equal("right-value", map[InstantiationKey.Create(["right"], sharedHash)]);
    }

    [Fact]
    public void TupleModifierDifferencesDoNotAliasCachedInstantiations()
    {
        const string source = """
            type Box<T> = { value: T };
            declare const optional: Box<[number?]>;
            declare const required: Box<[number]>;
            declare const readonlyTuple: Box<readonly [number]>;
            const keepOptional: Box<[number?]> = optional;
            const wrongOptional: Box<[number]> = optional;
            const wrongReadonly: Box<[number]> = readonlyTuple;
            void keepOptional; void wrongOptional; void wrongReadonly;
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);

        Assert.Equal([2322, 2322], diagnostics.Select(static item => item.Code));
        Assert.Equal([(6, 7), (7, 7)], diagnostics.Select(static item => (item.Line, item.Column)));
    }
}
