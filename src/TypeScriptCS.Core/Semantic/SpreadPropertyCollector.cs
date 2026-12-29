using TypeScriptCS.Syntax;

namespace TypeScriptCS.Semantic;

/// <summary>
/// Collects spreadable properties using the pinned checker's merge-before-normalize order.
/// </summary>
/// <remarks>
/// Provenance: pinned typescript-go commit
/// 89d5d5b2849a0db0957065889ca58536fa6d2e4a, <c>internal/checker/checker.go</c>
/// (<c>getSpreadType</c>, <c>getSpreadSymbol</c>, <c>getPropertiesOfUnionOrIntersectionType</c>,
/// <c>getUnionOrIntersectionProperty</c>, and <c>isSpreadableProperty</c>). An intersection is
/// flattened through its merged properties before set-only accessors become undefined.
/// </remarks>
internal static class SpreadPropertyCollector
{
    private const int MaxDepth = 16;

    internal static bool TryCollect(
        TsType rawType,
        List<TsProperty> target,
        UnionOrIntersectionPropertyResolver propertyResolver,
        Func<TsProperty, bool> isMemberSpreadable,
        Func<ObjectType, bool> canCollectObject,
        Func<TsProperty, TsProperty>? finalizeProperty = null,
        HashSet<TsType>? active = null,
        int depth = 0,
        bool skipUnsupportedIntersectionMembers = false,
        SemanticProgramContext? programContext = null)
    {
        if (depth > MaxDepth)
        {
            return false;
        }

        var type = TypeRelations.Materialize(rawType);
        active ??= new HashSet<TsType>(ReferenceEqualityComparer.Instance);
        if (!active.Add(type))
        {
            return false;
        }

        try
        {
            switch (type)
            {
                case ObjectType obj:
                    if (!canCollectObject(obj))
                    {
                        return false;
                    }

                    AddObjectProperties(obj, target, isMemberSpreadable, finalizeProperty);
                    return true;
                case IntersectionType intersection:
                    return TryCollectIntersection(
                        intersection,
                        target,
                        propertyResolver,
                        isMemberSpreadable,
                        canCollectObject,
                        finalizeProperty,
                        active,
                        depth,
                        skipUnsupportedIntersectionMembers,
                        programContext);
                default:
                    return false;
            }
        }
        finally
        {
            active.Remove(type);
        }
    }

    private static bool TryCollectIntersection(
        IntersectionType intersection,
        List<TsProperty> target,
        UnionOrIntersectionPropertyResolver propertyResolver,
        Func<TsProperty, bool> isMemberSpreadable,
        Func<ObjectType, bool> canCollectObject,
        Func<TsProperty, TsProperty>? finalizeProperty,
        HashSet<TsType> active,
        int depth,
        bool skipUnsupportedIntersectionMembers,
        SemanticProgramContext? programContext)
    {
        var flattenedObjects = new List<ObjectType>();
        if (!TryFlattenIntersectionMembers(
                intersection.Types,
                flattenedObjects,
                canCollectObject,
                active,
                depth + 1,
                skipUnsupportedIntersectionMembers))
        {
            return false;
        }

        var objects = new List<ObjectType>(flattenedObjects.Count);
        var seenObjects = new HashSet<ObjectType>(ReferenceEqualityComparer.Instance);
        foreach (var obj in flattenedObjects)
        {
            if (seenObjects.Add(obj))
            {
                objects.Add(obj);
            }
        }

        if (objects.Count == 0)
        {
            return true;
        }

        if (objects.Count == 1)
        {
            AddObjectProperties(objects[0], target, isMemberSpreadable, finalizeProperty);
            return true;
        }

        var mergedType = IsFlatIntersection(intersection, objects)
            ? intersection
            : IntersectionType.CreateNormalized(objects.Cast<TsType>().ToArray());
        if (mergedType is ObjectType singleObject)
        {
            AddObjectProperties(singleObject, target, isMemberSpreadable, finalizeProperty);
            return true;
        }

        if (mergedType is not IntersectionType mergedIntersection)
        {
            return false;
        }

        var propertyKeys = new List<(TsPropertyKey Key, string Name)>();
        var seenKeys = new HashSet<TsPropertyKey>();
        foreach (var obj in objects)
        {
            foreach (var property in obj.Properties)
            {
                if (seenKeys.Add(property.Key))
                {
                    propertyKeys.Add((property.Key, property.Name));
                }
            }
        }

        var collected = new List<CollectedIntersectionProperty>(propertyKeys.Count);
        foreach (var entry in propertyKeys)
        {
            var resolved = propertyResolver.GetPropertyOfUnionOrIntersectionType(
                mergedIntersection,
                entry.Key,
                entry.Name,
                skipObjectFunctionPropertyAugment: true);
            if (resolved is null)
            {
                continue;
            }

            var contributors = GetContributors(objects, entry.Key);
            if (!IsMergedPropertySpreadable(resolved, contributors, isMemberSpreadable))
            {
                continue;
            }

            collected.Add(new CollectedIntersectionProperty(
                resolved.Property,
                contributors[0],
                IsMergedPropertySetterOnly(resolved, contributors)));
        }

        collected.Sort((left, right) => CompareIntersectionProperties(left, right, programContext));
        foreach (var entry in collected)
        {
            var property = entry.IsSetterOnly
                ? PreserveFirstDeclaration(entry.Property, NormalizeSetonlyAccessor(entry.Property))
                : entry.Property;
            property = PreserveFirstDeclaration(entry.FirstContributor, property);
            target.Add(finalizeProperty is null ? property : finalizeProperty(property));
        }

        return true;
    }

