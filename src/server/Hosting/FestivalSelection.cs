namespace Ubiquitous.Server;

// Which seasonal festivals a host shows: none, every one, or the ones named by id.
public sealed record FestivalSelection(bool Every, IReadOnlySet<uint> Ids)
{
    public static readonly FestivalSelection Nothing = new(false, new HashSet<uint>());

    public static readonly FestivalSelection All = new(true, new HashSet<uint>());

    public bool Shows(uint festival) => Every || Ids.Contains(festival);

    // "none", "all", or festival ids separated by commas.
    public static FestivalSelection Parse(string value, string name)
    {
        var text = value.Trim();
        if (text.Length == 0 || text.Equals("none", StringComparison.OrdinalIgnoreCase)) return Nothing;
        if (text.Equals("all", StringComparison.OrdinalIgnoreCase)) return All;
        var ids = new HashSet<uint>();
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!uint.TryParse(part, out var id) || id == 0)
                throw new InvalidDataException($"{name} must be none, all, or festival ids separated by commas.");
            ids.Add(id);
        }

        return new FestivalSelection(false, ids);
    }

    public override string ToString() => Every ? "all" : Ids.Count == 0 ? "none" : string.Join(",", Ids.Order());
}
