using System.Text.RegularExpressions;

namespace Ubiquitous.Data;

// Hand-written content keyed by a game id (a patrol route, a creature's script, a dungeon's rules,
// a door, summon or gate). An entry naming no versions is written against 1.1.4 and is the base for
// every version. An entry naming versions replaces the base entry of the same key there, or, marked
// absent, leaves it out there. A version is named exactly ("4.2.21") or with everything after it
// ("2.2.0+").
public interface IVersioned
{
    IReadOnlyList<string>? GameVersions { get; }

    bool Absent { get; }
}

// One `gameVersions` item: a version, and whether every later version is meant too.
public readonly record struct VersionTag(string Version, bool AndLater)
{
    private static readonly Regex Shape = new(@"^\d+(\.\d+)*\+?$", RegexOptions.CultureInvariant);

    public static VersionTag? Parse(string text) =>
        Shape.IsMatch(text) ? new VersionTag(text.TrimEnd('+'), text.EndsWith('+')) : null;

    public bool Covers(string version) =>
        AndLater ? GameVersions.Compare(version, Version) >= 0 : GameVersions.Compare(version, Version) == 0;

    public override string ToString() => AndLater ? Version + "+" : Version;
}

public static class VersionedContent
{
    // What applies in one game version. For each key the most particular entry wins: one naming the
    // version exactly, then the range starting latest at or below it, then the base. A base entry needs
    // no check in 1.1.4, where it was written; elsewhere it applies only where `fits` says the ids it
    // names still mean what they meant there. Run once when content loads; nothing asks per tick.
    public static IReadOnlyList<T> For<T, TKey>(
        IEnumerable<T> entries, string? gameVersion, Func<T, TKey> keyOf, Func<T, bool> fits)
        where T : IVersioned
        where TKey : notnull
    {
        var version = GameVersions.PlaysAs(gameVersion);
        var chosen = new List<T>();
        foreach (var group in entries.GroupBy(keyOf))
        {
            var own = MostParticular(group, version);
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

    // Whether an entry names this version exactly, as against through a range or as the base.
    public static bool NamesExactly(IVersioned entry, string version) =>
        Tags(entry).Any(tag => !tag.AndLater && tag.Covers(version));

    private static T? MostParticular<T>(IEnumerable<T> group, string version) where T : IVersioned
    {
        T? best = default;
        (bool Exact, string From)? bestRank = null;
        foreach (var entry in group)
        {
            foreach (var tag in Tags(entry).Where(tag => tag.Covers(version)))
            {
                var rank = (Exact: !tag.AndLater, From: tag.Version);
                if (bestRank is not { } held
                    || (rank.Exact && !held.Exact)
                    || (rank.Exact == held.Exact && GameVersions.Compare(rank.From, held.From) > 0))
                {
                    best = entry;
                    bestRank = rank;
                }
            }
        }

        return best;
    }

    private static IEnumerable<VersionTag> Tags(IVersioned entry) =>
        (entry.GameVersions ?? []).Select(VersionTag.Parse).OfType<VersionTag>();

    // Everything that would leave a version with two answers for one key, or an entry that says
    // nothing. Two entries may name one key for overlapping versions only when one is more particular:
    // an exact version over a range, or a later-starting range over an earlier one.
    public static IReadOnlyList<string> Problems<T, TKey>(
        IEnumerable<T> entries, Func<T, TKey> keyOf, Func<T, string> describe)
        where T : IVersioned
        where TKey : notnull
    {
        var problems = new List<string>();
        var all = entries.ToList();
        foreach (var entry in all)
        {
            if (entry.GameVersions is { Count: 0 })
                problems.Add($"{describe(entry)} names an empty game version list.");
            else if (entry.Absent && entry.GameVersions is null)
                problems.Add($"{describe(entry)} is marked absent without naming the game versions it is absent from.");
            else if (entry.GameVersions?.FirstOrDefault(text => VersionTag.Parse(text) is null) is { } bad)
                problems.Add($"{describe(entry)} names \"{bad}\", which is neither a version like 2.2.0 nor one like 2.2.0+.");
        }

        foreach (var group in all.GroupBy(keyOf))
        {
            var shared = group.Where(entry => entry.GameVersions is null).ToList();
            if (shared.Count > 1)
                problems.Add($"{string.Join(" and ", shared.Select(describe))} are both the base entry for {group.Key}.");

            var named = group.SelectMany(entry => Tags(entry).Select(tag => (Tag: tag, Entry: entry)));
            foreach (var same in named.GroupBy(pair => (pair.Tag.AndLater, Canonical(pair.Tag.Version))).Where(same => same.Count() > 1))
                problems.Add($"{string.Join(" and ", same.Select(pair => describe(pair.Entry)))} both name {same.First().Tag} for {group.Key}.");
        }

        return problems;
    }

    private static string Canonical(string version) =>
        string.Join('.', version.Split('.').Select(int.Parse).Reverse().SkipWhile(part => part == 0).Reverse());
}
