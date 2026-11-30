using Ubiquitous.Data;

namespace Ubiquitous.Data.Tests;

public sealed class VersionedContentTests
{
    private sealed record Entry(int Key, string Value, IReadOnlyList<string>? GameVersions = null, bool Absent = false)
        : IVersioned;

    private static IReadOnlyList<string> Values(IEnumerable<Entry> entries, string version, Func<Entry, bool>? fits = null) =>
        [.. VersionedContent.For(entries, version, entry => entry.Key, fits ?? (_ => true)).Select(entry => entry.Value)];

    [Fact]
    public void ABaseEntry_AppliesIn114_WithoutAsking()
    {
        Assert.Equal(["base"], Values([new(1, "base")], "1.1.4", _ => false));
        Assert.Equal(["base"], Values([new(1, "base")], "unknown", _ => false));
    }

    [Fact]
    public void ABaseEntry_AppliesInAnotherVersion_OnlyWhereItFits()
    {
        Assert.Equal(["base"], Values([new(1, "base")], "4.2.21", _ => true));
        Assert.Empty(Values([new(1, "base")], "4.2.21", _ => false));
    }

    [Fact]
    public void ATaggedEntry_ReplacesTheBaseInItsVersionsOnly()
    {
        Entry[] entries = [new(1, "base"), new(1, "later", ["2.2.0", "4.2.21"])];

        Assert.Equal(["base"], Values(entries, "1.1.4"));
        Assert.Equal(["later"], Values(entries, "2.2.0"));
        Assert.Equal(["later"], Values(entries, "4.2.21", _ => false));
        Assert.Equal(["base"], Values(entries, "2.5.0"));
    }

    [Fact]
    public void AnAbsentEntry_LeavesTheBaseOutInItsVersions()
    {
        Entry[] entries = [new(1, "base"), new(1, "gone", ["4.2.21"], Absent: true)];

        Assert.Empty(Values(entries, "4.2.21"));
        Assert.Equal(["base"], Values(entries, "2.2.0"));
    }

    [Fact]
    public void ATaggedEntryWithNoBase_AppliesOnlyInItsVersions()
    {
        Entry[] entries = [new(7, "new", ["4.2.21"])];

        Assert.Equal(["new"], Values(entries, "4.2.21"));
        Assert.Empty(Values(entries, "1.1.4"));
    }

    [Fact]
    public void ARange_CoversItsVersionAndEveryLaterOne()
    {
        Entry[] entries = [new(1, "base"), new(1, "later", ["2.2.0+"])];

        Assert.Equal(["base"], Values(entries, "1.1.4"));
        Assert.Equal(["base"], Values(entries, "1.1.5"));
        Assert.Equal(["later"], Values(entries, "2.2.0"));
        Assert.Equal(["later"], Values(entries, "2.5.0"));
        Assert.Equal(["later"], Values(entries, "4.2.21", _ => false));
    }

    [Fact]
    public void AnExactVersion_BeatsARange_AndALaterRangeBeatsAnEarlierOne()
    {
        Entry[] entries =
        [
            new(1, "base"), new(1, "from 2.2", ["2.2.0+"]), new(1, "from 4", ["4.0.0+"]), new(1, "just 4.2.21", ["4.2.21"]),
        ];

        Assert.Equal(["from 2.2"], Values(entries, "2.5.0"));
        Assert.Equal(["from 4"], Values(entries, "4.1.0"));
        Assert.Equal(["just 4.2.21"], Values(entries, "4.2.21"));
        Assert.Equal(["from 4"], Values(entries, "4.3.0"));
    }

    [Fact]
    public void AnAbsentRange_LeavesTheBaseOutFromThereOn_UnlessAnExactEntryBringsItBack()
    {
        Entry[] entries = [new(1, "base"), new(1, "gone", ["2.2.0+"], Absent: true), new(1, "back", ["4.2.21"])];

        Assert.Equal(["base"], Values(entries, "1.1.4"));
        Assert.Empty(Values(entries, "2.5.0"));
        Assert.Equal(["back"], Values(entries, "4.2.21"));
    }

    [Fact]
    public void TheSameRangeOrVersionTwiceForOneKey_IsAProblem_ButAnExactOneInsideARangeIsNot()
    {
        Entry[] clash = [new(1, "a", ["2.2.0+"]), new(1, "b", ["2.2+"])];
        Entry[] nested = [new(1, "a", ["2.2.0+"]), new(1, "b", ["2.2.0"]), new(1, "c", ["4.0.0+"])];

        Assert.Single(VersionedContent.Problems(clash, entry => entry.Key, entry => entry.Value));
        Assert.Empty(VersionedContent.Problems(nested, entry => entry.Key, entry => entry.Value));
    }

    [Theory]
    [InlineData("latest")]
    [InlineData("2.2.0++")]
    [InlineData("+2.2.0")]
    [InlineData("")]
    public void ATagThatIsNeitherAVersionNorARange_IsAProblem(string tag)
    {
        Assert.Single(VersionedContent.Problems([new Entry(1, "odd", [tag])], entry => entry.Key, entry => entry.Value));
    }

    [Fact]
    public void TwoAnswersForOneKeyInOneVersion_AreProblems()
    {
        Entry[] entries =
        [
            new(1, "a"), new(1, "b"),
            new(2, "c", ["2.2.0"]), new(2, "d", ["2.2.0", "4.2.21"]),
            new(3, "e", ["4.2.21"]), new(3, "f", ["2.2.0"]),
        ];

        var problems = VersionedContent.Problems(entries, entry => entry.Key, entry => entry.Value);

        Assert.Equal(2, problems.Count);
        Assert.Contains(problems, problem => problem.Contains("a and b") && problem.Contains("base"));
        Assert.Contains(problems, problem => problem.Contains("c and d") && problem.Contains("2.2.0"));
    }

    [Fact]
    public void AnEntryThatSaysNothingOrNamesAVersionTwice_IsAProblem()
    {
        Entry[] entries = [new(1, "empty", []), new(2, "loose", Absent: true), new(3, "twice", ["2.2.0", "2.2.0"])];

        Assert.Equal(3, VersionedContent.Problems(entries, entry => entry.Key, entry => entry.Value).Count);
    }
}
