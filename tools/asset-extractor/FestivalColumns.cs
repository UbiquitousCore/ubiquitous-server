using Ubiquitous.Data;

namespace Ubiquitous.AssetExtractor;

public sealed record FestivalTableColumns(int Id, int Name);

// `festival`: each festival's id and its name, written inline.
public static class FestivalColumns
{
    public static readonly ColumnLayout Layout = new(
        "tables/festival.tbl",
        "us",
        [
            LayoutColumn.Must(nameof(FestivalTableColumns.Id), 0, "uk"),
            LayoutColumn.Must(nameof(FestivalTableColumns.Name), 1, "s"),
        ]);

    public static IReadOnlyList<FestivalDefinition> MapFestivals(FTableDocument document, FestivalTableColumns columns) =>
    [
        .. document.Rows
            .Select(row => (Id: row[columns.Id] is uint id ? id : Convert.ToUInt32(row[columns.Id]), Name: (row[columns.Name] as string ?? string.Empty).Trim()))
            .Where(festival => festival.Id != FestivalIds.None && festival.Name.Length > 0)
            .Select(festival => new FestivalDefinition(festival.Id, festival.Name)),
    ];
}
