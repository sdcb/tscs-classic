using TypeScriptCS.Diagnostics;
using TypeScriptCS.Semantic;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class ConditionalVarianceFallbackCycleRegressionTests
{
    [Fact]
    public void MutuallyRecursiveVarianceOccurrenceFallbackRejectsIncompatibleArguments()
    {
        var (source, target) = CreateMutuallyRecursiveInstantiations(
            PrimitiveType.String,
            PrimitiveType.Number);

        Assert.False(TypeRelations.TryCheckAssignable(source, target, out var failure));
        Assert.Equal(2322, failure.PreferredCode);
    }

    [Fact]
    public void MutuallyRecursiveVarianceOccurrenceFallbackAcceptsCompatibleArguments()
    {
        var (source, target) = CreateMutuallyRecursiveInstantiations(
            PrimitiveType.String,
            PrimitiveType.String);

        Assert.True(TypeRelations.TryCheckAssignable(source, target, out _));
    }

    private static (ObjectType Source, ObjectType Target) CreateMutuallyRecursiveInstantiations(
        TsType sourceArgument,
        TsType targetArgument)
    {
        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(
            SourceText.FromString("""
                interface CycleA<T> { unresolved: `${T}`; }
                interface CycleB<T> { unresolved: `${T}`; }
                """),
            diagnostics);
        var model = new Checker(file, diagnostics).Check();
        var symbolA = Assert.IsType<InterfaceSymbol>(model.Types["CycleA"]);
        var symbolB = Assert.IsType<InterfaceSymbol>(model.Types["CycleB"]);

        ObjectType? sourceA = null;
        ObjectType? sourceB = null;
        ObjectType? targetA = null;
        ObjectType? targetB = null;

        sourceB = new ObjectType(
            "CycleB",
            () =>
            [
                new TsProperty("value", sourceArgument, false, false),
                new TsProperty("a", sourceA!, false, false),
            ],
            typeArguments: Arguments(sourceArgument))
        {
            GenericSymbol = symbolB,
        };
        sourceA = new ObjectType(
            "CycleA",
            () =>
            [
                new TsProperty("value", sourceArgument, false, false),
                new TsProperty("b", sourceB, false, false),
            ],
            typeArguments: Arguments(sourceArgument))
        {
            GenericSymbol = symbolA,
        };
        targetB = new ObjectType(
            "CycleB",
            () =>
            [
                new TsProperty("value", targetArgument, false, false),
                new TsProperty("a", targetA!, false, false),
            ],
            typeArguments: Arguments(targetArgument))
        {
            GenericSymbol = symbolB,
        };
        targetA = new ObjectType(
            "CycleA",
            () =>
            [
                new TsProperty("value", targetArgument, false, false),
                new TsProperty("b", targetB, false, false),
            ],
            typeArguments: Arguments(targetArgument))
        {
            GenericSymbol = symbolA,
        };

        return (sourceA, targetA);
    }

    private static Dictionary<string, TsType> Arguments(TsType argument) =>
        new(StringComparer.Ordinal) { ["T"] = argument };
}
