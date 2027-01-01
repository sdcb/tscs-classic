using System.Runtime.CompilerServices;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Project;
using TypeScriptCS.Semantic;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

/// <summary>
/// Regression coverage for the semantic-session reuse of relation-only optional-property
/// undefined views. The cache must preserve the original first-call result, alias identity,
/// display order, fresh-literal clearing, strict/exact options, concurrency, and collection.
/// </summary>
public sealed class OptionalPropertyUndefinedCacheRegressionTests
{
    [Fact]
    public void UnnamedUnionWithoutUndefinedReusesFirstOriginalResult()
    {
        var context = new SemanticProgramContext();
        var a = StringLiteral("\"a\"");
        var b = StringLiteral("\"b\"");
        var union = UnionType.CreateFromResolvedTypes([b, a]);

        var (first, second) = InStrictContext(context, () =>
        {
            var firstResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            var secondResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            return (firstResult, secondResult);
        });

        Assert.Same(first, second);
        Assert.NotSame(union, first);
        var resultUnion = Assert.IsType<UnionType>(first);
        Assert.Collection(
            resultUnion.Types,
            type => Assert.Same(a, type),
            type => Assert.Same(b, type),
            type => Assert.Same(PrimitiveType.Undefined, type));
        Assert.Equal("\"a\" | \"b\" | undefined", resultUnion.DisplayName);
        InStrictContext(context, () =>
        {
            AssertMatchesOriginal(union, first);
            return 0;
        });
    }

    [Fact]
    public void UnnamedUnionAlreadyContainingUndefinedReusesDeduplicatedResult()
    {
        var context = new SemanticProgramContext();
        var a = StringLiteral("\"a\"");
        var b = StringLiteral("\"b\"");
        var union = UnionType.CreateFromResolvedTypes([a, b, PrimitiveType.Undefined]);

        var (first, second) = InStrictContext(context, () =>
        {
            var firstResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            var secondResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            return (firstResult, secondResult);
        });

        Assert.Same(first, second);
        Assert.NotSame(union, first);
        Assert.Equal("\"a\" | \"b\" | undefined", first.DisplayName);
        InStrictContext(context, () =>
        {
            AssertMatchesOriginal(union, first);
            return 0;
        });

        var firstAnonymous = new ObjectType(null, () => [new TsProperty("x", PrimitiveType.Number, false, false)]);
        var secondAnonymous = new ObjectType(null, () => [new TsProperty("x", PrimitiveType.Number, false, false)]);
        var duplicatedDisplay = UnionType.CreateFromResolvedTypes(
            [firstAnonymous, secondAnonymous, PrimitiveType.Undefined]);
        var (firstDeduplicated, secondDeduplicated) = InStrictContext(context, () =>
        {
            var firstResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(duplicatedDisplay, isOptional: true);
            var secondResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(duplicatedDisplay, isOptional: true);
            return (firstResult, secondResult);
        });

        Assert.Same(firstDeduplicated, secondDeduplicated);
        Assert.Equal("{ x: number; } | { x: number; } | undefined", duplicatedDisplay.DisplayName);
        Assert.Equal("{ x: number; } | undefined", firstDeduplicated.DisplayName);
        InStrictContext(context, () =>
        {
            AssertMatchesOriginal(duplicatedDisplay, firstDeduplicated);
            return 0;
        });
    }

    [Fact]
    public void AliasedUnionKeepsUnflattenedAliasAndUndefinedShortCircuit()
    {
        var context = new SemanticProgramContext();
        var a = StringLiteral("\"a\"");
        var b = StringLiteral("\"b\"");
        var aliased = UnionType.CreateFromResolvedTypes([a, b]);
        aliased.AliasDisplayName = "Big";

        var (first, second) = InStrictContext(context, () =>
        {
            var firstResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(aliased, isOptional: true);
            var secondResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(aliased, isOptional: true);
            return (firstResult, secondResult);
        });

        Assert.Same(first, second);
        Assert.NotSame(aliased, first);
        var resultUnion = Assert.IsType<UnionType>(first);
        Assert.Equal(2, resultUnion.Types.Count);
        Assert.Same(aliased, resultUnion.Types[0]);
        Assert.Same(PrimitiveType.Undefined, resultUnion.Types[1]);
        Assert.Equal("Big | undefined", first.DisplayName);
        InStrictContext(context, () =>
        {
            AssertMatchesOriginal(aliased, first);
            return 0;
        });

        var alreadyMaybe = UnionType.CreateFromResolvedTypes([a, b, PrimitiveType.Undefined]);
        alreadyMaybe.AliasDisplayName = "Maybe";
        var (maybeFirst, maybeSecond) = InStrictContext(context, () =>
        {
            var firstResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(alreadyMaybe, isOptional: true);
            var secondResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(alreadyMaybe, isOptional: true);
            return (firstResult, secondResult);
        });

        Assert.Same(alreadyMaybe, maybeFirst);
        Assert.Same(alreadyMaybe, maybeSecond);
        Assert.Equal("Maybe", maybeFirst.DisplayName);
    }

