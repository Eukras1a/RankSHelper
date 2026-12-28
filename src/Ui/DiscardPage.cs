using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using RankSHelper.Ui;
using DiscardStock = System.Collections.Generic.IReadOnlyDictionary<uint, (int Quantity, int Groups)>;

namespace RankSHelper;

internal sealed class DiscardPage(Configuration config, HuntCatalog catalog, DiscardMenu menu)
{
    private string search = "";
    private KeyValuePair<uint, string>[]? items;

    internal void Draw() => DrawPage(menu.PreviewStock());

    private void DrawPage(DiscardStock? stock)
    {
        UiWidgets.SectionHeader("物品舍弃", FontAwesomeIcon.TrashAlt);

        UiWidgets.BeginCard("discard_settings", accentLeft: UiTheme.Gold);
        var auto = config.AutoDiscard;
        if (UiWidgets.ToggleSwitch("##auto_discard", "自动舍弃", ref auto,
                auto ? "右击直接舍弃一组，不足时自动合并。" : "选择「拆分并舍弃」，不足时自动合并。"))
            menu.SetAutoDiscard(auto);

        ImGui.Spacing();
        var itemColumn = ImGui.GetCursorPosX() + UiTheme.Px(132f);
        var right = ImGui.GetCursorScreenPos().X + UiWidgets.AvailWidth;
        foreach (var hunt in catalog.Hunts)
        {
            if (HuntRules.DiscardFor(hunt.Territory) is not { Item: > 0 } rule) continue;
            ImGui.TextColored(UiTheme.TextSecondary, catalog.ZoneName(hunt.Territory));
            ImGui.SameLine(itemColumn);
            ImGui.TextColored(UiTheme.TextPrimary, $"{catalog.ItemName(rule.Item)} ×{rule.StackSize}");
            var held = stock?.GetValueOrDefault(rule.Item);
            DrawQuantity(right, StockLabel("持有", held?.Quantity, held?.Groups), stock != null);
        }
        UiWidgets.EndCard();
        ImGui.Spacing();

        UiWidgets.BeginCard("discard_lochs", accentLeft: UiTheme.Aether);
        right = ImGui.GetCursorScreenPos().X + UiWidgets.AvailWidth;
        ImGui.TextColored(UiTheme.TextPrimary, "基拉巴尼亚湖区");
        ImGui.SameLine();
        UiWidgets.Badge($"已选 {config.DiscardItems.Count} 种", UiTheme.Aether, UiTheme.AetherSoft);
        // 湖区每次只取 1，即使选中其他地图的固定物品，也按持有量计算。
        int? total = stock == null ? null : config.DiscardItems.Sum(id => stock.GetValueOrDefault(id).Quantity);
        DrawQuantity(right, StockLabel("合计", total, total), stock != null);
        ImGui.TextColored(UiTheme.TextSecondary, $"仅对已选物品生效，每次舍弃数量为 1。计数服务确认本线本轮累计 {HuntRules.DiscardsRequired(621)} 次后可报「寄了」。");
        DrawItems(stock);
        UiWidgets.EndCard();
    }

    private static string StockLabel(string title, int? quantity, int? groups) =>
        quantity == null ? $"{title} — · 可舍弃 — 次" : $"{title} {quantity} · 可舍弃 {groups} 次";

    private static void DrawQuantity(float right, string label, bool ready)
    {
        var x = right - ImGui.CalcTextSize(label).X;
        if (ImGui.GetItemRectMax().X + UiTheme.Px(8f) <= x) ImGui.SameLine();
        ImGui.SetCursorScreenPos(new Vector2(x, ImGui.GetCursorScreenPos().Y));
        ImGui.PushTextWrapPos(-1f);
        ImGui.TextColored(ready ? UiTheme.Aether : UiTheme.TextMuted, label);
        ImGui.PopTextWrapPos();
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(ready
            ? "持有量包含普通品质和 HQ，不含收藏品。\n同品质物品可跨格合并，普通品质和 HQ 分别计算次数。\n拆分时需要背包空位。"
            : "尚未读取到完整背包。");
    }

    private void DrawItems(DiscardStock? stock)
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
            ImGuiClip.ClippedDraw(list, item => DrawItem(item, stock), rowHeight);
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

    private void DrawItem(KeyValuePair<uint, string> item, DiscardStock? stock)
    {
        var selected = config.DiscardItems.Contains(item.Key);
        var quantity = stock?.GetValueOrDefault(item.Key).Quantity;
        if (!UiWidgets.ToggleSwitch($"##lochs_item_{item.Key}", item.Value, ref selected,
                trailingText: StockLabel("持有", quantity, quantity))) return;
        menu.SelectItem(item.Key, selected);
        if (string.IsNullOrWhiteSpace(search)) items = null;
    }
}
