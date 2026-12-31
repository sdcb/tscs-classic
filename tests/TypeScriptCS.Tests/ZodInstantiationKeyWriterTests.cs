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

        Assert.Equal(expected, first);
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

        Assert.Equal($"{firstPart.Length}:{firstPart};", firstKey);
        Assert.Equal($"{secondPart.Length}:{secondPart};", secondKey);
        Assert.Equal(firstKey, TypeSymbol.BuildInstantiationKey([new TypeParameterType("T", identity: firstIdentity)]));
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
