using Ubiquitous.Data;

namespace Ubiquitous.Server;

public sealed record PatrolRouteSave(int RouteCount, string? Refusal = null);

// The placed patrol routes of this server's game version. Files recorded for other versions stay
// on disk, unread, since their route ids name other builds' creatures.
public sealed class PatrolRouteLibrary
{
    private readonly string? _directory;
    private readonly string _gameVersion;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, PatrolRouteFile> _byFile = new(StringComparer.Ordinal);
    private Dictionary<uint, WaypointRouteDefinition> _byId = [];

    private PatrolRouteLibrary(string? directory, string? gameVersion, IReadOnlyDictionary<string, PatrolRouteFile> byFile)
    {
        _directory = directory;
        _gameVersion = GameVersions.PlaysAs(gameVersion);
        foreach (var (file, routes) in byFile) _byFile[file] = routes;
        _byId = Merged() is { } merged ? merged : throw new InvalidDataException(Duplicate()!);
    }

    public static PatrolRouteLibrary Load(string directory, string? gameVersion = null) =>
        new(directory, gameVersion, PatrolRouteFiles.LoadDirectoryByFile(directory));

    public static PatrolRouteLibrary Fixed(IReadOnlyDictionary<uint, WaypointRouteDefinition> routes) =>
        new(null, null, new Dictionary<string, PatrolRouteFile>
        {
            [string.Empty] = new([DataManifest.TargetGameVersion], [.. routes.Values]),
        });

    public IReadOnlyDictionary<uint, WaypointRouteDefinition> All
    {
        get { lock (_gate) return _byId; }
    }

    public bool TryGet(uint routeId, out WaypointRouteDefinition route)
    {
        lock (_gate) return _byId.TryGetValue(routeId, out route!);
    }

    public (string FileName, string Text)? FileFor(ushort mapId)
    {
        lock (_gate)
        {
            foreach (var (name, file) in Applying())
            {
                if (name.Length > 0 && file.Routes.Count > 0 && file.Routes[0].MapId == mapId)
                    return (name, PatrolRouteFiles.Format(mapId, file));
            }

            return null;
        }
    }

    public PatrolRouteSave Save(string fileName, string json)
    {
        if (_directory is null) return new(0, "This server has no content directory to save patrol routes in.");
        if (!PatrolRouteFiles.IsSafeFileName(fileName))
            return new(0, "A route file is named in lower case, like map-13.json.");

        IReadOnlyList<WaypointRouteDefinition> routes;
        try
        {
            routes = PatrolRouteFiles.Parse(json, fileName).Routes;
        }
        catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
        {
            return new(0, ex.Message);
        }

        if (routes.Count == 0) return new(0, "The file has no routes to save.");

        lock (_gate)
        {
            // The versions a file names are kept; a new file is this server's version's alone.
            _byFile.TryGetValue(fileName, out var existing);
            if (existing is not null && !existing.AppliesTo(_gameVersion))
                return new(0, $"{fileName} holds routes for game version {string.Join(", ", existing.GameVersions)}; " +
                    $"save this server's {_gameVersion} routes under another name.");

            foreach (var (name, others) in Applying())
            {
                if (string.Equals(name, fileName, StringComparison.Ordinal)) continue;
                var taken = others.Routes.FirstOrDefault(other => routes.Any(route => route.Id == other.Id));
                if (taken is not null) return new(0, $"Route {taken.Id} is already placed in {name}.");
            }

            var saved = new PatrolRouteFile(existing?.GameVersions ?? [_gameVersion], routes);
            var mapId = routes[0].MapId;
            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, fileName);
            var staging = path + ".saving";
            File.WriteAllText(staging, PatrolRouteFiles.Format(mapId, saved));
            File.Move(staging, path, overwrite: true);

            _byFile[fileName] = saved;
            _byId = Merged()!;
            return new(routes.Count);
        }
    }

    private IEnumerable<KeyValuePair<string, PatrolRouteFile>> Applying() =>
        _byFile.Where(pair => pair.Value.AppliesTo(_gameVersion));

    private Dictionary<uint, WaypointRouteDefinition>? Merged()
    {
        var merged = new Dictionary<uint, WaypointRouteDefinition>();
        foreach (var (_, file) in Applying())
        {
            foreach (var route in file.Routes)
            {
                if (!merged.TryAdd(route.Id, route)) return null;
            }
        }

        return merged;
    }

    private string? Duplicate()
    {
        var seen = new Dictionary<uint, string>();
        foreach (var (name, file) in Applying())
        {
            foreach (var route in file.Routes)
            {
                if (!seen.TryAdd(route.Id, name))
                    return $"Patrol route {route.Id} is placed in both {seen[route.Id]} and {name} for game version {_gameVersion}.";
            }
        }

        return null;
    }
}
