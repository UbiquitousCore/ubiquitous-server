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
        var entry = Assert.Single(PatrolRouteFiles.Parse(TwoStopRoute, "test.json").Entries);
        var route = entry.Route;
        Assert.Null(entry.GameVersions);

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

        Assert.Equal(6500, file.Entries[0].Route.Stops[0].PauseMilliseconds);
        Assert.Contains("\"pauseSeconds\": 6.5", PatrolRouteFiles.Format(file));
    }

    [Theory]
    [InlineData("""{ "mapId": 1, "routes": [ { "id": 1, "stops": [ { "x": 0, "y": 0, "z": 0, "pauseSeconds": 0 } ] } ] }""")]
    [InlineData("""{ "mapId": 1, "routes": [ { "id": 1, "stops": [ { "x": 0, "y": 0, "z": 0, "pauseSeconds": -1 }, { "x": 1, "y": 0, "z": 0, "pauseSeconds": 0 } ] } ] }""")]
    [InlineData("""{ "mapId": 1 }""")]
    public void Parse_RefusesARouteNobodyCouldWalk(string json)
    {
        Assert.Throws<InvalidDataException>(() => PatrolRouteFiles.Parse(json, "bad.json"));
    }

    [Theory]
    [InlineData("""{ "mapId": 1, "routes": [ { "id": 1, "gameVersions": [], "stops": [ { "x": 0, "y": 0, "z": 0, "pauseSeconds": 0 }, { "x": 1, "y": 0, "z": 0, "pauseSeconds": 0 } ] } ] }""")]
    [InlineData("""{ "mapId": 1, "routes": [ { "id": 1, "absent": true } ] }""")]
    [InlineData("""{ "mapId": 1, "routes": [ { "id": 1, "gameVersions": ["2.2.0"], "absent": true, "stops": [ { "x": 0, "y": 0, "z": 0, "pauseSeconds": 0 } ] } ] }""")]
    public void Parse_RefusesAVersionTagThatSaysNothing(string json)
    {
        Assert.Throws<InvalidDataException>(() => PatrolRouteFiles.Parse(json, "bad.json"));
    }

    [Fact]
    public void EachRoute_KeepsItsOwnVersionsAndAbsence_ThroughFormatting()
    {
        var json = """
            { "mapId": 13, "routes": [
              { "id": 7, "stops": [ { "x": 1, "y": 2, "z": 3, "pauseSeconds": 0 }, { "x": 5, "y": 6, "z": 7, "pauseSeconds": 0 } ] },
              { "id": 7, "gameVersions": ["2.2.0", "2.5.0"], "stops": [ { "x": 9, "y": 2, "z": 3, "pauseSeconds": 0 }, { "x": 5, "y": 6, "z": 7, "pauseSeconds": 0 } ] },
              { "id": 7, "gameVersions": ["4.2.21"], "absent": true } ] }
            """;

        var again = PatrolRouteFiles.Parse(PatrolRouteFiles.Format(PatrolRouteFiles.Parse(json, "a.json")), "b.json");

        Assert.Equal(3, again.Entries.Count);
        Assert.Null(again.Entries[0].GameVersions);
        Assert.Equal(["2.2.0", "2.5.0"], again.Entries[1].GameVersions);
        Assert.Equal(9f, again.Entries[1].Route.Stops[0].X);
        Assert.True(again.Entries[2].Absent);
    }

    [Fact]
    public void ABaseRoute_FitsWhereASpawnNamingItStandsNearItsWalk()
    {
        var route = PatrolRouteFiles.Parse(TwoStopRoute, "test.json").Entries[0].Route;
        CreatureSpawnDefinition Spawn(ushort map, uint patrol, float x) => new(1, map, 100, x, 2, 3, 0, PatrolRouteId: patrol);

        Assert.True(PatrolRouteFiles.Fits(route, [Spawn(13, 7, 15)]));
        Assert.False(PatrolRouteFiles.Fits(route, [Spawn(13, 7, 40)]));
        Assert.False(PatrolRouteFiles.Fits(route, [Spawn(13, 8, 1)]));
        Assert.False(PatrolRouteFiles.Fits(route, [Spawn(14, 7, 1)]));
    }

    [Fact]
    public void ShippedRoutes_AreAll114sBase_AndGiveEachVersionOneRoutePerId()
    {
        var files = PatrolRouteFiles.LoadDirectoryByFile(
            Path.Combine(RepositoryRoot(), "content", PatrolRouteFiles.DirectoryName));
        var entries = files.Values.SelectMany(file => file.Entries).ToList();

        Assert.NotEmpty(entries);
        Assert.Empty(VersionedContent.Problems(entries, entry => entry.Id, entry => $"route {entry.Id}"));
        Assert.All(entries, entry => Assert.True(entry.GameVersions is not null || !entry.Absent));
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
