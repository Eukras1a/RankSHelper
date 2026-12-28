using Lumina.Excel.Sheets;

namespace RankSHelper;

internal static class PetCatalog
{
    internal static bool IsUnlocked(uint id) => id != 0 && Services.Player.IsLoaded &&
        Services.Data.GetExcelSheet<Companion>().GetRowOrDefault(id) is { Icon: > 0 } row &&
        Services.Unlocks.IsCompanionUnlocked(row);
}
