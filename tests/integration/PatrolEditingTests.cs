using Ubiquitous.Data;
using Ubiquitous.Game;
using Ubiquitous.Persistence;
using Ubiquitous.Protocol.Web;
using Ubiquitous.Server;

namespace Ubiquitous.Integration.Tests;

public sealed class PatrolEditingTests : IDisposable
{
    private const string TwoStops = """
        {"mapId": 13, "routes": [{"id": 4541, "stops": [
          {"x": 1.5, "y": 2, "z": 3, "pauseSeconds": 6},
          {"x": 10, "y": 2, "z": 3, "pauseSeconds": 0}]}]}
        """;

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("ubiquitous-patrols-");

    public void Dispose() => _directory.Delete(recursive: true);

    [Fact]
    public async Task AnAdmin_SavesARouteFile_AndTheServerWalksItAtOnce()
    {
        var library = PatrolRouteLibrary.Load(_directory.FullName);
        var session = await SessionAsync(admin: true, library);

        var saved = await SendAsync(session, WebMessageTypes.PatrolSave, new { fileName = "greenmont.json", text = TwoStops });

        Assert.Contains(saved, m => m.Contains("\"type\":\"patrol.saved\"") && m.Contains("\"routes\":1"));
        Assert.True(library.TryGet(4541, out var route));
        Assert.Equal(6000, route.Stops[0].PauseMilliseconds);
        var written = Assert.Single(PatrolRouteFiles.LoadDirectoryByFile(_directory.FullName)).Value;
        Assert.Equal(1.5f, Assert.Single(written.Entries).Route.Stops[0].X);
    }

    [Fact]
    public async Task TheSavedFile_IsWhatTheServerSendsBackForThatMap()
    {
        var library = PatrolRouteLibrary.Load(_directory.FullName);
        var session = await SessionAsync(admin: true, library);
        await SendAsync(session, WebMessageTypes.PatrolSave, new { fileName = "greenmont.json", text = TwoStops });

        var file = await SendAsync(session, WebMessageTypes.PatrolRequest, new { });

        var reply = Assert.Single(file, m => m.Contains("\"type\":\"patrol.file\""));
        Assert.Contains("\"fileName\":\"greenmont.json\"", reply);
        Assert.Contains("4541", reply);
    }

    [Fact]
    public async Task AMapWithNoFile_IsAnsweredWithNone()
    {
        var session = await SessionAsync(admin: true, PatrolRouteLibrary.Load(_directory.FullName));

        var file = await SendAsync(session, WebMessageTypes.PatrolRequest, new { });

        var reply = Assert.Single(file, m => m.Contains("\"type\":\"patrol.file\""));
        Assert.DoesNotContain("\"fileName\":\"", reply);
        Assert.Contains("\"mapId\":13", reply);
    }

    [Fact]
    public async Task APlayerWhoIsNotAnAdmin_IsRefused()
    {
        var library = PatrolRouteLibrary.Load(_directory.FullName);
        var session = await SessionAsync(admin: false, library);

        var refused = await SendAsync(session, WebMessageTypes.PatrolSave, new { fileName = "greenmont.json", text = TwoStops });

        Assert.Contains(refused, m => m.Contains("\"forbidden\""));
        Assert.False(library.TryGet(4541, out _));
        Assert.Empty(_directory.GetFiles());
    }

    [Theory]
    [InlineData("../escape.json")]
    [InlineData("Greenmont.json")]
    [InlineData("greenmont.txt")]
    public async Task AFileNameThatIsNotAPlainLowerCaseName_IsRefused(string fileName)
    {
        var session = await SessionAsync(admin: true, PatrolRouteLibrary.Load(_directory.FullName));

        var refused = await SendAsync(session, WebMessageTypes.PatrolSave, new { fileName, text = TwoStops });

        Assert.Contains(refused, m => m.Contains("\"patrol_refused\""));
        Assert.Empty(_directory.GetFiles());
    }

    [Fact]
    public async Task ARouteTheServerWouldNotRead_IsRefused()
    {
        var session = await SessionAsync(admin: true, PatrolRouteLibrary.Load(_directory.FullName));
        const string oneStop = """{"mapId": 13, "routes": [{"id": 9, "stops": [{"x": 0, "y": 0, "z": 0, "pauseSeconds": 0}]}]}""";

        var refused = await SendAsync(session, WebMessageTypes.PatrolSave, new { fileName = "greenmont.json", text = oneStop });

        Assert.Contains(refused, m => m.Contains("\"patrol_refused\"") && m.Contains("at least 2 stops"));
    }

    [Fact]
    public void ARouteAlreadyPlacedInAnotherFile_IsRefused()
    {
        var library = PatrolRouteLibrary.Load(_directory.FullName);
        library.Save("greenmont.json", TwoStops);

        var again = library.Save("elsewhere.json", TwoStops);

        Assert.Contains("Route 4541 in greenmont.json and Route 4541 in elsewhere.json", again.Refusal);
    }