    private static bool TryFlattenIntersectionMembers(
        IReadOnlyList<TsType> members,
        List<ObjectType> objects,
        Func<ObjectType, bool> canCollectObject,
        HashSet<TsType> active,
        int depth,
        bool skipUnsupportedIntersectionMembers)
    {
        if (depth > MaxDepth)
        {
            return false;
        }

        foreach (var rawMember in members)
        {
            var member = TypeRelations.Materialize(rawMember);
            if (!active.Add(member))
            {
                return false;
            }

            try
            {
                switch (member)
                {
                    case ObjectType obj:
                        if (!canCollectObject(obj))
                        {
                            return false;
                        }

                        objects.Add(obj);
                        break;
                    case IntersectionType nested:
                        if (!TryFlattenIntersectionMembers(
                                nested.Types,
                                objects,
                                canCollectObject,
                                active,
                                depth + 1,
                                skipUnsupportedIntersectionMembers))
                        {
                            return false;
                        }

                        break;
                    default:
                        if (!skipUnsupportedIntersectionMembers)
                        {
                            return false;
                        }

                        break;
                }
            }
            finally
            {
                active.Remove(member);
            }
        }

        return true;
    }

    private static bool IsFlatIntersection(
        IntersectionType intersection,
        IReadOnlyList<ObjectType> objects)
    {
        if (intersection.Types.Count != objects.Count)
        {
            return false;
        }

        for (var i = 0; i < objects.Count; i++)
        {
            if (!ReferenceEquals(intersection.Types[i], objects[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static List<TsProperty> GetContributors(
        IReadOnlyList<ObjectType> objects,
        TsPropertyKey key)
    {
        var contributors = new List<TsProperty>();
        var seen = new HashSet<TsProperty>(ReferenceEqualityComparer.Instance);
        foreach (var obj in objects)
        {
            var property = obj.GetProperty(key);
            if (property is not null && seen.Add(property))
            {
                contributors.Add(property);
            }
        }

        return contributors;
    }

    private static int CompareIntersectionProperties(
        CollectedIntersectionProperty left,
        CollectedIntersectionProperty right,
        SemanticProgramContext? programContext)
    {
        // Provenance: pinned typescript-go internal/checker/utilities.go compareSymbolsWorker /
        // checker.go getNamedMembers. Anonymous spread types order members by
        // Symbol.Declarations[0]'s file and position, falling back to the property name.
        // FirstDeclaration keeps the earliest source declaration when Declaration is the
        // paired-accessor getter; object-literal properties carry no accessor Declaration.
        var leftDeclaration = left.FirstContributor.FirstDeclaration ?? left.FirstContributor.Declaration;
        var rightDeclaration = right.FirstContributor.FirstDeclaration ?? right.FirstContributor.Declaration;
        if (leftDeclaration is not null || rightDeclaration is not null)
        {
            if (leftDeclaration is null)
            {
                return 1;
            }

            if (rightDeclaration is null)
            {
                return -1;
            }

            var fileComparison = programContext?.CompareProgramFileOrder(
                leftDeclaration.Source,
                rightDeclaration.Source) ?? string.CompareOrdinal(
                leftDeclaration.Source.FilePath,
                rightDeclaration.Source.FilePath);
            if (fileComparison != 0)
            {
                return fileComparison;
            }

            var positionComparison = leftDeclaration.Span.Start.CompareTo(rightDeclaration.Span.Start);
            if (positionComparison != 0)
            {
                return positionComparison;
            }
        }

        var nameComparison = string.CompareOrdinal(left.Property.Name, right.Property.Name);
        if (nameComparison != 0)
        {
            return nameComparison;
        }

        var kindComparison = left.Property.Key.Kind.CompareTo(right.Property.Key.Kind);
        return kindComparison != 0
            ? kindComparison
            : string.CompareOrdinal(left.Property.Key.Value, right.Property.Key.Value);
    }

    private static void AddObjectProperties(
        ObjectType obj,
        List<TsProperty> target,
        Func<TsProperty, bool> isMemberSpreadable,
        Func<TsProperty, TsProperty>? finalizeProperty)
    {
        foreach (var property in obj.Properties)
        {
            if (!isMemberSpreadable(property))
            {
                continue;
            }

            var collected = IsSetterOnlyAccessor(property)
                ? PreserveFirstDeclaration(property, NormalizeSetonlyAccessor(property))
                : property;
            target.Add(finalizeProperty is null ? collected : finalizeProperty(collected));
        }
    }

    private static TsProperty PreserveFirstDeclaration(TsProperty source, TsProperty result)
    {
        if (result.FirstDeclaration is not null)
        {
            return result;
        }

        var firstDeclaration = source.FirstDeclaration ?? source.Declaration;
        return firstDeclaration is null ? result : result with { FirstDeclaration = firstDeclaration };
    }

    private static bool IsMergedPropertySpreadable(
        UnionOrIntersectionPropertyResult resolved,
        IReadOnlyList<TsProperty> contributors,
        Func<TsProperty, bool> isMemberSpreadable)
    {
        if (contributors.Count == 0)
        {
            return false;
        }

        if (contributors.Count == 1 || ReferenceEquals(resolved.Property, contributors[0]))
        {
            return isMemberSpreadable(contributors[0]);
        }

        // Synthetic merged properties report private when any constituent is private, public
        // when a public constituent exists (even alongside a protected one), otherwise protected.
        var flags = resolved.Property.CheckFlags;
        if (flags.HasAny(CheckFlags.ContainsPrivate) ||
            (!flags.HasAny(CheckFlags.ContainsPublic) && flags.HasAny(CheckFlags.ContainsProtected)))
        {
            return false;
        }

        if (contributors.Any(static property => IsPrivateIdentifierClassElement(property.Declaration)))
        {
            return false;
        }

        var firstAccessorKind = GetAccessorKind(contributors[0]);
        if (firstAccessorKind == AccessorMemberKind.None ||
            !contributors.All(property => GetAccessorKind(property) == firstAccessorKind))
        {
            return true;
        }

        return contributors.All(static property => !IsClassPrototypeMember(property));
    }

    private static bool IsMergedPropertySetterOnly(
        UnionOrIntersectionPropertyResult resolved,
        IReadOnlyList<TsProperty> contributors)
    {
        if (contributors.Count == 0)
        {
            return false;
        }

        if (contributors.Count == 1 || ReferenceEquals(resolved.Property, contributors[0]))
        {
            return IsSetterOnlyAccessor(contributors[0]);
        }

        return contributors.All(IsSetterOnlyAccessor);
    }

    private static TsProperty NormalizeSetonlyAccessor(TsProperty property) =>
        property with
        {
            Type = PrimitiveType.Undefined,
            WriteType = null,
            IsReadonly = false,
            IsMethod = false,
            Declaration = null,
        };

    private static bool IsSetterOnlyAccessor(TsProperty property) =>
        IsSetterAccessor(property) && !IsGetterAccessor(property);

    private static bool IsGetterAccessor(TsProperty property) =>
        property.Declaration is MethodSignatureSyntax { AccessorKind: AccessorKind.Get } or
            GetAccessorDeclarationSyntax;

    private static bool IsSetterAccessor(TsProperty property) =>
        property.Declaration is MethodSignatureSyntax { AccessorKind: AccessorKind.Set } or
            SetAccessorDeclarationSyntax;

    private static AccessorMemberKind GetAccessorKind(TsProperty property)
    {
        var isGetter = IsGetterAccessor(property);
        // C# keeps one declaration for a getter/setter pair; a getter that was made
        // writable by its paired setter represents both accessor kinds.
        var isSetter = IsSetterAccessor(property) || (isGetter && !property.IsReadonly);
        return (isGetter, isSetter) switch
        {
            (true, true) => AccessorMemberKind.Both,
            (true, false) => AccessorMemberKind.Get,
            (false, true) => AccessorMemberKind.Set,
            _ => AccessorMemberKind.None,
        };
    }

    private static bool IsClassPrototypeMember(TsProperty property) =>
        property.Declaration is MethodDeclarationSyntax or GetAccessorDeclarationSyntax or SetAccessorDeclarationSyntax &&
        property.CheckFlags.HasAny(
            CheckFlags.ContainsPublic |
            CheckFlags.ContainsProtected |
            CheckFlags.ContainsPrivate |
            CheckFlags.ContainsStatic);

    private static bool IsPrivateIdentifierClassElement(SyntaxNode? declaration) => declaration switch
    {
        PropertyDeclarationSyntax { Name: LiteralNameSyntax { Kind: SyntaxKind.PrivateIdentifier } } => true,
        MethodDeclarationSyntax { Name: LiteralNameSyntax { Kind: SyntaxKind.PrivateIdentifier } } => true,
        GetAccessorDeclarationSyntax { Name: LiteralNameSyntax { Kind: SyntaxKind.PrivateIdentifier } } => true,
        SetAccessorDeclarationSyntax { Name: LiteralNameSyntax { Kind: SyntaxKind.PrivateIdentifier } } => true,
        _ => false,
    };

    private enum AccessorMemberKind
    {
        None,
        Get,
        Set,
        Both,
    }

    private sealed record CollectedIntersectionProperty(
        TsProperty Property,
        TsProperty FirstContributor,
        bool IsSetterOnly);
}
