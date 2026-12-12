namespace Configurator.Core.Tests.Definitions;

using Configurator.Core.Definitions;

internal sealed class DefinitionPathTests
{
    [Test]
    [Arguments("", "/a", true, true)]
    [Arguments("/", "/a", false, false)]
    [Arguments("/", "//a", true, true)]
    [Arguments("/a", "/a", true, true)]
    [Arguments("/a", "/ab", false, false)]
    [Arguments("/a", "/A/b", false, false)]
    [Arguments("/a/b", "/a", false, true)]
    [Arguments("/a/b", "/a/c", false, false)]
    [Arguments("/a~1b", "/a/b", false, false)]
    [Arguments("/a~1b", "/a~1b/~01", true, true)]
    public async Task AncestryUsesWholeOrdinalSegments(string first, string second, bool prefix, bool overlap)
    {
        DefinitionPath left = DefinitionPath.Parse(first);
        DefinitionPath right = DefinitionPath.Parse(second);
        await Assert.That(left.IsPrefixOf(right)).IsEqualTo(prefix);
        await Assert.That(left.Overlaps(right)).IsEqualTo(overlap);
        await Assert.That(right.Overlaps(left)).IsEqualTo(overlap);
    }

    [Test]
    public async Task StructuralKeysKeepLiteralSegmentsDistinctEvenWithHashCollisions()
    {
        string[][] segments = [[], [""], ["/"], ["~"], ["~1"], ["0"], ["00"], ["a/b"], ["a", "b"]];
        string[] pointers = ["", "/", "/~1", "/~0", "/~01", "/0", "/00", "/a~1b", "/a/b"];
        var values = new Dictionary<DefinitionPath, int>(new CollidingPathComparer());
        for (int index = 0; index < segments.Length; index++)
            values.Add(DefinitionPath.FromSegments(segments[index]), index);

        await Assert.That(values.Count).IsEqualTo(9);
        for (int index = 0; index < pointers.Length; index++)
        {
            DefinitionPath parsed = DefinitionPath.Parse(pointers[index]);
            DefinitionPath copied = DefinitionPath.FromSegments(segments[index].ToList());
            await Assert.That(values[parsed]).IsEqualTo(index);
            await Assert.That(copied.Equals(parsed)).IsTrue();
            await Assert.That(copied.GetHashCode()).IsEqualTo(parsed.GetHashCode());
            await Assert.That(copied.ToPointer()).IsEqualTo(pointers[index]);
        }
    }

    [Test]
    public async Task DictionaryIdentitySurvivesCallerCollectionMutation()
    {
        var segments = new List<string> { "a/b", "~", "0" };
        DefinitionPath key = DefinitionPath.FromSegments(segments);
        var values = new Dictionary<DefinitionPath, string> { [key] = "retained" };
        int hash = key.GetHashCode();
        segments[0] = "replacement";
        segments.Clear();

        await Assert.That(values[DefinitionPath.Parse("/a~1b/~0/0")]).IsEqualTo("retained");
        await Assert.That(key.GetHashCode()).IsEqualTo(hash);
        string[] expected = ["a/b", "~", "0"];
        await Assert.That(key.Segments.SequenceEqual(expected)).IsTrue();
    }

    [Test]
    public async Task EmptyPathAndOutOfBoundsSegmentsCannotSelectAnArrayElement()
    {
        DefinitionPath empty = DefinitionPath.FromSegments([]);
        await Assert.That(empty.ToPointer()).IsEmpty();
        await Assert.That(empty.TryGetArrayIndex(0, out _)).IsFalse();

        DefinitionPath indexed = DefinitionPath.FromSegments(["0", "7", "08", "1x"]);
        await Assert.That(indexed.TryGetArrayIndex(-1, out _)).IsFalse();
        await Assert.That(indexed.TryGetArrayIndex(0, out int first)).IsTrue();
        await Assert.That(first).IsEqualTo(0);
        await Assert.That(indexed.TryGetArrayIndex(1, out int second)).IsTrue();
        await Assert.That(second).IsEqualTo(7);
        await Assert.That(indexed.TryGetArrayIndex(2, out _)).IsFalse();
        await Assert.That(indexed.TryGetArrayIndex(3, out _)).IsFalse();
        await Assert.That(indexed.TryGetArrayIndex(4, out _)).IsFalse();
    }

    [Test]
    public async Task DepthLimitAppliesToBothMaterializedAndStreamingSegments()
    {
        string[] allowed = Enumerable.Repeat("x", 32).ToArray();
        await Assert.That(DefinitionPath.FromSegments(allowed).Segments.Count).IsEqualTo(32);
        await Assert.That(DefinitionPath.FromSegments(allowed.Where(_ => true)).Segments.Count).IsEqualTo(32);
        await Assert.That(() => DefinitionPath.FromSegments(allowed.Append("x").ToArray())).Throws<DefinitionException>();
        await Assert.That(() => DefinitionPath.FromSegments(allowed.Append("x"))).Throws<DefinitionException>();
    }

    [Test]
    public async Task SegmentConstructionPreservesEscapedPointerLengthLimit()
    {
        DefinitionPath boundary = DefinitionPath.FromSegments([new string('/', 32_767) + "x"]);
        await Assert.That(boundary.ToPointer().Length).IsEqualTo(65_536);
        await Assert.That(() => DefinitionPath.FromSegments([new string('/', 32_768)]))
            .Throws<DefinitionException>();
    }

    private sealed class CollidingPathComparer : IEqualityComparer<DefinitionPath>
    {
        public bool Equals(DefinitionPath? left, DefinitionPath? right) => left == right;
        public int GetHashCode(DefinitionPath path) => 0;
    }
}
