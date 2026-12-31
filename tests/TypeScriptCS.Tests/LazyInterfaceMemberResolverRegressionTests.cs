using System.Collections.Concurrent;
using TypeScriptCS.Diagnostics;
using TypeScriptCS.Semantic;
using TypeScriptCS.Syntax;
using TypeScriptCS.Text;

namespace TypeScriptCS.Tests;

public sealed class LazyInterfaceMemberResolverRegressionTests
{
    [Fact]
    public void RecursiveFirstAccessResolvesAndCachesEveryMemberTable()
    {
        const string source = """
            interface Recursive<T> {
              value: T;
              self: Recursive<T>;
              map(value: T): Recursive<T>;
              [key: string]: T | Recursive<T> | ((value: T) => Recursive<T>);
            }

            interface Invokable<T> {
              (value: T): T;
              new (value: T): Recursive<T>;
            }
            """;

        var model = ParseAndCheck(source);
        var recursiveSymbol = Assert.IsType<InterfaceSymbol>(model.Types["Recursive"]);
        var recursive = Assert.IsType<ObjectType>(recursiveSymbol.Instantiate([PrimitiveType.String]));
        Assert.Same(recursiveSymbol, recursive.LazyInterfaceMemberResolver);

        var properties = recursive.Properties;
        Assert.Equal(["value", "self", "map"], properties.Select(static property => property.Name));
        Assert.Same(properties, recursive.Properties);
        Assert.Same(PrimitiveType.String, properties.Single(static property => property.Name == "value").Type);
        Assert.Same(
            recursive,
            TypeRelations.Materialize(properties.Single(static property => property.Name == "self").Type));
        var resolver = Assert.IsAssignableFrom<IObjectMemberResolver>(recursive.LazyInterfaceMemberResolver);
        Assert.Same(resolver, recursive.LazyInterfaceMemberResolver);

        var index = Assert.Single(recursive.IndexSignatures);
        Assert.Same(PrimitiveType.String, index.KeyType);
        Assert.Same(recursive.IndexSignatures, recursive.IndexSignatures);
        Assert.Empty(recursive.GetBaseTypesForRelation()!);
        Assert.True(recursive.HasDeclaredMembersForRelation());
        Assert.False(recursive.ContainsPolymorphicThisForMembers());

        var invokableSymbol = Assert.IsType<InterfaceSymbol>(model.Types["Invokable"]);
        var invokable = Assert.IsType<ObjectType>(invokableSymbol.Instantiate([PrimitiveType.Number]));
        Assert.Same(invokableSymbol, invokable.LazyInterfaceMemberResolver);
        Assert.Single(invokable.CallSignatures);
        Assert.Single(invokable.ConstructSignatures);
        Assert.Same(invokable.CallSignatures, invokable.CallSignatures);
        Assert.Same(invokable.ConstructSignatures, invokable.ConstructSignatures);
        Assert.IsAssignableFrom<IObjectMemberResolver>(invokable.LazyInterfaceMemberResolver);
    }

    [Fact]
    public void InheritedFirstAccessPreservesBaseMembersBaseTypesAndPolymorphicThis()
    {
        const string source = """
            interface Base<T> {
              base: T;
              self: this;
            }

            interface Derived<T> extends Base<T> {
              derived: T;
            }
            """;

        var model = ParseAndCheck(source);
        var derivedSymbol = Assert.IsType<InterfaceSymbol>(model.Types["Derived"]);
        var derived = Assert.IsType<ObjectType>(derivedSymbol.Instantiate([PrimitiveType.Number]));
        Assert.Same(derivedSymbol, derived.LazyInterfaceMemberResolver);

        var properties = derived.Properties;
        Assert.Equal(["base", "self", "derived"], properties.Select(static property => property.Name));
        Assert.Same(PrimitiveType.Number, properties.Single(static property => property.Name == "base").Type);
        Assert.Same(PrimitiveType.Number, properties.Single(static property => property.Name == "derived").Type);
        var selfType = Assert.IsType<TypeParameterType>(
            TypeRelations.Materialize(properties.Single(static property => property.Name == "self").Type));
        Assert.Equal("this", selfType.Name);
        Assert.Equal("Derived<number>", Assert.IsType<ObjectType>(selfType.Constraint).DisplayName);
        Assert.True(derived.ContainsPolymorphicThisForMembers());

        var bases = derived.GetBaseTypesForRelation();
        Assert.NotNull(bases);
        var baseType = Assert.IsType<ObjectType>(Assert.Single(bases));
        Assert.Equal("Base<number>", baseType.DisplayName);
        Assert.Equal(["base", "self"], baseType.Properties.Select(static property => property.Name));
        Assert.IsAssignableFrom<IObjectMemberResolver>(baseType.LazyInterfaceMemberResolver);
        Assert.IsAssignableFrom<IObjectMemberResolver>(derived.LazyInterfaceMemberResolver);
    }