    [Fact]
    public void AliasMutationInvalidatesCachedRelationView()
    {
        var context = new SemanticProgramContext();
        var a = StringLiteral("\"a\"");
        var b = StringLiteral("\"b\"");
        var union = UnionType.CreateFromResolvedTypes([a, b]);

        InStrictContext(context, () =>
        {
            var flattened = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.Equal("\"a\" | \"b\" | undefined", flattened.DisplayName);

            union.AliasDisplayName = "Big";
            var unflattened = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.NotSame(flattened, unflattened);
            Assert.Equal("Big | undefined", unflattened.DisplayName);
            var unflattenedUnion = Assert.IsType<UnionType>(unflattened);
            Assert.Equal(2, unflattenedUnion.Types.Count);
            Assert.Same(union, unflattenedUnion.Types[0]);
            Assert.Same(unflattened, TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true));

            union.AliasDisplayName = "Bigger";
            var renamed = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.NotSame(unflattened, renamed);
            Assert.Equal("Bigger | undefined", renamed.DisplayName);
            AssertMatchesOriginal(union, renamed);
            return 0;
        });

        var alreadyUndefined = UnionType.CreateFromResolvedTypes([a, b, PrimitiveType.Undefined]);
        InStrictContext(context, () =>
        {
            var rebuilt = TypeRelations.AddOptionalPropertyUndefinedForRelation(alreadyUndefined, isOptional: true);
            Assert.NotSame(alreadyUndefined, rebuilt);
            alreadyUndefined.AliasDisplayName = "Maybe";
            var aliased = TypeRelations.AddOptionalPropertyUndefinedForRelation(alreadyUndefined, isOptional: true);
            Assert.Same(alreadyUndefined, aliased);
            Assert.Same(aliased, TypeRelations.AddOptionalPropertyUndefinedForRelation(alreadyUndefined, isOptional: true));
            return 0;
        });
    }

    [Fact]
    public void FreshLiteralUnionKeepsClearingSemantics()
    {
        var context = new SemanticProgramContext();
        var freshA = StringLiteral("\"a\"", isFresh: true);
        var freshB = StringLiteral("\"b\"", isFresh: true);
        var freshUnion = new UnionType(new TsType[] { freshA, freshB });
        Assert.NotNull(freshUnion.FreshLiteralElements);

        var (first, second) = InStrictContext(context, () =>
        {
            var firstResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(freshUnion, isOptional: true);
            var secondResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(freshUnion, isOptional: true);
            return (firstResult, secondResult);
        });

        Assert.Same(first, second);
        Assert.Null(Assert.IsType<UnionType>(first).FreshLiteralElements);
        Assert.NotNull(freshUnion.FreshLiteralElements);
        InStrictContext(context, () =>
        {
            AssertMatchesOriginal(freshUnion, first);
            return 0;
        });

        var freshWithUndefined = new UnionType(new TsType[] { freshA, PrimitiveType.Undefined });
        Assert.NotNull(freshWithUndefined.FreshLiteralElements);
        var (firstUndefined, secondUndefined) = InStrictContext(context, () =>
        {
            var firstResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(freshWithUndefined, isOptional: true);
            var secondResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(freshWithUndefined, isOptional: true);
            return (firstResult, secondResult);
        });

        Assert.Same(firstUndefined, secondUndefined);
        Assert.Null(Assert.IsType<UnionType>(firstUndefined).FreshLiteralElements);
        InStrictContext(context, () =>
        {
            AssertMatchesOriginal(freshWithUndefined, firstUndefined);
            return 0;
        });
    }

    [Fact]
    public void AnonymousObjectDeclarationDisplayOrderIsPreserved()
    {
        var context = new SemanticProgramContext();
        var z = new ObjectType(null, () => [new TsProperty("z", PrimitiveType.Number, false, false)]);
        var a = new ObjectType(null, () => [new TsProperty("a", PrimitiveType.String, false, false)]);
        var zFirst = UnionType.CreateFromResolvedTypes([z, a]);

        var (first, second) = InStrictContext(context, () =>
        {
            var firstResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(zFirst, isOptional: true);
            var secondResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(zFirst, isOptional: true);
            return (firstResult, secondResult);
        });

        Assert.Same(first, second);
        Assert.Equal("{ z: number; } | { a: string; } | undefined", first.DisplayName);
        InStrictContext(context, () =>
        {
            AssertMatchesOriginal(zFirst, first);
            return 0;
        });

        var aFirst = UnionType.CreateFromResolvedTypes([a, z]);
        var reordered = InStrictContext(context, () =>
            TypeRelations.AddOptionalPropertyUndefinedForRelation(aFirst, isOptional: true));
        Assert.Equal("{ a: string; } | { z: number; } | undefined", reordered.DisplayName);
        InStrictContext(context, () =>
        {
            AssertMatchesOriginal(aFirst, reordered);
            return 0;
        });
    }

    [Fact]
    public void NonUnionAliasMutationInvalidatesCachedView()
    {
        var context = new SemanticProgramContext();
        var obj = new ObjectType(null, () => []);
        InStrictContext(context, () =>
        {
            var before = TypeRelations.AddOptionalPropertyUndefinedForRelation(obj, isOptional: true);
            Assert.Equal("{} | undefined", before.DisplayName);

            obj.AliasDisplayName = "Named";
            var after = TypeRelations.AddOptionalPropertyUndefinedForRelation(obj, isOptional: true);
            Assert.NotSame(before, after);
            Assert.Equal("Named | undefined", after.DisplayName);
            Assert.Same(after, TypeRelations.AddOptionalPropertyUndefinedForRelation(obj, isOptional: true));
            AssertMatchesOriginal(obj, after);
            return 0;
        });
    }

    [Fact]
    public void DirectMemberAliasMutationInvalidatesUnnamedUnionOrder()
    {
        var context = new SemanticProgramContext();
        var first = new ObjectType(null, () => [new TsProperty("first", PrimitiveType.String, false, false)]);
        var second = new ObjectType(null, () => [new TsProperty("second", PrimitiveType.String, false, false)]);
        var union = UnionType.CreateFromResolvedTypes([first, second]);
        InStrictContext(context, () =>
        {
            var before = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.Equal("{ first: string; } | { second: string; } | undefined", before.DisplayName);

            second.AliasDisplayName = "Z";
            var after = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.NotSame(before, after);
            Assert.Equal("Z | { first: string; } | undefined", after.DisplayName);
            Assert.Same(after, TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true));
            AssertMatchesOriginal(union, after);
            return 0;
        });
    }

    [Fact]
    public void ContextualThisAliasMutationInvalidatesCachedUnnamedUnionView()
    {
        var context = new SemanticProgramContext();
        var firstThis = new ObjectType(null, () => [new TsProperty("first", PrimitiveType.String, false, false)]);
        var secondThis = new ObjectType(null, () => [new TsProperty("second", PrimitiveType.String, false, false)]);
        var first = new FunctionType([], PrimitiveType.Any, contextualThisType: firstThis);
        var second = new FunctionType([], PrimitiveType.Any, contextualThisType: secondThis);
        var union = UnionType.CreateFromResolvedTypes([first, second, PrimitiveType.Undefined]);
        InStrictContext(context, () =>
        {
            var before = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.Equal(3, Assert.IsType<UnionType>(before).Types.Count);

            secondThis.AliasDisplayName = firstThis.DisplayName;
            var after = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.NotSame(before, after);
            Assert.Equal(2, Assert.IsType<UnionType>(after).Types.Count);
            Assert.Same(after, TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true));
            AssertMatchesOriginal(union, after);
            return 0;
        });
    }

    [Fact]
    public void NestedAliasMutationInvalidatesCachedUnnamedUnionView()
    {
        var context = new SemanticProgramContext();
        var innerNumber = new ObjectType(null, () => [new TsProperty("x", PrimitiveType.Number, false, false)]);
        var innerString = new ObjectType(null, () => [new TsProperty("x", PrimitiveType.String, false, false)]);
        var firstContainer = new ObjectType(null, () => [new TsProperty("value", innerNumber, false, false)]);
        var secondContainer = new ObjectType(null, () => [new TsProperty("value", innerString, false, false)]);
        var union = UnionType.CreateFromResolvedTypes([firstContainer, secondContainer]);

        InStrictContext(context, () =>
        {
            var before = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.Equal(3, Assert.IsType<UnionType>(before).Types.Count);
            Assert.Equal(
                "{ value: { x: number; }; } | { value: { x: string; }; } | undefined",
                before.DisplayName);

            innerString.AliasDisplayName = "{ x: number; }";
            var after = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.NotSame(before, after);
            Assert.Equal(2, Assert.IsType<UnionType>(after).Types.Count);
            AssertMatchesOriginal(union, after);
            return 0;
        });
    }

    [Fact]
    public void NestedAliasedUnionRankMutationInvalidatesCachedOrder()
    {
        var context = new SemanticProgramContext();
        var inner = new ObjectType(null, () => [new TsProperty("x", PrimitiveType.Number, false, false)]);
        var aliased = UnionType.CreateFromResolvedTypes([inner]);
        aliased.AliasDisplayName = "Z";
        var named = new ObjectType(null, () => []);
        named.AliasDisplayName = "B";
        var union = UnionType.CreateFromResolvedTypes([aliased, named]);

        InStrictContext(context, () =>
        {
            var before = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.Equal("B | Z | undefined", before.DisplayName);

            inner.AliasDisplayName = "Inner";
            var after = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.NotSame(before, after);
            Assert.Equal("Z | B | undefined", after.DisplayName);
            AssertMatchesOriginal(union, after);
            return 0;
        });
    }

    [Fact]
    public void LazyDynamicPropertyMutationInvalidatesCachedUnnamedUnionView()
    {
        var context = new SemanticProgramContext();
        var staticObject = new ObjectType(null, () => [new TsProperty("x", PrimitiveType.Number, false, false)]);
        var dynamicProperty = new TsProperty("x", PrimitiveType.Number, false, false);
        var dynamicObject = new ObjectType(
            null,
            propertyResolver: () => [],
            propertyLookup: name => name == "x" ? dynamicProperty : null);
        var union = UnionType.CreateFromResolvedTypes([staticObject, dynamicObject]);

        InStrictContext(context, () =>
        {
            var before = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.Equal(3, Assert.IsType<UnionType>(before).Types.Count);

            Assert.Same(dynamicProperty, dynamicObject.GetProperty("x"));
            var after = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.NotSame(before, after);
            Assert.Equal(2, Assert.IsType<UnionType>(after).Types.Count);
            AssertMatchesOriginal(union, after);
            return 0;
        });
    }

    [Fact]
    public void EmptyUnnamedUnionPreservesOriginalNeverUnionCollapse()
    {
        var context = new SemanticProgramContext();
        var empty = UnionType.CreateFromResolvedTypes([]);
        var (first, second) = InStrictContext(context, () =>
        {
            var firstResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(empty, isOptional: true);
            var secondResult = TypeRelations.AddOptionalPropertyUndefinedForRelation(empty, isOptional: true);
            return (firstResult, secondResult);
        });

        Assert.Same(PrimitiveType.Undefined, first);
        Assert.Same(first, second);
    }

    [Fact]
    public void StrictNullChecksFalseBypassesCacheAndReturnsInput()
    {
        var context = new SemanticProgramContext();
        var union = UnionType.CreateFromResolvedTypes([StringLiteral("\"a\""), StringLiteral("\"b\"")]);
        var previousStrictNullChecks = TypeRelations.StrictNullChecks;
        var previousExact = TypeRelations.ExactOptionalPropertyTypes;
        using var scope = SemanticProgramContext.Enter(context);
        try
        {
            TypeRelations.StrictNullChecks = false;
            TypeRelations.ExactOptionalPropertyTypes = false;
            Assert.Same(union, TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true));
            Assert.Same(union, TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: false));

            TypeRelations.StrictNullChecks = true;
            var augmented = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.NotSame(union, augmented);
            Assert.EndsWith("| undefined", augmented.DisplayName, StringComparison.Ordinal);
            Assert.Same(union, TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: false));
        }
        finally
        {
            TypeRelations.StrictNullChecks = previousStrictNullChecks;
            TypeRelations.ExactOptionalPropertyTypes = previousExact;
        }
    }

    [Fact]
    public void StrictAndExactOptionsProduceBaselineOptionalRelationDiagnostics()
    {
        const string source = """
            interface Target { optional?: "a" | "b"; required: number; }
            declare const source: { optional: "a"; required: number };
            const ok: Target = source;
            const bad: Target = { optional: "c", required: 1 };
            const bad2: Target = { optional: "c", required: 1 };
            """;

        var strict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal([(4, 23, 2322), (5, 24, 2322)], strict.Select(static d => (d.Line, d.Column, d.Code)).ToArray());
        Assert.All(strict, static d => Assert.Contains("\"a\" | \"b\" | undefined", d.Message, StringComparison.Ordinal));
        Assert.Equal(strict[0].Message, strict[1].Message);

        var nonStrict = TestCompiler.CompileDiagnosticsWithPositions(source, strict: false);
        Assert.Equal([(4, 23, 2322), (5, 24, 2322)], nonStrict.Select(static d => (d.Line, d.Column, d.Code)).ToArray());
        Assert.All(nonStrict, static d => Assert.Contains("\"a\" | \"b\"", d.Message, StringComparison.Ordinal));
        Assert.All(nonStrict, static d => Assert.DoesNotContain("undefined", d.Message, StringComparison.Ordinal));

        var strictNullChecksOn = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: false,
            strictNullChecks: true);
        Assert.All(strictNullChecksOn, static d => Assert.Contains("\"a\" | \"b\" | undefined", d.Message, StringComparison.Ordinal));

        var strictNullChecksOff = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            strictNullChecks: false);
        Assert.All(strictNullChecksOff, static d => Assert.Contains("\"a\" | \"b\"", d.Message, StringComparison.Ordinal));
        Assert.All(strictNullChecksOff, static d => Assert.DoesNotContain("undefined", d.Message, StringComparison.Ordinal));

        var exact = TestCompiler.CompileDiagnosticsWithPositions(
            source,
            strict: true,
            exactOptionalPropertyTypes: true);
        Assert.Equal([(4, 23, 2322), (5, 24, 2322)], exact.Select(static d => (d.Line, d.Column, d.Code)).ToArray());
        Assert.All(exact, static d => Assert.Contains("\"a\" | \"b\"", d.Message, StringComparison.Ordinal));
        Assert.All(exact, static d => Assert.DoesNotContain("undefined", d.Message, StringComparison.Ordinal));
    }

    [Fact]
    public void SharedSyntaxProgramsKeepOptionalRelationOptionsIsolatedInParallel()
    {
        const string sourceText = """
            interface Target { optional?: "a" | "b"; required: number; }
            declare const source: { optional: "a"; required: number };
            const bad: Target = { optional: "c", required: 1 };
            """;
        var source = SourceText.FromString(sourceText, "shared.ts");
        var parseDiagnostics = new DiagnosticBag();
        var syntax = Parser.ParseSourceFile(source, parseDiagnostics);
        Assert.Empty(parseDiagnostics.Diagnostics);

        var looseOptions = new CompilerOptions
        {
            Strict = false,
            SkipLibCheck = true,
            NoLib = true,
            NoEmit = true,
        };
        var strictOptions = new CompilerOptions
        {
            Strict = true,
            SkipLibCheck = true,
            NoLib = true,
            NoEmit = true,
        };
        var looseModule = CreateModule(source, syntax);
        var strictModule = CreateModule(source, syntax);
        var looseContext = new ModuleLinkContext([looseModule], looseOptions);
        var strictContext = new ModuleLinkContext([strictModule], strictOptions);
        looseContext.BindModules(libraries: null);
        strictContext.BindModules(libraries: null);

        Parallel.Invoke(
            () => looseModule.Checker.Check(),
            () => strictModule.Checker.Check());

        var looseDiagnostic = Assert.Single(looseModule.Diagnostics.Diagnostics);
        Assert.Equal(2322, looseDiagnostic.Code);
        Assert.Contains("\"a\" | \"b\"", looseDiagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("undefined", looseDiagnostic.Message, StringComparison.Ordinal);

        var strictDiagnostic = Assert.Single(strictModule.Diagnostics.Diagnostics);
        Assert.Equal(2322, strictDiagnostic.Code);
        Assert.Contains("\"a\" | \"b\" | undefined", strictDiagnostic.Message, StringComparison.Ordinal);
        Assert.NotSame(looseContext.ProgramContext, strictContext.ProgramContext);
        Assert.Null(SemanticProgramContext.Current);
    }

    [Fact]
    public void RelationCacheIsThreadSafeAndProgramScoped()
    {
        var members = Enumerable.Range(0, 64)
            .Select(static i => (TsType)StringLiteral($"\"v{i}\""))
            .ToArray();
        var union = UnionType.CreateFromResolvedTypes(members);
        var contextA = new SemanticProgramContext();
        var contextB = new SemanticProgramContext();
        const int iterations = 32;
        var resultsA = new TsType[iterations];
        var resultsB = new TsType[iterations];

        Parallel.For(0, iterations, index =>
        {
            var previousStrictNullChecks = TypeRelations.StrictNullChecks;
            TypeRelations.StrictNullChecks = true;
            try
            {
                using (SemanticProgramContext.Enter(contextA))
                {
                    resultsA[index] = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
                }

                using (SemanticProgramContext.Enter(contextB))
                {
                    resultsB[index] = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
                }
            }
            finally
            {
                TypeRelations.StrictNullChecks = previousStrictNullChecks;
            }
        });

        Assert.All(resultsA, result => Assert.Same(resultsA[0], result));
        Assert.All(resultsB, result => Assert.Same(resultsB[0], result));
        Assert.NotSame(resultsA[0], resultsB[0]);
        InStrictContext(contextA, () =>
        {
            AssertMatchesOriginal(union, resultsA[0]);
            AssertMatchesOriginal(union, resultsB[0]);
            return 0;
        });
    }

    [Fact]
    public void RelationCacheUsesWeakKeysAndAllowsCollection()
    {
        var context = new SemanticProgramContext();
        var (input, result) = PopulateCacheAndDropReferences(context);
        for (var attempt = 0; attempt < 8 && (input.IsAlive || result.IsAlive); attempt++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        Assert.False(input.IsAlive, "Weak cache keys must not be rooted by the semantic context.");
        Assert.False(result.IsAlive, "Cached values must be collectible with their weak key.");
        GC.KeepAlive(context);
    }

    [Fact]
    public void CircularOptionalUnionRelationsRemainStableAcrossRepeatedChecks()
    {
        const string source = """
            interface Node {
              next?: Node | string;
              value: number;
            }
            declare const node: Node;
            const ok1: { next?: Node | string; value: number } = node;
            const ok2: { next?: Node | string; value: number } = node;
            const bad1: { next?: number; value: number } = node;
            const bad2: { next?: number; value: number } = node;
            """;
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal([(8, 7, 2322), (9, 7, 2322)], diagnostics.Select(static d => (d.Line, d.Column, d.Code)).ToArray());
        Assert.Equal(diagnostics[0].Message, diagnostics[1].Message);
        Assert.Contains("Type 'string | Node | undefined' is not assignable to type 'number | undefined'.", diagnostics[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TypeQueryAliasMutationDoesNotLeakIntoReadDiagnostics()
    {
        const string source = """
            declare const obj: { prop?: "a" | "b" };
            type Alias = typeof obj.prop;
            const bad1: number = obj.prop;
            const badRead: { p: number } = { p: obj.prop };
            const badTarget: Alias = 1;
            declare const a: Alias;
            const bad2: number = a;
            """;
        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source, strict: true);
        Assert.Equal(
            [(3, 7, 2322), (4, 34, 2322), (5, 7, 2322), (7, 7, 2322)],
            diagnostics.Select(static d => (d.Line, d.Column, d.Code)).ToArray());
        Assert.Contains("\"a\" | \"b\" | undefined", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("\"a\" | \"b\" | undefined", diagnostics[1].Message, StringComparison.Ordinal);
        Assert.Contains("Type '1' is not assignable to type '\"a\" | \"b\" | undefined'.", diagnostics[2].Message, StringComparison.Ordinal);
        Assert.Contains("\"a\" | \"b\" | undefined", diagnostics[3].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LazyDisplayResolutionDuringMatchesDoesNotHoldCacheLock()
    {
        var context = new SemanticProgramContext();
        var armed = 0;
        var nestedStarted = 0;
        TsType? nestedResult = null;
        UnionType? union = null;
        var dynamicObject = new ObjectType(
            null,
            propertyResolver: () =>
            {
                if (Volatile.Read(ref armed) == 1 &&
                    Interlocked.Exchange(ref nestedStarted, 1) == 0)
                {
                    var reentrant = Task.Run(() => InStrictContext(context, () =>
                        TypeRelations.AddOptionalPropertyUndefinedForRelation(union!, isOptional: true)));
                    if (!reentrant.Wait(TimeSpan.FromSeconds(10)))
                    {
                        throw new TimeoutException("Cache hit held a lock while resolving a lazy display name.");
                    }

                    nestedResult = reentrant.Result;
                }

                return ProvisionalTypeList<TsProperty>.Instance;
            });
        var staticObject = new ObjectType(null, () => [new TsProperty("x", PrimitiveType.Number, false, false)]);
        union = UnionType.CreateFromResolvedTypes([staticObject, dynamicObject]);

        InStrictContext(context, () =>
        {
            var first = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Volatile.Write(ref armed, 1);
            var second = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.Same(first, second);
            Assert.Same(first, nestedResult);
            return 0;
        });
    }

    private static TResult InStrictContext<TResult>(SemanticProgramContext context, Func<TResult> action)
    {
        var previousStrictNullChecks = TypeRelations.StrictNullChecks;
        var previousExact = TypeRelations.ExactOptionalPropertyTypes;
        using var scope = SemanticProgramContext.Enter(context);
        TypeRelations.StrictNullChecks = true;
        TypeRelations.ExactOptionalPropertyTypes = false;
        try
        {
            return action();
        }
        finally
        {
            TypeRelations.StrictNullChecks = previousStrictNullChecks;
            TypeRelations.ExactOptionalPropertyTypes = previousExact;
        }
    }

    private static void AssertMatchesOriginal(TsType input, TsType actual)
    {
        var expected = TypeRelations.AddOptionalPropertyUndefined(input, isOptional: true);
        Assert.Equal(expected.DisplayName, actual.DisplayName);
        if (expected is UnionType expectedUnion)
        {
            var actualUnion = Assert.IsType<UnionType>(actual);
            Assert.Equal(expectedUnion.Types.Count, actualUnion.Types.Count);
            for (var i = 0; i < expectedUnion.Types.Count; i++)
            {
                Assert.Same(expectedUnion.Types[i], actualUnion.Types[i]);
            }

            Assert.Equal(expectedUnion.FreshLiteralElements is null, actualUnion.FreshLiteralElements is null);
            Assert.Equal(expectedUnion.AliasDisplayName, actualUnion.AliasDisplayName);
        }
        else
        {
            Assert.Same(expected, actual);
        }
    }

    private static LiteralType StringLiteral(string value, bool isFresh = false) =>
        new(new ExpressionSyntaxValue(value), PrimitiveType.String, isFresh: isFresh);

    private static SourceModule CreateModule(SourceText source, SourceFileSyntax syntax) =>
        new("shared.ts", source, syntax, new DiagnosticBag())
        {
            ImpliedNodeFormat = ModuleFormat.EsModule,
        };

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Input, WeakReference Result) PopulateCacheAndDropReferences(
        SemanticProgramContext context)
    {
        var previousStrictNullChecks = TypeRelations.StrictNullChecks;
        using var scope = SemanticProgramContext.Enter(context);
        TypeRelations.StrictNullChecks = true;
        try
        {
            var union = UnionType.CreateFromResolvedTypes([StringLiteral("\"a\""), StringLiteral("\"b\"")]);
            union.AliasDisplayName = "Big";
            var result = TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true);
            Assert.Same(result, TypeRelations.AddOptionalPropertyUndefinedForRelation(union, isOptional: true));
            Assert.Same(union, Assert.IsType<UnionType>(result).Types[0]);
            return (new WeakReference(union), new WeakReference(result));
        }
        finally
        {
            TypeRelations.StrictNullChecks = previousStrictNullChecks;
        }
    }
}
