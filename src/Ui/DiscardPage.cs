using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class DiscardPage(Configuration config, HuntCatalog catalog, DiscardMenu menu)
{
    private string search = "";
    private KeyValuePair<uint, string>[]? items;

    internal void Draw()
    {
        UiWidgets.SectionHeader("物品舍弃", "可触发时，右键普通背包中的物品，每次舍弃一组。", FontAwesomeIcon.TrashAlt);

        UiWidgets.BeginCard("discard_settings", accentLeft: UiTheme.Gold);
        var enabled = config.EnableDiscard;
        if (UiWidgets.ToggleSwitch("##enable_discard", "启用右键「拆分并舍弃」", ref enabled,
                "关闭后隐藏本体的右键菜单，计数设置不变。"))
            menu.SetEnabled(enabled);

        ImGui.Spacing();
        var itemColumn = ImGui.GetCursorPosX() + UiTheme.Px(132f);
        foreach (var hunt in catalog.Hunts)
        {
            if (HuntRules.DiscardFor(hunt.Territory) is not { Item: > 0 } rule) continue;
            ImGui.TextColored(UiTheme.TextSecondary, catalog.ZoneName(hunt.Territory));
            ImGui.SameLine(itemColumn);
            ImGui.TextColored(UiTheme.TextPrimary, $"{catalog.ItemName(rule.Item)} ×{rule.StackSize}");
        }
        UiWidgets.EndCard();
        ImGui.Spacing();

        UiWidgets.BeginCard("discard_lochs", accentLeft: UiTheme.Aether);
        ImGui.TextColored(UiTheme.TextPrimary, "基拉巴尼亚湖区");
        ImGui.SameLine();
        UiWidgets.Badge($"已选 {config.DiscardItems.Count} 种", UiTheme.Aether, UiTheme.AetherSoft);
        ImGui.TextColored(UiTheme.TextSecondary, $"仅对已选物品显示菜单，每次舍弃 1 件。计数服务确认本线本轮累计 {HuntRules.DiscardsRequired(621)} 次后可报「寄了」。");
        DrawItems();
        UiWidgets.EndCard();
    }

    private void DrawItems()
    {
        var clearSize = ImGui.GetFrameHeight();
        var canClear = search.Length > 0;
        ImGui.SetNextItemWidth(UiWidgets.AvailWidth - (canClear ? clearSize + ImGui.GetStyle().ItemSpacing.X : 0f));
        var changed = ImGui.InputTextWithHint("##discard_search", "搜索物品名称，留空查看已选物品", ref search, 100);
        if (canClear)
        {
            ImGui.SameLine();
            if (UiWidgets.IconButton("##clear_discard_search", FontAwesomeIcon.Times, "清空搜索，查看已选物品", size: clearSize))
            {
                search = "";
                changed = true;
            }
        }
        if (changed) items = null;
        var list = items ??= FilterItems();
        if (list.Length == 0)
        {
            ImGui.TextColored(UiTheme.TextMuted, string.IsNullOrWhiteSpace(search)
                ? "尚未选择物品，请搜索后勾选。" : "没有匹配的可舍弃物品。");
            return;
        }

        var height = Math.Max(UiTheme.Px(84f), ImGui.GetContentRegionAvail().Y - UiTheme.Px(24f));
        if (ImGui.BeginChild("##discard_list", new Vector2(UiWidgets.AvailWidth, height)))
        {
            if (changed) ImGui.SetScrollY(0f);
            var rowHeight = Math.Max(UiTheme.Px(20f), ImGui.GetTextLineHeight()) + ImGui.GetStyle().ItemSpacing.Y;
            ImGuiClip.ClippedDraw(list, DrawItem, rowHeight);
        }
        ImGui.EndChild();
    }

    private KeyValuePair<uint, string>[] FilterItems()
    {
        var term = search.Trim();
        return term.Length == 0
            ? config.DiscardItems.Select(id => KeyValuePair.Create(id, catalog.ItemName(id))).ToArray()
            : menu.EligibleItems.Where(item => item.Value.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private void DrawItem(KeyValuePair<uint, string> item)
    {
        var selected = config.DiscardItems.Contains(item.Key);
        if (!UiWidgets.ToggleSwitch($"##lochs_item_{item.Key}", item.Value, ref selected)) return;
        menu.SelectItem(item.Key, selected);
        if (string.IsNullOrWhiteSpace(search)) items = null;
    }
}
