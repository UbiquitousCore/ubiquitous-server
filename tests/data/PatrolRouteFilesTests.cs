using Ubiquitous.Data;

namespace Ubiquitous.Data.Tests;

public sealed class PatrolRouteFilesTests
{
    private const string TwoStopRoute = """
        {
          "mapId": 13,
          "routes": [
            { "id": 7, "stops": [ { "x": 1, "y": 2, "z": 3, "pauseSeconds": 4 }, { "x": 5, "y": 6, "z": 7, "pauseSeconds": 0 } ] }
          ]
        }
        """;

    [Fact]
    public void Parse_ReadsStopsAsAClosedLoopWithPausesInMilliseconds()
    {
        var route = Assert.Single(PatrolRouteFiles.Parse(TwoStopRoute, "test.json").Routes);

        Assert.Equal(7u, route.Id);
        Assert.Equal((ushort)13, route.MapId);
        Assert.Equal(0, route.LoopToStopIndex);
        Assert.Equal(new WaypointRouteStop(1, 2, 3, 4000), route.Stops[0]);
        Assert.Equal(new WaypointRouteStop(5, 6, 7, 0), route.Stops[1]);
    }

    [Fact]
    public void AFractionalPause_SurvivesParsingAndFormatting()
    {
        var json = TwoStopRoute.Replace("\"pauseSeconds\": 4", "\"pauseSeconds\": 6.5");

        var file = PatrolRouteFiles.Parse(json, "test.json");

        Assert.Equal(6500, file.Routes[0].Stops[0].PauseMilliseconds);
        Assert.Contains("\"pauseSeconds\": 6.5", PatrolRouteFiles.Format(13, file));
    }

    [Theory]
    [InlineData("""{ "mapId": 1, "routes": [ { "id": 1, "stops": [ { "x": 0, "y": 0, "z": 0, "pauseSeconds": 0 } ] } ] }""")]
    [InlineData("""{ "mapId": 1, "routes": [ { "id": 1, "stops": [ { "x": 0, "y": 0, "z": 0, "pauseSeconds": -1 }, { "x": 1, "y": 0, "z": 0, "pauseSeconds": 0 } ] } ] }""")]
    [InlineData("""{ "mapId": 1 }""")]
    public void Parse_RefusesARouteNobodyCouldWalk(string json)
    {
        Assert.Throws<InvalidDataException>(() => PatrolRouteFiles.Parse(json, "bad.json"));
    }

    [Fact]
    public void AFileWithoutGameVersions_IsOneThatWasRecordedOn114()
    {
        var file = PatrolRouteFiles.Parse(TwoStopRoute, "old.json");

        Assert.Equal([DataManifest.TargetGameVersion], file.GameVersions);
        Assert.True(file.AppliesTo("1.1.4"));
        Assert.True(file.AppliesTo("unknown"));
        Assert.False(file.AppliesTo("2.2.0"));
    }

    [Fact]
    public void AFileNamingNoVersion_IsRefused()
    {
        Assert.Throws<InvalidDataException>(() => PatrolRouteFiles.Parse(
            """{ "mapId": 1, "gameVersions": [], "routes": [] }""", "bad.json"));
    }

    [Fact]
    public void TheVersionsAFileNames_AreWrittenBack()
    {
        var file = PatrolRouteFiles.Parse(TwoStopRoute, "test.json") with { GameVersions = ["2.2.0", "2.5.0"] };

        Assert.Equal(file.GameVersions, PatrolRouteFiles.Parse(PatrolRouteFiles.Format(13, file), "again.json").GameVersions);
    }

    [Fact]
    public void ShippedRoutes_AllNameTheirVersion()
    {
        var files = PatrolRouteFiles.LoadDirectoryByFile(
            Path.Combine(RepositoryRoot(), "content", PatrolRouteFiles.DirectoryName));

        Assert.NotEmpty(files);
        Assert.All(files.Values, file => Assert.Equal([DataManifest.TargetGameVersion], file.GameVersions));
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ubiquitous-server.sln"))) return directory.FullName;
        }

        throw new DirectoryNotFoundException("Could not find ubiquitous-server.sln above the test output directory.");
    }
}
