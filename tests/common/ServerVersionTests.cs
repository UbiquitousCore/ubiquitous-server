using Ubiquitous.Common;

namespace Ubiquitous.Common.Tests;

public class ServerVersionTests
{
    [Fact]
    public void ARevisionAndDate_AreShownAfterTheVersion_TheRevisionShortened()
    {
        Assert.Equal("0.1.0 (4798e79, 2026-12-10)",
            ServerVersion.Describe("0.1.0+4798e79c1a2b3d4e5f60718293a4b5c6d7e8f901", "2026-12-10"));
    }

    [Fact]
    public void WithoutADate_OnlyTheRevisionIsShown()
    {
        Assert.Equal("0.1.0 (4798e79)", ServerVersion.Describe("0.1.0+4798e79", null));
    }

    [Fact]
    public void WithoutARevision_TheVersionStandsAlone()
    {
        Assert.Equal("0.1.0", ServerVersion.Describe("0.1.0", ""));
    }

    [Fact]
    public void ThisBuild_NamesTheVersionItWasBuiltAs()
    {
        Assert.StartsWith("0.1.0", ServerVersion.Current);
    }
}
