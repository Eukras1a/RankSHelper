using Dalamud.Game.Gui.Dtr;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace RankSHelper;

internal sealed unsafe partial class MapPopulation : IDisposable
{
    private sealed record InstanceSample(DateTime CapturedAt, uint[] Counts, string TooltipText);
    private readonly HuntCatalog catalog;
    private readonly IDtrBarEntry lineEntry;
    private readonly Hook<PublicInstance.Delegates.ShowInstanceSelection>? instances;
    private readonly Dictionary<(uint World, uint Map), InstanceSample> samples = [];
    private Zone here;

    internal bool IsOpen { get; set; }
    internal event System.Action? OpenRequested;

    internal MapPopulation(HuntCatalog catalog)
    {
        this.catalog = catalog;
        lineEntry = Services.DtrBar.Get("S怪小助手 · 当前分线");
        lineEntry.Shown = false;
        lineEntry.OnClick = click => { if (click.ClickType == MouseClickType.Left) OpenRequested?.Invoke(); };
        // Playable levels form a contiguous range with HP scaling, including the cap.
        // ParamGrow also contains non-player rows after the unused levels.
        var growth = Services.Data.GetExcelSheet<ParamGrow>();
        levelCap = 1;
        while (growth.GetRowOrDefault((uint)levelCap + 1) is { HpModifier: > 0 }) levelCap++;
        // Native Player Search uses bit 0 for Gladiator (ClassJob 1) and bit 1 for Pugilist (ClassJob 2).
        foreach (var job in Services.Data.GetExcelSheet<ClassJob>())
            if (job.RowId is >= 1 and <= 64 && !job.Abbreviation.IsEmpty)
                jobs |= 1UL << ((int)job.RowId - 1);
        if (PublicInstance.Addresses.ShowInstanceSelection.Value != 0)
        {
            try
            {
                instances = Services.Interop.HookFromAddress<PublicInstance.Delegates.ShowInstanceSelection>(
                    PublicInstance.Addresses.ShowInstanceSelection.Value, OnInstances);
                instances.Enable();
            }
            catch (Exception ex) { instances?.Dispose(); instances = null; Services.Log.Warning(ex, "Instance population is unavailable"); }
        }
    }

    private void OnInstances(PublicInstance* self, uint territory, uint count, uint* counts, uint length)
    {
        if (counts != null && count is > 0 and <= 9 && length >= count)
        {
            var world = Services.CurrentZone.World;
            if (world != 0)
            {
                var capturedAt = DateTime.Now;
                var values = new uint[count];
                var lines = new string[count + 1];
                lines[0] = $"分线选择菜单人数 · {capturedAt:HH:mm:ss}";
                for (var i = 0; i < count; i++)
                {
                    values[i] = counts[i];
                    lines[i + 1] = $"{i + 1} 线  {(counts[i] <= 10000 ? $"{counts[i]} 人" : "未知")}";
                }
                samples[(world, territory)] = new(capturedAt, values, string.Join("\n", lines));
                if (here.World == world && here.Territory == territory) UpdateTooltip();
            }
        }
        instances!.Original(self, territory, count, counts, length);
    }

    internal void Update(Zone zone)
    {
        if (here != zone)
        {
            var login = here.World == 0 && zone.World != 0;
            here = zone;
            if (zone.Instance != 0) lineEntry.Text = $"{zone.Instance} 线";
            lineEntry.Shown = zone.Instance != 0;
            UpdateTooltip();
            OnSearchZoneChanged(zone, login);
        }
        UpdateSearch();
    }

    private void UpdateTooltip()
    {
        var sample = samples.GetValueOrDefault((here.World, here.Territory))?.TooltipText ?? "在大水晶打开分线选择可读取各线人数。";
        lineEntry.Tooltip = $"{sample}\n点击打开地图人数。";
    }

    public void Dispose()
    {
        state = SearchState.Idle;
        waiting = false;
        searchRequest?.Dispose();
        searchEnd?.Dispose();
        instances?.Dispose();
        lineEntry.Remove();
    }
}
