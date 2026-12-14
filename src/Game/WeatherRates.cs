using Lumina.Excel.Sheets;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace RankSHelper;

internal static class WeatherRates
{
    // Called only on the framework thread. Do not compare the previous map while zoning.
    internal static unsafe uint? Current(uint territory)
    {
        if (!Services.Client.IsLoggedIn || Services.Client.TerritoryType != territory ||
            Services.Condition[ConditionFlag.BetweenAreas] || Services.Condition[ConditionFlag.BetweenAreas51])
            return null;
        var manager = WeatherManager.Instance();
        return manager == null || manager->WeatherId == 0 ? null : manager->WeatherId;
    }

    internal static uint[]? Read(uint territory)
    {
        if (Services.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territory)?.WeatherRate.ValueNullable is not { } sheet)
            return null;
        var rolls = new uint[100];
        var offset = 0;
        for (var index = 0; index < sheet.Rate.Count; index++)
        {
            var weight = sheet.Rate[index];
            if (weight == 0) continue;
            if (offset + weight > rolls.Length || sheet.Weather[index].RowId == 0) return null;
            Array.Fill(rolls, sheet.Weather[index].RowId, offset, weight);
            offset += weight;
        }
        return offset == rolls.Length ? rolls : null;
    }
}
