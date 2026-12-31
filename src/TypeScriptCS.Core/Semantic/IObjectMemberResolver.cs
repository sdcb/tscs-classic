namespace TypeScriptCS.Semantic;

internal interface IObjectMemberResolver
{
    IReadOnlyList<TsProperty> Properties { get; }

    IReadOnlyList<IndexSignatureType> IndexSignatures { get; }

    IReadOnlyList<FunctionType> CallSignatures { get; }

    IReadOnlyList<ConstructorType> ConstructSignatures { get; }

    IReadOnlyList<TsType> BaseTypes { get; }

    bool? HasDeclaredMembers { get; }

    bool? ContainsPolymorphicThis { get; }
}
