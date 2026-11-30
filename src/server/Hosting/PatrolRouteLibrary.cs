using Ubiquitous.Data;

namespace Ubiquitous.Server;

public sealed record PatrolRouteSave(int RouteCount, string? Refusal = null);

// The placed patrol routes this server's game version walks, and the files they come from. A file
// holds every version's routes for one map; the editor sees and saves only this version's, and the
// library writes them back as the base (on 1.1.4) or as this version's own entries.
public sealed class PatrolRouteLibrary
{
    private readonly string? _directory;
    private readonly string _gameVersion;
    // Spawns by the map and route they name, so a route's fit looks only at its own patrols.
    private readonly ILookup<(ushort Map, uint Route), CreatureSpawnDefinition> _patrols;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, PatrolRouteFile> _byFile = new(StringComparer.Ordinal);
    // Worked out whenever the files change, and swapped whole, so walkers read them without a lock.
    private volatile Dictionary<uint, WaypointRouteDefinition> _byId = [];
    private volatile Dictionary<ushort, (string FileName, string Text)> _editorFiles = [];

    private PatrolRouteLibrary(
        string? directory, string? gameVersion, IReadOnlyList<CreatureSpawnDefinition>? spawns,
        IReadOnlyDictionary<string, PatrolRouteFile> byFile)
    {
        _directory = directory;
        _gameVersion = GameVersions.PlaysAs(gameVersion);
        _patrols = (spawns ?? []).Where(spawn => spawn.PatrolRouteId != 0)
            .ToLookup(spawn => (spawn.MapId, spawn.PatrolRouteId));
        foreach (var (file, routes) in byFile) _byFile[file] = routes;
        if (Problems(_byFile).FirstOrDefault() is { } problem) throw new InvalidDataException(problem);
        Resolve();
    }

    private void Resolve()
    {
        _byId = Effective(_byFile.Values.SelectMany(file => file.Entries));
        var editorFiles = new Dictionary<ushort, (string, string)>();
        foreach (var (name, file) in _byFile)
        {
            if (name.Length == 0 || editorFiles.ContainsKey(file.MapId)) continue;
            var walked = Effective(file.Entries).Values.OrderBy(route => route.Id)
                .Select(route => new PatrolRouteEntry(route)).ToList();
            editorFiles[file.MapId] = (name, PatrolRouteFiles.Format(new PatrolRouteFile(file.MapId, walked)));
        }

        _editorFiles = editorFiles;
    }

    // `spawns` are this package's creature spawns, which decide whether a 1.1.4 route still fits another version.
    public static PatrolRouteLibrary Load(
        string directory, string? gameVersion = null, IReadOnlyList<CreatureSpawnDefinition>? spawns = null) =>
        new(directory, gameVersion, spawns, PatrolRouteFiles.LoadDirectoryByFile(directory));

    public static PatrolRouteLibrary Fixed(IReadOnlyDictionary<uint, WaypointRouteDefinition> routes) =>
        new(null, null, null, new Dictionary<string, PatrolRouteFile>
        {
            [string.Empty] = new(0, [.. routes.Values.Select(route => new PatrolRouteEntry(route))]),
        });

    public IReadOnlyDictionary<uint, WaypointRouteDefinition> All => _byId;

    public bool TryGet(uint routeId, out WaypointRouteDefinition route) => _byId.TryGetValue(routeId, out route!);

    // This version's routes on a map, as the editor shows them: plain, without version tags.
    public (string FileName, string Text)? FileFor(ushort mapId) =>
        _editorFiles.TryGetValue(mapId, out var file) ? file : null;

