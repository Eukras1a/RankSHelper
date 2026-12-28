using System.Numerics;
using Dalamud.Bindings.ImGui;
using Lumina.Excel.Sheets;

namespace RankSHelper.Ui;

internal readonly struct ChatColorRow
{
    private static Dictionary<ushort, Vector4>? chatColors;
    private static KeyValuePair<ushort, Vector4>[]? palette;
    private readonly string title;
    private readonly float right;

    internal ChatColorRow(string title)
    {
        this.title = title;
        right = ImGui.GetCursorScreenPos().X + UiWidgets.AvailWidth;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.TextPrimary, title);
    }

    internal ushort Pick(string label, ushort current, ushort defaultColor, string? hint = null)
    {
        const ImGuiColorEditFlags flags = ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop;
        chatColors ??= Services.Data.GetExcelSheet<UIColor>()
            .Where(row => row.RowId is > 0 and <= ushort.MaxValue && (row.Dark & 0xff) != 0)
            .ToDictionary(row => (ushort)row.RowId, row => UiTheme.Hex(row.Dark >> 8));
        var preview = current == 0 ? UiTheme.TextWhite : chatColors.GetValueOrDefault(current, UiTheme.TextMuted);
        var popup = $"##palette_{title}_{label}";
        var gap = UiTheme.Px(12f);
        var width = ImGui.CalcTextSize(label).X + ImGui.GetStyle().ItemSpacing.X + ImGui.GetFrameHeight();
        if (ImGui.GetItemRectMax().X + gap + width <= right) ImGui.SameLine(0f, gap);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.TextSecondary, label);
        ImGui.SameLine();
        if (ImGui.ColorButton($"##color_{title}_{label}", preview, flags)) ImGui.OpenPopup(popup);
        if (ImGui.IsItemHovered())
        {
            var colorName = current == 0 ? "跟随聊天栏" : $"当前色号 {current}";
            ImGui.SetTooltip($"选择{label}颜色（{colorName}）" + (hint == null ? "" : $"\n{hint}"));
        }
        if (!ImGui.IsPopupOpen(popup)) return current;

        ImGui.SetNextWindowSizeConstraints(Vector2.Zero, new Vector2(float.MaxValue, UiTheme.Px(320f)));
        if (!ImGui.BeginPopup(popup)) return current;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.TextPrimary, $"{label}颜色 · {(current == 0 ? "跟随聊天栏" : current.ToString())}");
        ImGui.SameLine();
        if (UiWidgets.ActionButton("##default", "恢复默认", variant: ButtonVariant.Ghost,
                size: new Vector2(ImGui.CalcTextSize("恢复默认").X + UiTheme.Px(18f), ImGui.GetFrameHeight())))
        {
            current = defaultColor;
            ImGui.CloseCurrentPopup();
        }
        palette ??= chatColors.DistinctBy(pair => pair.Value).ToArray();
        var size = new Vector2(UiTheme.Px(22f));
        for (var i = 0; i < palette.Length; i++)
        {
            var (id, color) = palette[i];
            if (i % 10 != 0) ImGui.SameLine();
            if (ImGui.ColorButton($"##swatch_{id}", color, flags, size))
            {
                current = id;
                ImGui.CloseCurrentPopup();
            }
            if (current != 0 && color == preview)
                ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), UiTheme.U32(UiTheme.GoldBright), UiTheme.Px(4f));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip($"色号 {id}");
        }
        ImGui.EndPopup();
        return current;
    }
}