    [Fact]
    public void InheritedPolymorphicThisMismatchKeepsDerivedReceiver()
    {
        const string source = """
            interface Base {
              clone(): this;
            }

            interface Derived extends Base {
              label: string;
            }

            interface WrongDerived extends Base {
              label: string;
              extra: number;
            }

            interface Target {
              clone(): WrongDerived;
              label: string;
            }

            declare const derived: Derived;
            const wrong: Target = derived;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(20, diagnostic.Line);
        Assert.Equal(7, diagnostic.Column);
        Assert.Contains("Derived", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("WrongDerived", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DistinctGenericThisInstantiationsReportCrossAssignmentMismatch()
    {
        const string source = """
            interface Box<T> {
              value: T;
              clone(): this;
            }

            interface Wrap<A, B> extends Box<A> {
              other: B;
            }

            declare const source: Wrap<string, number>;
            const wrong: Wrap<number, string> = source;
            """;

        var diagnostic = Assert.Single(TestCompiler.CompileDiagnosticsWithPositions(source, strict: true));
        Assert.Equal(2322, diagnostic.Code);
        Assert.Equal(11, diagnostic.Line);
        Assert.Equal(7, diagnostic.Column);
        Assert.Contains("Wrap<string, number>", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("Wrap<number, string>", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void InheritedAndGenericInterfaceMismatchesStillProduceNegativeDiagnostics()
    {
        const string source = """
            interface Base<T> {
              value: T;
            }

            interface Derived<T> extends Base<T> {
              label: string;
            }

            declare const valid: Derived<number>;
            const goodValue: number = valid.value;
            const wrongValue: string = valid.value;
            const missing: Derived<number> = { value: 1 };
            """;

        var diagnostics = TestCompiler.CompileDiagnosticsWithPositions(source);
        Assert.Equal([2322, 2741], diagnostics.Select(static diagnostic => diagnostic.Code));
        Assert.Equal([11, 12], diagnostics.Select(static diagnostic => diagnostic.Line));
        Assert.Contains("Type 'number' is not assignable to type 'string'.", diagnostics[0].Message);
        Assert.Contains("Property 'label' is missing", diagnostics[1].Message);
        Assert.Contains("Derived<number>", diagnostics[1].Message);
    }

    [Fact]
    public void CanceledFirstMemberResolutionCleansUpAndRecoversOnRetry()
    {
        const string source = """
            interface Probe<T> {
              value: T;
            }
            """;

        var model = ParseAndCheck(source);
        var probeSymbol = Assert.IsType<InterfaceSymbol>(model.Types["Probe"]);
        var instance = Assert.IsType<ObjectType>(probeSymbol.Instantiate([PrimitiveType.String]));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var cancelingResolver = new CancelFirstMemberResolver(
            probeSymbol.CreateObjectMemberResolver(instance),
            cancellation.Token);
        var probe = new ObjectType("Probe<string>")
        {
            LazyInterfaceMemberResolver = cancelingResolver,
        };

        var canceled = Assert.ThrowsAny<OperationCanceledException>(() => _ = probe.Properties);
        Assert.Equal(cancellation.Token, canceled.CancellationToken);
        Assert.Equal(1, cancelingResolver.Attempts);

        var recovered = probe.Properties;
        Assert.Equal(["value"], recovered.Select(static property => property.Name));
        Assert.Equal(2, cancelingResolver.Attempts);
        Assert.Same(recovered, probe.Properties);
        Assert.Equal(2, cancelingResolver.Attempts);
        Assert.Equal(["value"], instance.Properties.Select(static property => property.Name));
        Assert.Empty(probe.IndexSignatures);
        Assert.Empty(probe.CallSignatures);
        Assert.Empty(probe.ConstructSignatures);
        Assert.Empty(probe.GetBaseTypesForRelation()!);
        Assert.True(probe.HasDeclaredMembersForRelation());
        Assert.False(probe.ContainsPolymorphicThisForMembers());
    }

    [Fact]
    public void IndependentCheckersResolveFirstLazyInterfaceAccessConcurrently()
    {
        const int workerCount = 4;
        using var barrier = new Barrier(workerCount);
        var failures = new ConcurrentQueue<Exception>();
        var workers = new Thread[workerCount];
        for (var workerIndex = 0; workerIndex < workerCount; workerIndex++)
        {
            workers[workerIndex] = new Thread(() =>
            {
                try
                {
                    RunConcurrentFirstAccess(barrier);
                }
                catch (Exception exception)
                {
                    failures.Enqueue(exception);
                }
            })
            {
                IsBackground = true,
                Name = $"tscs-lazy-interface-first-access-{workerIndex}",
            };
            workers[workerIndex].Start();
        }

        foreach (var worker in workers)
        {
            worker.Join(TimeSpan.FromSeconds(30));
        }

        Assert.All(workers, static worker => Assert.False(worker.IsAlive, $"Worker '{worker.Name}' did not finish."));
        Assert.Empty(failures);
    }

    // Supported threading contract: each worker owns an independent Checker and type graph.
    // Concurrent mutation of one shared ObjectType is outside the contract.
    private static void RunConcurrentFirstAccess(Barrier barrier)
    {
        const string source = """
            interface Base<T> {
              base: T;
              self: this;
            }

            interface Derived<T> extends Base<T> {
              derived: T;
            }
            """;

        var model = ParseAndCheck(source);
        var derivedSymbol = Assert.IsType<InterfaceSymbol>(model.Types["Derived"]);
        var derived = Assert.IsType<ObjectType>(derivedSymbol.Instantiate([PrimitiveType.Number]));
        Assert.Same(derivedSymbol, derived.LazyInterfaceMemberResolver);
        if (!barrier.SignalAndWait(TimeSpan.FromSeconds(20)))
        {
            throw new TimeoutException("Concurrent first-access workers did not reach the barrier.");
        }

        var properties = derived.Properties;
        Assert.False(ReferenceEquals(properties, ProvisionalTypeList<TsProperty>.Instance));
        Assert.Equal(["base", "self", "derived"], properties.Select(static property => property.Name));
        var bases = derived.GetBaseTypesForRelation();
        Assert.NotNull(bases);
        var baseType = Assert.IsType<ObjectType>(Assert.Single(bases));
        Assert.Equal(["base", "self"], baseType.Properties.Select(static property => property.Name));
        Assert.IsAssignableFrom<IObjectMemberResolver>(derived.LazyInterfaceMemberResolver);
        Assert.IsAssignableFrom<IObjectMemberResolver>(baseType.LazyInterfaceMemberResolver);
    }

    private static SemanticModel ParseAndCheck(string source)
    {
        var diagnostics = new DiagnosticBag();
        var file = Parser.ParseSourceFile(SourceText.FromString(source), diagnostics);
        var model = new Checker(file, diagnostics).Check();
        Assert.Empty(diagnostics.Diagnostics);
        return model;
    }

    private sealed class CancelFirstMemberResolver(
        IObjectMemberResolver inner,
        CancellationToken cancellationToken) : IObjectMemberResolver
    {
        private int _attempts;

        public int Attempts => Volatile.Read(ref _attempts);

        public IReadOnlyList<TsProperty> Properties
        {
            get
            {
                if (Interlocked.Increment(ref _attempts) == 1)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                return inner.Properties;
            }
        }

        public IReadOnlyList<IndexSignatureType> IndexSignatures => inner.IndexSignatures;

        public IReadOnlyList<FunctionType> CallSignatures => inner.CallSignatures;

        public IReadOnlyList<ConstructorType> ConstructSignatures => inner.ConstructSignatures;

        public IReadOnlyList<TsType> BaseTypes => inner.BaseTypes;

        public bool? HasDeclaredMembers => inner.HasDeclaredMembers;

        public bool? ContainsPolymorphicThis => inner.ContainsPolymorphicThis;
    }
}
