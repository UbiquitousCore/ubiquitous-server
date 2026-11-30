using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ubiquitous.Data;

// One placed route as a file holds it. A route naming no game versions is 1.1.4's and the base for
// every version; one naming versions replaces it there, or, absent, says no route is placed there.
public sealed record PatrolRouteEntry(
    WaypointRouteDefinition Route,
    IReadOnlyList<string>? GameVersions = null,
    bool Absent = false) : IVersioned
{
    public uint Id => Route.Id;
}

// One map's route file.
public sealed record PatrolRouteFile(ushort MapId, IReadOnlyList<PatrolRouteEntry> Entries);

public static class PatrolRouteFiles
{
    public const string DirectoryName = "patrol-routes";

    private const int MinimumStops = 2;
    private const int MillisecondsPerSecond = 1000;

    // Own choice: a base route still fits a version when a spawn there naming its route id stands
    // this close to one of its stops, as a patrol starts its walk near where it stands.
    public const float FitDistance = 20f;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly Regex SafeFileName = new("^[a-z0-9][a-z0-9_-]{0,63}\\.json$", RegexOptions.CultureInvariant);

    public static bool IsSafeFileName(string? name) => name is not null && SafeFileName.IsMatch(name);

    public static IReadOnlyDictionary<string, PatrolRouteFile> LoadDirectoryByFile(string directory)
    {
        var byFile = new SortedDictionary<string, PatrolRouteFile>(StringComparer.Ordinal);
        if (!Directory.Exists(directory)) return byFile;

        foreach (var path in Directory.EnumerateFiles(directory, "*.json"))
        {
            var name = Path.GetFileName(path);
            byFile[name] = Parse(File.ReadAllText(path), name);
        }

        return byFile;
    }

    // Whether a base route still names, in another version's spawn table, a patrol standing where it walks.
    public static bool Fits(WaypointRouteDefinition route, IEnumerable<CreatureSpawnDefinition> spawns) =>
        spawns.Any(spawn => spawn.MapId == route.MapId && spawn.PatrolRouteId == route.Id
            && route.Stops.Any(stop => Distance(stop, spawn) <= FitDistance));

    private static float Distance(WaypointRouteStop stop, CreatureSpawnDefinition spawn)
    {
        float dx = stop.X - spawn.X, dy = stop.Y - spawn.Y, dz = stop.Z - spawn.Z;
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    public static string Format(PatrolRouteFile file)
    {
        static string Number(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        var text = new StringBuilder();
        text.Append("{\n  \"mapId\": ").Append(file.MapId).Append(",\n  \"routes\": [\n");
        for (var r = 0; r < file.Entries.Count; r++)
        {
            var entry = file.Entries[r];
            text.Append("    {\n      \"id\": ").Append(entry.Id).Append(",\n");
            if (entry.GameVersions is { } versions)
                text.Append("      \"gameVersions\": [").Append(string.Join(", ", versions.Select(version => $"\"{version}\""))).Append("],\n");
            if (entry.Absent)
            {
                text.Append("      \"absent\": true\n");
            }
            else
            {
                text.Append("      \"stops\": [\n");
                var stops = entry.Route.Stops;
                for (var s = 0; s < stops.Count; s++)
                {
                    var stop = stops[s];
                    text.Append("        {\"x\": ").Append(Number(stop.X))
                        .Append(", \"y\": ").Append(Number(stop.Y))
                        .Append(", \"z\": ").Append(Number(stop.Z))
                        .Append(", \"pauseSeconds\": ").Append((stop.PauseMilliseconds / (double)MillisecondsPerSecond).ToString("0.###", CultureInfo.InvariantCulture))
                        .Append(s + 1 < stops.Count ? "},\n" : "}\n");
                }

                text.Append("      ]\n");
            }

            text.Append("    }").Append(r + 1 < file.Entries.Count ? ",\n" : "\n");
        }

        return text.Append("  ]\n}\n").ToString();
    }

    public static PatrolRouteFile Parse(string json, string source)
    {
        var file = JsonSerializer.Deserialize<RouteFile>(json, JsonOptions)
            ?? throw new InvalidDataException($"{source}: empty patrol route file.");
        if (file.Routes is null) throw new InvalidDataException($"{source}: missing \"routes\".");

        return new PatrolRouteFile(file.MapId, [.. file.Routes.Select(route => ToEntry(route, file.MapId, source))]);
    }

    private static PatrolRouteEntry ToEntry(RouteEntry route, ushort mapId, string source)
    {
        var stops = route.Stops ?? [];
        if (route.Absent)
        {
            if (route.GameVersions is not { Count: > 0 })
                throw new InvalidDataException($"{source}: patrol route {route.Id} is absent without naming the game versions it is absent from.");
            if (stops.Count > 0)
                throw new InvalidDataException($"{source}: patrol route {route.Id} is absent and has stops.");
            return new PatrolRouteEntry(new WaypointRouteDefinition(route.Id, mapId, [], LoopToStopIndex: 0), route.GameVersions, Absent: true);
        }

        if (route.GameVersions is { Count: 0 })
            throw new InvalidDataException($"{source}: patrol route {route.Id} names an empty game version list.");
        if (stops.Count < MinimumStops)
            throw new InvalidDataException($"{source}: patrol route {route.Id} needs at least {MinimumStops} stops.");

        foreach (var stop in stops)
        {
            if (!float.IsFinite(stop.X) || !float.IsFinite(stop.Y) || !float.IsFinite(stop.Z))
                throw new InvalidDataException($"{source}: patrol route {route.Id} has a non-finite stop.");
            if (!double.IsFinite(stop.PauseSeconds) || stop.PauseSeconds < 0)
                throw new InvalidDataException($"{source}: patrol route {route.Id} has a negative pause.");
        }

        return new PatrolRouteEntry(
            new WaypointRouteDefinition(
                route.Id,
                mapId,
                [.. stops.Select(stop => new WaypointRouteStop(stop.X, stop.Y, stop.Z, (int)Math.Round(stop.PauseSeconds * MillisecondsPerSecond)))],
                LoopToStopIndex: 0),
            route.GameVersions);
    }

    private sealed record RouteFile(ushort MapId, IReadOnlyList<RouteEntry>? Routes);

    private sealed record RouteEntry(uint Id, IReadOnlyList<string>? GameVersions, bool Absent, IReadOnlyList<StopEntry>? Stops);

    private sealed record StopEntry(float X, float Y, float Z, double PauseSeconds);
}
