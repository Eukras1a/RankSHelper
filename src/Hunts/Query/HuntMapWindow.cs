using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class HuntMapWindow(HuntCatalog catalog) : Window("候选点位###RankSHelperMap")
{
    internal (QueryKey Key, string World)? Target { get; private set; }
    private uint territory;
    private GameMap? info;
    private string title = "";
    private string? triggerPhase;
    private string pointsMessage = "";
    private SpawnPoint[] points = [];
    private string[] pointNames = [];
    private int selected = -1;
    private IDisposable? themeScope;

    internal void OpenMap(QueryKey key, string worldName, string? phase = null)
    {
        Target = (key, worldName);
        territory = key.Hunt.Territory;
        info = catalog.Map(territory);
        title = Zone.WithInstance($"{worldName} · {key.Hunt.Name}", key.Instance);
        triggerPhase = phase;
        pointsMessage = "正在查询熊站候选点位…";
        points = [];
        pointNames = [];
        selected = -1;
        SizeCondition = ImGuiCond.FirstUseEver;
        Size = new Vector2(740, 540);
        IsOpen = true;
    }

    internal void SetPoints(SpawnPoint[] data, string? error = null)
    {
        var selectedKey = selected >= 0 && selected < points.Length ? points[selected].Key : null;
        points = data;
        selected = selectedKey == null ? -1 : Array.FindIndex(points, point => point.Key == selectedKey);
        pointNames = data.Select(p => p.Key.Replace("SpawnPoint", "点位 ")).ToArray();
        pointsMessage = error ?? "熊站当前没有候选点位。";
    }

    internal void CloseAutomatic()
    {
        if (triggerPhase != null) IsOpen = false;
    }

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.NoTitleBar;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(540f, 400f),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };
        themeScope = UiTheme.PushTheme(windowPadding: 0f);
    }

    public override void PostDraw()
    {
        themeScope?.Dispose();
        themeScope = null;
    }

    public override void Draw()
    {
        UiWidgets.DrawWindowHeader("map_win", "候选点位", title, () => IsOpen = false, showPluginIcon: false);

        using var bodyPadding = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(UiTheme.Px(16f), UiTheme.Px(14f)));
        if (!ImGui.BeginChild("##map_body", Vector2.Zero, false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            ImGui.EndChild();
            return;
        }

        if (triggerPhase != null)
        {
            var isForced = triggerPhase.Contains("强制");
            var fg = isForced ? UiTheme.Danger : UiTheme.Aether;
            var bg = isForced ? UiTheme.DangerSoft : UiTheme.AetherSoft;
            UiWidgets.Badge(triggerPhase, fg, bg, isForced ? FontAwesomeIcon.ExclamationCircle : FontAwesomeIcon.Bullseye);
            ImGui.Spacing();
        }

        if (points.Length == 0)
        {
            UiWidgets.BeginCard("map_empty", accentLeft: UiTheme.TextMuted);
            ImGui.TextColored(UiTheme.TextSecondary, pointsMessage);
            UiWidgets.EndCard();
            ImGui.EndChild();
            return;
        }

        var available = ImGui.GetContentRegionAvail();
        var listWidth = UiTheme.Px(220f);
        var gap = UiTheme.Px(14f);

        if (info != null && Services.Textures.GetFromGame(info.Texture).GetWrapOrDefault() is { } texture)
        {
            var side = Math.Clamp(Math.Min(available.X - listWidth - gap - UiTheme.Px(8f), available.Y - UiTheme.Px(8f)), UiTheme.Px(180f), UiTheme.Px(520f));
            var size = new Vector2(side);
            var framePad = UiTheme.Px(4f);
            var framePos = ImGui.GetCursorScreenPos();
            var origin = framePos + new Vector2(framePad);
            var draw = ImGui.GetWindowDrawList();

            draw.AddRectFilled(framePos, framePos + size + new Vector2(framePad * 2f), UiTheme.U32(UiTheme.BgCard), UiTheme.Px(10f));
            draw.AddRect(framePos, framePos + size + new Vector2(framePad * 2f), UiTheme.U32(UiTheme.BorderSubtle), UiTheme.Px(10f));
            draw.AddImageRounded(texture.Handle, origin, origin + size, Vector2.Zero, Vector2.One, 0xFFFFFFFF, UiTheme.Px(7f));

            var mouse = ImGui.GetIO().MousePos;
            var hoveredIdx = -1;
            var hitR = UiTheme.Px(12f);

            for (var i = 0; i < points.Length; i++)
            {
                var pos = origin + info.ToTexture(new(points[i].X, points[i].Y), size);
                var isHovered = Vector2.DistanceSquared(mouse, pos) <= hitR * hitR && ImGui.IsWindowHovered();
                if (isHovered) hoveredIdx = i;
                var isSelected = i == selected;

                var pinR = UiTheme.Px(isSelected || isHovered ? 8.5f : 6.5f);
                var pinCol = isSelected ? UiTheme.GoldBright : isHovered ? UiTheme.AetherBright : UiTheme.Aether;
                if (isSelected || isHovered)
                    draw.AddCircleFilled(pos, pinR + UiTheme.Px(4f), UiTheme.U32(pinCol, 0.30f));

                draw.AddCircleFilled(pos, pinR, UiTheme.U32(UiTheme.BgHeader));
                draw.AddCircleFilled(pos, pinR - UiTheme.Px(1.8f), UiTheme.U32(pinCol));

                var num = (i + 1).ToString();
                var numSize = ImGui.CalcTextSize(num);
                draw.AddText(pos - numSize * 0.5f, UiTheme.U32(UiTheme.BgHeader), num);
            }

            ImGui.SetCursorScreenPos(framePos);
            ImGui.InvisibleButton("##map_canvas", size + new Vector2(framePad * 2f));
            if (hoveredIdx >= 0)
            {
                var hp = points[hoveredIdx];
                ImGui.SetTooltip($"{pointNames[hoveredIdx]} ({hp.X:F1}, {hp.Y:F1})\n点击在游戏地图中标记");
                if (ImGui.IsItemClicked())
                {
                    selected = hoveredIdx;
                    Services.GameGui.OpenMapWithMapLink(new(territory, info.Id, hp.X, hp.Y));
                }
            }

            ImGui.SameLine(0f, gap);
        }

        if (ImGui.BeginChild("##point_list", Vector2.Zero))
        {
            ImGui.TextColored(UiTheme.TextSecondary, $"候选坐标 ({points.Length}) · 点击标记地图");
            ImGui.Spacing();

            for (var i = 0; i < points.Length; i++)
            {
                var pt = points[i];
                var isSelected = i == selected;
                var cardW = Math.Max(80f, ImGui.GetContentRegionAvail().X);
                var cardH = UiTheme.Px(44f);
                var pos = ImGui.GetCursorScreenPos();
                var draw = ImGui.GetWindowDrawList();

                var clicked = ImGui.InvisibleButton($"##pt_card_{i}", new Vector2(cardW, cardH));
                var hovered = ImGui.IsItemHovered();

                var bg = isSelected ? UiTheme.GoldSoft : hovered ? UiTheme.BgCardHover : UiTheme.BgCard;
                var border = isSelected ? UiTheme.BorderAccent : hovered ? UiTheme.BorderAccent with { W = 0.25f } : UiTheme.BorderSubtle;
                draw.AddRectFilled(pos, pos + new Vector2(cardW, cardH), UiTheme.U32(bg), UiTheme.Px(8f));
                draw.AddRect(pos, pos + new Vector2(cardW, cardH), UiTheme.U32(border), UiTheme.Px(8f));

                var badgeSize = UiTheme.Px(24f);
                var badgePos = pos + new Vector2(UiTheme.Px(10f), (cardH - badgeSize) * 0.5f);
                draw.AddRectFilled(badgePos, badgePos + new Vector2(badgeSize), UiTheme.U32(isSelected ? UiTheme.Gold : UiTheme.AetherSoft), UiTheme.Px(6f));
                var idxStr = (i + 1).ToString("D2");
                var idxSize = ImGui.CalcTextSize(idxStr);
                draw.AddText(badgePos + (new Vector2(badgeSize) - idxSize) * 0.5f, UiTheme.U32(isSelected ? UiTheme.BgHeader : UiTheme.AetherBright), idxStr);

                var textX = badgePos.X + badgeSize + UiTheme.Px(10f);
                var nameStr = pointNames[i];
                var coordStr = $"X: {pt.X:F1}   Y: {pt.Y:F1}";
                var nameSize = ImGui.CalcTextSize(nameStr);
                var coordSize = ImGui.CalcTextSize(coordStr);
                var blockH = nameSize.Y + UiTheme.Px(2f) + coordSize.Y;
                var textY = pos.Y + (cardH - blockH) * 0.5f;

                draw.AddText(new Vector2(textX, textY), UiTheme.U32(isSelected ? UiTheme.GoldBright : UiTheme.TextPrimary), nameStr);
                draw.AddText(new Vector2(textX, textY + nameSize.Y + UiTheme.Px(2f)), UiTheme.U32(UiTheme.TextMuted), coordStr);

                var iconBox = new Vector2(UiTheme.Px(24f), cardH);
                UiWidgets.DrawCenteredIcon(draw, new Vector2(pos.X + cardW - UiTheme.Px(30f), pos.Y), iconBox, FontAwesomeIcon.MapMarkerAlt, isSelected ? UiTheme.GoldBright : UiTheme.TextMuted);

                if (clicked && info != null)
                {
                    selected = i;
                    Services.GameGui.OpenMapWithMapLink(new(territory, info.Id, pt.X, pt.Y));
                }
                ImGui.Dummy(new Vector2(0f, UiTheme.Px(4f)));
            }
        }
        ImGui.EndChild();
        ImGui.EndChild();
    }
}
