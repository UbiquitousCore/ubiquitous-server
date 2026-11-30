using Ubiquitous.Data;

namespace Ubiquitous.Admin.Stores;

// The seasonal festivals in the imported data package, read once on first use. A package imported
// before festivals were kept names only 1.1.4's two.
public sealed class PackageFestivals(string dataDirectory) : IFestivalCatalog
{
    private static readonly IReadOnlyList<AdminFestival> Seen114 =
        [new(FestivalIds.WinterSolstice, "Winter Solstice"), new(FestivalIds.Anniversary, "Anniversary")];

    private readonly Lazy<IReadOnlyList<AdminFestival>> _seasonal = new(() => Load(dataDirectory));

    public IReadOnlyList<AdminFestival> Seasonal => _seasonal.Value;

    private static IReadOnlyList<AdminFestival> Load(string directory)
    {
        if (!File.Exists(Path.Combine(directory, DataManifest.FileName))) return Seen114;
        var catalog = DataCatalog.LoadFromDirectory(directory);
        if (!catalog.Manifest.Datasets.ContainsKey(FestivalDefinition.Dataset)) return Seen114;
        return [.. catalog.LoadFestivals()
            .Where(festival => FestivalIds.IsSeasonal(festival.Id))
            .OrderBy(festival => festival.Id)
            .Select(festival => new AdminFestival(festival.Id, festival.Name))];
    }
}