    public PatrolRouteSave Save(string fileName, string json)
    {
        if (_directory is null) return new(0, "This server has no content directory to save patrol routes in.");
        if (!PatrolRouteFiles.IsSafeFileName(fileName))
            return new(0, "A route file is named in lower case, like map-13.json.");

        PatrolRouteFile saved;
        try
        {
            saved = PatrolRouteFiles.Parse(json, fileName);
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
        {
            return new(0, ex.Message);
        }

        if (saved.Entries.Count == 0) return new(0, "The file has no routes to save.");
        if (saved.Entries.Any(entry => entry.GameVersions is not null || entry.Absent))
            return new(0, "Send the routes this server walks, without game versions; the server tags them.");

        lock (_gate)
        {
            _byFile.TryGetValue(fileName, out var existing);
            if (existing is not null && existing.MapId != saved.MapId)
                return new(0, $"{fileName} holds map {existing.MapId}'s routes, not map {saved.MapId}'s.");

            var file = new PatrolRouteFile(saved.MapId, Merged(existing?.Entries ?? [], saved.Entries));
            var files = new Dictionary<string, PatrolRouteFile>(_byFile, StringComparer.Ordinal) { [fileName] = file };
            if (Problems(files).FirstOrDefault() is { } problem) return new(0, problem);

            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, fileName);
            var staging = path + ".saving";
            File.WriteAllText(staging, PatrolRouteFiles.Format(file));
            File.Move(staging, path, overwrite: true);

            _byFile[fileName] = file;
            Resolve();
            return new(saved.Entries.Count);
        }
    }

    // On 1.1.4 the saved routes are the base. Elsewhere they are this version's own, named exactly: a
    // route the same as the one it would walk anyway (the base, or a range's) needs no entry, and one
    // it would walk but was left out is marked absent. A range is never split; the exact entry wins.
    private IReadOnlyList<PatrolRouteEntry> Merged(IReadOnlyList<PatrolRouteEntry> existing, IReadOnlyList<PatrolRouteEntry> saved)
    {
        if (_gameVersion == DataManifest.TargetGameVersion)
            return [.. existing.Where(entry => entry.GameVersions is not null), .. saved];

        var kept = new List<PatrolRouteEntry>();
        foreach (var entry in existing)
        {
            if (!VersionedContent.NamesExactly(entry, _gameVersion))
            {
                kept.Add(entry);
                continue;
            }

            var others = entry.GameVersions!
                .Where(text => VersionTag.Parse(text) is not { AndLater: false } tag || !tag.Covers(_gameVersion)).ToList();
            if (others.Count > 0) kept.Add(entry with { GameVersions = others });
        }

        // What this version walks without entries of its own: the base, or a range covering it.
        var inherited = Effective(kept);
        foreach (var route in saved.Select(entry => entry.Route))
        {
            if (inherited.TryGetValue(route.Id, out var walked) && walked.Stops.SequenceEqual(route.Stops)) continue;
            kept.Add(new PatrolRouteEntry(route, [_gameVersion]));
        }

        var savedIds = saved.Select(entry => entry.Id).ToHashSet();
        foreach (var (id, walked) in inherited)
        {
            if (!savedIds.Contains(id))
                kept.Add(new PatrolRouteEntry(walked with { Stops = [] }, [_gameVersion], Absent: true));
        }

        return kept;
    }

    private Dictionary<uint, WaypointRouteDefinition> Effective(IEnumerable<PatrolRouteEntry> entries) =>
        VersionedContent.For(entries, _gameVersion, entry => entry.Id, Fits)
            .ToDictionary(entry => entry.Id, entry => entry.Route);

    private bool Fits(PatrolRouteEntry entry) =>
        PatrolRouteFiles.Fits(entry.Route, _patrols[(entry.Route.MapId, entry.Route.Id)]);

    private sealed record Placed(string File, PatrolRouteEntry Entry) : IVersioned
    {
        public IReadOnlyList<string>? GameVersions => Entry.GameVersions;

        public bool Absent => Entry.Absent;
    }

    private static IReadOnlyList<string> Problems(IReadOnlyDictionary<string, PatrolRouteFile> files) =>
        VersionedContent.Problems(
            files.SelectMany(pair => pair.Value.Entries.Select(entry => new Placed(pair.Key, entry))),
            placed => placed.Entry.Id,
            placed => $"Route {placed.Entry.Id} in {placed.File}");
}