    [Fact]
    public void ASavedFile_IsReadBackTheSameOnTheNextStart()
    {
        PatrolRouteLibrary.Load(_directory.FullName).Save("greenmont.json", TwoStops);

        var restarted = PatrolRouteLibrary.Load(_directory.FullName);

        Assert.True(restarted.TryGet(4541, out var route));
        Assert.Equal(2, route.Stops.Count);
    }

    [Fact]
    public void TheSameRouteIdTwiceForOneVersion_RefusesToStart()
    {
        File.WriteAllText(Path.Combine(_directory.FullName, "a.json"), TwoStops);
        File.WriteAllText(Path.Combine(_directory.FullName, "b.json"), TwoStops);

        Assert.Throws<InvalidDataException>(() => PatrolRouteLibrary.Load(_directory.FullName));
    }

    // Route 4541's base walk starts at (1.5, 2, 3) on map 13.
    private static readonly CreatureSpawnDefinition WalkerOn4541 = new(1, 13, 100, 2, 2, 3, 0, PatrolRouteId: 4541);
    private static readonly CreatureSpawnDefinition WalkerElsewhere = new(1, 13, 100, 400, 2, 3, 0, PatrolRouteId: 4541);

    private static string Tagged(string route, string versions, string? x = null) =>
        (x is null ? route : route.Replace("1.5", x)).Replace("\"id\": 4541,", $"\"id\": 4541, \"gameVersions\": [{versions}],");

    [Fact]
    public void A114Route_IsWalkedInAnotherVersion_OnlyWhereItsPatrolStillStands()
    {
        File.WriteAllText(Path.Combine(_directory.FullName, "greenmont.json"), TwoStops);

        Assert.True(PatrolRouteLibrary.Load(_directory.FullName, "1.1.4").TryGet(4541, out _));
        Assert.True(PatrolRouteLibrary.Load(_directory.FullName, "4.2.21", [WalkerOn4541]).TryGet(4541, out _));
        var moved = PatrolRouteLibrary.Load(_directory.FullName, "4.2.21", [WalkerElsewhere]);
        Assert.Empty(moved.All);
    }

    [Fact]
    public void ARouteTaggedForVersions_ReplacesTheBaseThere_AndAnAbsentOneRemovesIt()
    {
        var both = """{"mapId": 13, "routes": [""" + Body(TwoStops) + "," + Body(Tagged(TwoStops, "\"2.2.0\", \"2.5.0\"", "7"))
            + """, {"id": 4541, "gameVersions": ["4.2.21"], "absent": true}]}""";
        File.WriteAllText(Path.Combine(_directory.FullName, "greenmont.json"), both);

        PatrolRouteLibrary.Load(_directory.FullName, "1.1.4").TryGet(4541, out var seen);
        PatrolRouteLibrary.Load(_directory.FullName, "2.5.0").TryGet(4541, out var later);

        Assert.Equal(1.5f, seen.Stops[0].X);
        Assert.Equal(7f, later.Stops[0].X);
        Assert.Empty(PatrolRouteLibrary.Load(_directory.FullName, "4.2.21", [WalkerOn4541]).All);
    }

    [Fact]
    public void ARouteChangedOnALaterVersion_IsSavedAsThatVersionsOwn_LeavingTheBaseAlone()
    {
        File.WriteAllText(Path.Combine(_directory.FullName, "greenmont.json"), TwoStops);
        var library = PatrolRouteLibrary.Load(_directory.FullName, "2.2.0", [WalkerOn4541]);

        Assert.Null(library.Save("greenmont.json", TwoStops.Replace("1.5", "7")).Refusal);

        var entries = Assert.Single(PatrolRouteFiles.LoadDirectoryByFile(_directory.FullName)).Value.Entries;
        Assert.Equal(2, entries.Count);
        Assert.Equal(1.5f, entries.Single(entry => entry.GameVersions is null).Route.Stops[0].X);
        Assert.Equal(7f, entries.Single(entry => entry.GameVersions is ["2.2.0"]).Route.Stops[0].X);
        Assert.True(PatrolRouteLibrary.Load(_directory.FullName, "1.1.4").TryGet(4541, out var seen));
        Assert.Equal(1.5f, seen.Stops[0].X);
    }

    [Fact]
    public void ARouteSavedUnchangedOnALaterVersion_AddsNothing_AndOneLeftOutIsMarkedAbsent()
    {
        var two = """{"mapId": 13, "routes": [""" + Body(TwoStops) + "," + Body(TwoStops.Replace("4541", "4542")) + "]}";
        File.WriteAllText(Path.Combine(_directory.FullName, "greenmont.json"), two);
        var library = PatrolRouteLibrary.Load(_directory.FullName, "2.2.0", [WalkerOn4541, WalkerOn4541 with { PatrolRouteId = 4542 }]);

        Assert.Null(library.Save("greenmont.json", TwoStops).Refusal);

        var entries = Assert.Single(PatrolRouteFiles.LoadDirectoryByFile(_directory.FullName)).Value.Entries;
        Assert.Equal(3, entries.Count);
        Assert.Contains(entries, entry => entry.Id == 4542 && entry.Absent && entry.GameVersions is ["2.2.0"]);
        Assert.False(library.TryGet(4542, out _));
        Assert.True(library.TryGet(4541, out _));
    }

