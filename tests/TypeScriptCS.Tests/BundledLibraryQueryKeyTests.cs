using TypeScriptCS.Semantic;

namespace TypeScriptCS.Tests;

public sealed class BundledLibraryQueryKeyTests
{
    [Fact]
    public void LibraryQueryKey_ComparesExactFieldsOrdinallyAndSurvivesHashCollisions()
    {
        var typeColon = new BundledLibraryLoader.LibraryQueryKey(
            BundledLibraryLoader.LibraryQueryKind.Type,
            "a:b");
        var valueColon = new BundledLibraryLoader.LibraryQueryKey(
            BundledLibraryLoader.LibraryQueryKind.Value,
            "a:b");
        var upper = new BundledLibraryLoader.LibraryQueryKey(
            BundledLibraryLoader.LibraryQueryKind.Type,
            "A:b");
        var withNull = new BundledLibraryLoader.LibraryQueryKey(
            BundledLibraryLoader.LibraryQueryKind.Type,
            "a\0b");
        var empty = new BundledLibraryLoader.LibraryQueryKey(
            BundledLibraryLoader.LibraryQueryKind.Namespace,
            string.Empty);

        Assert.NotEqual(typeColon, valueColon);
        Assert.NotEqual(typeColon, upper);
        Assert.NotEqual(typeColon, withNull);
        Assert.Equal("type:a:b", typeColon.ToLegacyText());
        Assert.Equal("value:a:b", valueColon.ToLegacyText());
        Assert.Equal("type:A:b", upper.ToLegacyText());
        Assert.Equal("type:a\0b", withNull.ToLegacyText());
        Assert.Equal("namespace:", empty.ToLegacyText());
        Assert.Equal(typeColon, new BundledLibraryLoader.LibraryQueryKey(
            BundledLibraryLoader.LibraryQueryKind.Type,
            new string(['a', ':', 'b'])));

        // These two distinct Type names collide under the deterministic FNV-1a bucket
        // hash. Exact field equality must still keep them distinct in a dictionary.
        var collidingLeft = new BundledLibraryLoader.LibraryQueryKey(
            BundledLibraryLoader.LibraryQueryKind.Type,
            "hxvou8120b");
        var collidingRight = new BundledLibraryLoader.LibraryQueryKey(
            BundledLibraryLoader.LibraryQueryKind.Type,
            "efcsu612yw");
        Assert.NotEqual(collidingLeft, collidingRight);
        Assert.Equal(collidingLeft.GetHashCode(), collidingRight.GetHashCode());

        var dictionary = new Dictionary<BundledLibraryLoader.LibraryQueryKey, string>
        {
            [typeColon] = "type-colon",
            [valueColon] = "value-colon",
            [collidingLeft] = "left",
            [collidingRight] = "right",
        };
        Assert.Equal(4, dictionary.Count);
        Assert.Equal("type-colon", dictionary[typeColon]);
        Assert.Equal("value-colon", dictionary[valueColon]);
        Assert.Equal("left", dictionary[collidingLeft]);
        Assert.Equal("right", dictionary[collidingRight]);
    }
}
