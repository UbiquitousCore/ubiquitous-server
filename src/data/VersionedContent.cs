namespace Ubiquitous.Data;

// Hand-written content keyed by a game id (a patrol route, a creature's script, a dungeon's rules).
// An entry naming no versions is written against 1.1.4 and is the base for every version; an entry
// naming versions replaces the base entry of the same key in those versions, or, marked absent,
// leaves it out there.
public interface IVersioned
{
    IReadOnlyList<string>? GameVersions { get; }

    bool Absent { get; }
}

public static class VersionedContent
{
    // What applies in one game version. A base entry needs no check in 1.1.4, where it was written;
    // elsewhere it applies only where `fits` says the ids it names still mean what they meant there.
    public static IReadOnlyList<T> For<T, TKey>(
        IEnumerable<T> entries, string? gameVersion, Func<T, TKey> keyOf, Func<T, bool> fits)
        where T : IVersioned
        where TKey : notnull
    {
        var version = Data.GameVersions.PlaysAs(gameVersion);
        var chosen = new List<T>();
        foreach (var group in entries.GroupBy(keyOf))
        {
            var own = group.FirstOrDefault(entry => entry.GameVersions?.Contains(version) == true);
            if (own is not null)
            {
                if (!own.Absent) chosen.Add(own);
                continue;
            }

            var shared = group.FirstOrDefault(entry => entry.GameVersions is null);
            if (shared is not null && (version == DataManifest.TargetGameVersion || fits(shared))) chosen.Add(shared);
        }

        return chosen;
    }

    // Everything that would leave a version with two answers for one key, or an entry that says nothing.
    public static IReadOnlyList<string> Problems<T, TKey>(
        IEnumerable<T> entries, Func<T, TKey> keyOf, Func<T, string> describe)
        where T : IVersioned
        where TKey : notnull
    {
        var problems = new List<string>();
        var all = entries.ToList();
        foreach (var entry in all)
        {
            if (entry.GameVersions is { Count: 0 } || entry.GameVersions?.Any(string.IsNullOrWhiteSpace) == true)
                problems.Add($"{describe(entry)} names an empty game version list.");
            else if (entry.Absent && entry.GameVersions is null)
                problems.Add($"{describe(entry)} is marked absent without naming the game versions it is absent from.");
            else if (entry.GameVersions is { } versions && versions.Distinct().Count() != versions.Count)
                problems.Add($"{describe(entry)} names a game version twice.");
        }

        foreach (var group in all.GroupBy(keyOf))
        {
            var shared = group.Where(entry => entry.GameVersions is null).ToList();
            if (shared.Count > 1)
                problems.Add($"{string.Join(" and ", shared.Select(describe))} are both the base entry for {group.Key}.");

            foreach (var version in group.SelectMany(entry => entry.GameVersions ?? []).Distinct())
            {
                var own = group.Where(entry => entry.GameVersions?.Contains(version) == true).ToList();
                if (own.Count > 1)
                    problems.Add($"{string.Join(" and ", own.Select(describe))} both stand for {group.Key} in game version {version}.");
            }
        }

        return problems;
    }
}
