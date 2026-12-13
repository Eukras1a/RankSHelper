using System.Numerics;
using Dalamud.Bindings.ImGui;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class CounterWidgets(CounterSync sync, HuntCatalog catalog)
{
    private readonly Dictionary<Zone, string> locations = [];

    internal void DrawTargetProgressList(Zone zone, Dictionary<uint, long> counts, CounterRound? shared = null, bool showBars = true)
    {
        var targets = HuntRules.Targets(zone.Territory);
        var killsReq = HuntRules.KillsPerTarget(zone.Territory);
        var required = killsReq > 0 ? killsReq : HuntRules.GathersRequired(zone.Territory);
        var draw = ImGui.GetWindowDrawList();
        var availWidth = showBars ? UiWidgets.AvailWidth : 0f;
        var hudMonster = !showBars && HuntRules.IsKillTerritory(zone.Territory);
        var nameColor = UiTheme.U32(hudMonster ? UiTheme.TextWhite : UiTheme.TextSecondary);
        foreach (var target in targets)
        {
            var name = TargetName(zone, target);
            var count = counts.GetValueOrDefault(target);
            var ownCount = shared?.PersonalCount(sync.ConnectedCharacter, target);
            var countText = required > 0 ? $"{count} / {required}" : $"{count}";
            var personal = ownCount?.ToString() ?? "—";
            var ownText = shared == null ? "" : showBars ? $"  (本人 {personal})" : $"  ({personal})";
            var nameSize = ImGui.CalcTextSize(name);
            var countSize = ImGui.CalcTextSize(countText);
            var numbersWidth = countSize.X + ImGui.CalcTextSize(ownText).X;
            var rowWidth = Math.Max(availWidth, nameSize.X + UiTheme.Px(12f) + numbersWidth);
            var pos = ImGui.GetCursorScreenPos();
            var numbersPos = new Vector2(pos.X + rowWidth - numbersWidth, pos.Y);
            var met = required > 0 && count >= required;

            if (hudMonster)
                draw.AddText(pos + new Vector2(UiTheme.Px(1f)), UiTheme.U32(UiTheme.BgWindow), name);
            draw.AddText(pos, nameColor, name);
            draw.AddText(numbersPos, UiTheme.U32(met ? UiTheme.Success : UiTheme.TextPrimary), countText);
            if (shared != null)
                draw.AddText(numbersPos + new Vector2(countSize.X, 0f), UiTheme.U32(UiTheme.Aether), ownText);
            ImGui.Dummy(new Vector2(rowWidth, Math.Max(nameSize.Y, countSize.Y)));
            if (shared != null && ImGui.IsItemHovered())
                ImGui.SetTooltip(ownCount.HasValue ? "括号内为本轮当前角色对该目标的贡献" : "当前计数服务尚未提供该目标的个人明细");

            if (showBars && required > 0)
                UiWidgets.ProgressBar(Math.Clamp((float)count / required, 0f, 1f), availWidth, UiTheme.Px(5f),
                    met ? UiTheme.Success : UiTheme.Aether, met ? UiTheme.AetherBright : UiTheme.GoldBright);
        }
    }

    internal string Location(Zone zone) =>
        locations.TryGetValue(zone, out var label) ? label :
            locations[zone] = Zone.WithInstance($"{catalog.WorldName(zone.World)} · {catalog.ZoneName(zone.Territory)}", zone.Instance);

    private string TargetName(Zone zone, uint id) => HuntRules.IsKillTerritory(zone.Territory)
        ? catalog.NpcName(id) : id == 0 ? "舍弃次数" : catalog.ItemName(id);
}
