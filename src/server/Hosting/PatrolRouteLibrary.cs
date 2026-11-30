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
    private readonly IReadOnlyList<CreatureSpawnDefinition> _spawns;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, PatrolRouteFile> _byFile = new(StringComparer.Ordinal);
    private Dictionary<uint, WaypointRouteDefinition> _byId = [];

    private PatrolRouteLibrary(
        string? directory, string? gameVersion, IReadOnlyList<CreatureSpawnDefinition>? spawns,
        IReadOnlyDictionary<string, PatrolRouteFile> byFile)
    {
        _directory = directory;
        _gameVersion = GameVersions.PlaysAs(gameVersion);
        _spawns = spawns ?? [];
        foreach (var (file, routes) in byFile) _byFile[file] = routes;
        if (Problems(_byFile).FirstOrDefault() is { } problem) throw new InvalidDataException(problem);
        _byId = Effective(_byFile.Values.SelectMany(file => file.Entries));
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

    public IReadOnlyDictionary<uint, WaypointRouteDefinition> All
    {
        get { lock (_gate) return _byId; }
    }

    public bool TryGet(uint routeId, out WaypointRouteDefinition route)
    {
        lock (_gate) return _byId.TryGetValue(routeId, out route!);
    }

    // This version's routes on a map, as the editor shows them: plain, without version tags.
    public (string FileName, string Text)? FileFor(ushort mapId)
    {
        lock (_gate)
        {
            foreach (var (name, file) in _byFile)
            {
                if (name.Length == 0 || file.MapId != mapId) continue;
                var walked = Effective(file.Entries).Values.OrderBy(route => route.Id)
                    .Select(route => new PatrolRouteEntry(route)).ToList();
                return (name, PatrolRouteFiles.Format(new PatrolRouteFile(mapId, walked)));
            }

            return null;
        }
    }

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
            _byId = Effective(_byFile.Values.SelectMany(each => each.Entries));
            return new(saved.Entries.Count);
        }
    }

    // On 1.1.4 the saved routes are the base. Elsewhere they are this version's own: a route the
    // same as the base it would walk anyway needs no entry, and a base route left out is marked absent.
    private IReadOnlyList<PatrolRouteEntry> Merged(IReadOnlyList<PatrolRouteEntry> existing, IReadOnlyList<PatrolRouteEntry> saved)
    {
        if (_gameVersion == DataManifest.TargetGameVersion)
            return [.. existing.Where(entry => entry.GameVersions is not null), .. saved];

        var kept = new List<PatrolRouteEntry>();
        foreach (var entry in existing)
        {
            if (entry.GameVersions is not { } versions || !versions.Contains(_gameVersion))
            {
                kept.Add(entry);
                continue;
            }

            var others = versions.Where(version => version != _gameVersion).ToList();
            if (others.Count > 0) kept.Add(entry with { GameVersions = others });
        }

        var bases = kept.Where(entry => entry.GameVersions is null && Fits(entry))
            .ToDictionary(entry => entry.Id, entry => entry.Route);
        foreach (var route in saved.Select(entry => entry.Route))
        {
            if (bases.TryGetValue(route.Id, out var shared) && shared.Stops.SequenceEqual(route.Stops)) continue;
            kept.Add(new PatrolRouteEntry(route, [_gameVersion]));
        }

        var savedIds = saved.Select(entry => entry.Id).ToHashSet();
        foreach (var (id, shared) in bases)
        {
            if (!savedIds.Contains(id))
                kept.Add(new PatrolRouteEntry(shared with { Stops = [] }, [_gameVersion], Absent: true));
        }

        return kept;
    }

    private Dictionary<uint, WaypointRouteDefinition> Effective(IEnumerable<PatrolRouteEntry> entries) =>
        VersionedContent.For(entries, _gameVersion, entry => entry.Id, Fits)
            .ToDictionary(entry => entry.Id, entry => entry.Route);

    private bool Fits(PatrolRouteEntry entry) => PatrolRouteFiles.Fits(entry.Route, _spawns);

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