    [Fact]
    public void SavingOnAVersionSharingATaggedRoute_SplitsItsVersions()
    {
        File.WriteAllText(Path.Combine(_directory.FullName, "greenmont.json"), Tagged(TwoStops, "\"2.2.0\", \"2.5.0\""));
        var library = PatrolRouteLibrary.Load(_directory.FullName, "2.5.0", [WalkerOn4541]);

        Assert.Null(library.Save("greenmont.json", TwoStops.Replace("1.5", "9")).Refusal);

        var entries = Assert.Single(PatrolRouteFiles.LoadDirectoryByFile(_directory.FullName)).Value.Entries;
        Assert.Contains(entries, entry => entry.GameVersions is ["2.2.0"] && entry.Route.Stops[0].X == 1.5f);
        Assert.Contains(entries, entry => entry.GameVersions is ["2.5.0"] && entry.Route.Stops[0].X == 9f);
    }

    [Fact]
    public void SavingOnAVersionARangeCovers_AddsAnExactEntry_AndNeverSplitsTheRange()
    {
        var both = """{"mapId": 13, "routes": [""" + Body(TwoStops) + "," + Body(Tagged(TwoStops, "\"2.2.0+\"", "7")) + "]}";
        File.WriteAllText(Path.Combine(_directory.FullName, "greenmont.json"), both);
        var library = PatrolRouteLibrary.Load(_directory.FullName, "4.2.21", [WalkerOn4541]);

        Assert.Null(library.Save("greenmont.json", TwoStops.Replace("1.5", "7")).Refusal);
        Assert.Equal(2, Assert.Single(PatrolRouteFiles.LoadDirectoryByFile(_directory.FullName)).Value.Entries.Count);

        Assert.Null(library.Save("greenmont.json", TwoStops.Replace("1.5", "9")).Refusal);
        var entries = Assert.Single(PatrolRouteFiles.LoadDirectoryByFile(_directory.FullName)).Value.Entries;
        Assert.Contains(entries, entry => entry.GameVersions is ["2.2.0+"] && entry.Route.Stops[0].X == 7f);
        Assert.Contains(entries, entry => entry.GameVersions is ["4.2.21"] && entry.Route.Stops[0].X == 9f);
        Assert.True(PatrolRouteLibrary.Load(_directory.FullName, "2.5.0").TryGet(4541, out var between));
        Assert.Equal(7f, between.Stops[0].X);
    }

    [Fact]
    public void TheEditor_IsSentThisVersionsRoutes_WithoutTags()
    {
        var both = """{"mapId": 13, "routes": [""" + Body(TwoStops) + "," + Body(Tagged(TwoStops, "\"2.2.0\"", "7")) + "]}";
        File.WriteAllText(Path.Combine(_directory.FullName, "greenmont.json"), both);

        var text = PatrolRouteLibrary.Load(_directory.FullName, "2.2.0").FileFor(13)!.Value.Text;

        Assert.DoesNotContain("gameVersions", text);
        Assert.Equal(7f, Assert.Single(PatrolRouteFiles.Parse(text, "sent.json").Entries).Route.Stops[0].X);
    }

    [Fact]
    public void ARouteSentWithVersionTags_IsRefused()
    {
        var library = PatrolRouteLibrary.Load(_directory.FullName);

        Assert.Contains("without game versions", library.Save("greenmont.json", Tagged(TwoStops, "\"2.2.0\"")).Refusal);
    }

    private static string Body(string file)
    {
        var start = file.IndexOf("{\"id\"", StringComparison.Ordinal);
        var end = file.LastIndexOf("]}", StringComparison.Ordinal);
        return file[start..end];
    }

    private static async Task<PlaySession> SessionAsync(bool admin, PatrolRouteLibrary patrols)
    {
        var session = TestSessions.Create(
            new InMemoryAccountStore("developer", "dev-secret", isAdmin: admin),
            new InMemoryCharacterStore([new CharacterRecord(
                "char-a", 1, "Ayla", 1, 2, 3, 4, 5, 6, 7, 8, 13, 1, 2, 3, 4, [100, 200])]),
            [], content: GameContent.Development, patrols: patrols);
        await SendAsync(session, WebMessageTypes.AccountLogin, new LoginRequest("developer", "dev-secret"));
        await SendAsync(session, WebMessageTypes.CharactersChoose, new ChooseCharacterRequest("Ayla"));
        return session;
    }

    private static Task<IReadOnlyList<string>> SendAsync(PlaySession session, string type, object payload) =>
        session.HandleTextAsync(WebMessageJson.Serialize(WebMessageEnvelope.Create(type, 1, payload)));
}
