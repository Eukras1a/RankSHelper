using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace RankSHelper.Ui;

internal enum ButtonVariant { Primary, Secondary, Danger, Ghost, DangerOutline }

internal static partial class UiWidgets
{
    private readonly record struct CardState(Vector2 Start, float Width, float InnerWidth, float Padding, Vector4? AccentLeft, Vector4? BgOverride);
    private static readonly Stack<CardState> CardStack = new();

    internal static float AvailWidth => CardStack.TryPeek(out var s) ? s.InnerWidth : Math.Max(40f, ImGui.GetContentRegionAvail().X);

    internal static void DrawPluginIcon(Vector2 pos, float size, bool hovered = false)
    {
        var draw = ImGui.GetWindowDrawList();
        var end = pos + new Vector2(size);
        var radius = UiTheme.Px(6f);
        if (UiTheme.GetPluginIcon()?.GetWrapOrDefault() is { } wrap)
            draw.AddImageRounded(wrap.Handle, pos, end, Vector2.Zero, Vector2.One, 0xFFFFFFFF, radius);
        else
        {
            draw.AddRectFilled(pos, end, UiTheme.U32(UiTheme.GoldSoft), radius);
            DrawCenteredIcon(draw, pos, new Vector2(size), FontAwesomeIcon.Crosshairs, UiTheme.Gold);
        }
        draw.AddRect(pos, end, UiTheme.U32(hovered ? UiTheme.GoldBright : UiTheme.BorderAccent), radius);
    }

    internal static float DrawWindowHeader(
        string id,
        string title,
        string? subtitle,
        Action onClose,
        CounterConnectionState? connectionState = null,
        Action? rightActions = null,
        bool draggable = true,
        bool showPluginIcon = true,
        Action? onToggleMinimized = null,
        bool minimized = false,
        Action? onShowIcon = null,
        float? overlayWidth = null)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = overlayWidth.HasValue ? ImGui.GetCursorScreenPos() : ImGui.GetWindowPos();
        var width = overlayWidth ?? ImGui.GetWindowWidth();
        var height = UiTheme.Px(50f);
        var padX = UiTheme.Px(16f);

        // Header surface + subtle bottom divider + top gold accent hairline
        if (!overlayWidth.HasValue)
            draw.AddRectFilled(pos, pos + new Vector2(width, height), UiTheme.U32(UiTheme.BgHeader), UiTheme.Px(10f), ImDrawFlags.RoundCornersTop);
        draw.AddRectFilledMultiColor(
            pos + new Vector2(UiTheme.Px(14f), 0f),
            pos + new Vector2(width - UiTheme.Px(14f), UiTheme.Px(2f)),
            UiTheme.U32(UiTheme.Gold, 0.05f),
            UiTheme.U32(UiTheme.Gold, 0.65f),
            UiTheme.U32(UiTheme.Gold, 0.65f),
            UiTheme.U32(UiTheme.Gold, 0.05f));
        draw.AddLine(pos + new Vector2(0f, height), pos + new Vector2(width, height), ImGui.GetColorU32(ImGuiCol.Border), 1f);

        // Left: emblem + title + subtitle
        var cursorX = pos.X + padX;
        if (showPluginIcon)
        {
            var iconSize = UiTheme.Px(26f);
            DrawPluginIcon(new Vector2(cursorX, pos.Y + (height - iconSize) * 0.5f), iconSize);
            cursorX += iconSize + UiTheme.Px(10f);
        }

        var titleSize = ImGui.CalcTextSize(title);
        var titleY = pos.Y + (height - titleSize.Y) * 0.5f;
        draw.AddText(new Vector2(cursorX, titleY), ImGui.GetColorU32(ImGuiCol.Text), title);
        cursorX += titleSize.X + UiTheme.Px(10f);

        if (!string.IsNullOrEmpty(subtitle))
        {
            var subSize = ImGui.CalcTextSize(subtitle);
            var pillH = subSize.Y + UiTheme.Px(6f);
            var pillW = subSize.X + UiTheme.Px(14f);
            var pillPos = new Vector2(cursorX, pos.Y + (height - pillH) * 0.5f);
            draw.AddRectFilled(pillPos, pillPos + new Vector2(pillW, pillH), UiTheme.U32(UiTheme.GoldSoft), pillH * 0.5f);
            draw.AddText(pillPos + new Vector2(UiTheme.Px(7f), UiTheme.Px(3f)), UiTheme.U32(UiTheme.GoldBright), subtitle);
            cursorX += pillW + UiTheme.Px(8f);
        }

        // Right controls: close button, optional extra actions, connection badge
        var btnSize = UiTheme.Px(28f);
        if (overlayWidth.HasValue) btnSize = Math.Max(btnSize, ImGui.GetFontSize() + UiTheme.Px(6f));
        var rightEdge = pos.X + width - padX;
        void HeaderAction(string key, FontAwesomeIcon icon, string tooltip, Action? action)
        {
            if (action == null) return;
            var buttonPos = new Vector2(rightEdge - btnSize, pos.Y + (height - btnSize) * 0.5f);
            ImGui.SetCursorScreenPos(buttonPos);
            if (IconButton($"##{id}_{key}", icon, tooltip, size: btnSize)) action();
            rightEdge = buttonPos.X - UiTheme.Px(8f);
        }
        HeaderAction("close", FontAwesomeIcon.Times, "关闭窗口", onClose);
        HeaderAction("minimize", minimized ? FontAwesomeIcon.WindowRestore : FontAwesomeIcon.Minus,
            minimized ? "还原窗口" : "最小化", onToggleMinimized);
        HeaderAction("icon", FontAwesomeIcon.CompressAlt, "收起为悬浮图标", onShowIcon);

        if (rightActions != null)
        {
            ImGui.SetCursorScreenPos(new Vector2(rightEdge - UiTheme.Px(28f), pos.Y + (height - btnSize) * 0.5f));
            rightActions();
            rightEdge = ImGui.GetItemRectMin().X - UiTheme.Px(8f);
        }

        if (connectionState is { } state)
        {
            var (dotCol, bgCol, text) = ConnectionStyle(state);
            var pillSize = MeasureConnectionBadge(text);
            var badgePos = new Vector2(rightEdge - pillSize.X, pos.Y + (height - pillSize.Y) * 0.5f);
            DrawConnectionBadgeAt(draw, badgePos, pillSize, dotCol, bgCol, text);
            rightEdge = badgePos.X - UiTheme.Px(8f);
        }

        // Drag area spans only unused header space so right buttons remain 100% clickable
        if (draggable)
        {
            var dragWidth = Math.Max(20f, rightEdge - pos.X);
            ImGui.SetCursorScreenPos(pos);
            ImGui.InvisibleButton($"##{id}_drag", new Vector2(dragWidth, height));
            if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
                ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
        }

        ImGui.SetCursorScreenPos(pos + new Vector2(0f, height));
        ImGui.Dummy(Vector2.Zero);
        return height;
    }

    internal static bool SidebarNavItem(
        string id,
        FontAwesomeIcon icon,
        string label,
        bool selected,
        float height,
        string? badge = null,
        Vector4? badgeColor = null)
    {
        var draw = ImGui.GetWindowDrawList();
        var availW = Math.Min(AvailWidth, Math.Max(40f, ImGui.GetContentRegionAvail().X));
        var pos = ImGui.GetCursorScreenPos();
        var size = new Vector2(availW, height);

        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();

        var bg = selected ? UiTheme.GoldSoft : hovered ? UiTheme.BgCardHover : Vector4.Zero;
        if (bg.W > 0.01f)
            draw.AddRectFilled(pos, pos + size, UiTheme.U32(bg), UiTheme.Px(8f));
        if (selected)
        {
            draw.AddRect(pos, pos + size, UiTheme.U32(UiTheme.BorderAccent), UiTheme.Px(8f));
            var barW = UiTheme.Px(3f);
            var barPad = UiTheme.Px(8f);
            draw.AddRectFilled(
                pos + new Vector2(0f, barPad),
                pos + new Vector2(barW, height - barPad),
                UiTheme.U32(UiTheme.GoldBright),
                barW * 0.5f);
        }

        var iconColor = selected ? UiTheme.GoldBright : hovered ? UiTheme.TextPrimary : UiTheme.TextSecondary;
        var textColor = selected ? UiTheme.TextPrimary : hovered ? UiTheme.TextPrimary : UiTheme.TextSecondary;
        var iconArea = new Vector2(UiTheme.Px(34f), height);
        DrawCenteredIcon(draw, pos + new Vector2(UiTheme.Px(4f), 0f), iconArea, icon, iconColor);

        var labelSize = ImGui.CalcTextSize(label);
        draw.AddText(
            pos + new Vector2(UiTheme.Px(38f), (height - labelSize.Y) * 0.5f),
            UiTheme.U32(textColor),
            label);

        if (!string.IsNullOrEmpty(badge))
        {
            var bColor = badgeColor ?? UiTheme.Aether;
            var bText = ImGui.CalcTextSize(badge);
            var bPadX = UiTheme.Px(7f);
            var bH = bText.Y + UiTheme.Px(4f);
            var bW = Math.Max(bH, bText.X + bPadX * 2f);
            var bPos = pos + new Vector2(availW - bW - UiTheme.Px(8f), (height - bH) * 0.5f);
            draw.AddRectFilled(bPos, bPos + new Vector2(bW, bH), UiTheme.U32(bColor, 0.20f), bH * 0.5f);
            draw.AddText(
                bPos + new Vector2((bW - bText.X) * 0.5f, (bH - bText.Y) * 0.5f),
                UiTheme.U32(bColor),
                badge);
        }

        return clicked;
    }

    internal static void SectionHeader(string title, FontAwesomeIcon? icon = null)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var x = pos.X;
        var titleSize = ImGui.CalcTextSize(title);

        if (icon is { } ic)
        {
            var boxSize = titleSize.Y + UiTheme.Px(6f);
            DrawCenteredIcon(draw, new Vector2(x, pos.Y - UiTheme.Px(2f)), new Vector2(boxSize), ic, UiTheme.Gold);
            x += boxSize + UiTheme.Px(6f);
        }

        draw.AddText(new Vector2(x, pos.Y), UiTheme.U32(UiTheme.TextPrimary), title);
        ImGui.SetCursorScreenPos(new Vector2(pos.X, pos.Y + titleSize.Y + UiTheme.Px(6f)));
        ImGui.Dummy(Vector2.Zero);
    }

    internal static float BeginCard(string id, Vector4? accentLeft = null, float padding = 14f, Vector4? bgOverride = null)
    {
        var pad = UiTheme.Px(padding);
        var start = ImGui.GetCursorScreenPos();
        var width = Math.Max(60f, ImGui.GetContentRegionAvail().X);
        var draw = ImGui.GetWindowDrawList();
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);

        ImGui.PushID(id);
        ImGui.BeginGroup();
        ImGui.SetCursorScreenPos(start + new Vector2(pad, pad));
        ImGui.BeginGroup();
        var innerWidth = Math.Max(20f, width - pad * 2f);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + innerWidth);
        ImGui.PushItemWidth(innerWidth);

        CardStack.Push(new(start, width, innerWidth, pad, accentLeft, bgOverride));
        return innerWidth;
    }

    internal static void EndCard()
    {
        var state = CardStack.Pop();
        ImGui.PopItemWidth();
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var itemMaxY = ImGui.GetItemRectMax().Y;
        ImGui.EndGroup();
        ImGui.PopID();

        var endY = Math.Max(state.Start.Y + state.Padding * 2f, itemMaxY + state.Padding);
        var min = state.Start;
        var max = new Vector2(state.Start.X + state.Width, endY);

        var draw = ImGui.GetWindowDrawList();
        draw.ChannelsSetCurrent(0);
        var rounding = UiTheme.Px(10f);
        draw.AddRectFilled(min, max, UiTheme.U32(state.BgOverride ?? UiTheme.BgCard), rounding);
        draw.AddRect(min, max, UiTheme.U32(UiTheme.BorderSubtle), rounding);

        if (state.AccentLeft is { } accent)
        {
            var barW = UiTheme.Px(3f);
            var insetY = UiTheme.Px(8f);
            if (max.Y - min.Y > insetY * 2f + 2f)
            {
                draw.AddRectFilled(
                    new Vector2(min.X, min.Y + insetY),
                    new Vector2(min.X + barW, max.Y - insetY),
                    UiTheme.U32(accent),
                    barW * 0.5f);
            }
        }

        draw.ChannelsMerge();
        ImGui.SetCursorScreenPos(new Vector2(min.X, endY));
        ImGui.Dummy(Vector2.Zero);
    }

    internal static void DrawCenteredIcon(ImDrawListPtr draw, Vector2 boxPos, Vector2 boxSize, FontAwesomeIcon icon, Vector4 color)
    {
        var str = icon.ToIconString();
        using var _ = Services.Plugin.UiBuilder.IconFontFixedWidthHandle.Push();
        var textSize = ImGui.CalcTextSize(str);
        var textPos = boxPos + (boxSize - textSize) * 0.5f;
        draw.AddText(textPos, UiTheme.U32(color), str);
    }

    internal static string FormatTime(long milliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToLocalTime().ToString("MM-dd HH:mm");

    internal static string FormatDuration(TimeSpan span)
    {
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours}小时{span.Minutes}分";
        if (span.TotalMinutes >= 1) return $"{(int)span.TotalMinutes}分";
        return $"{Math.Max(1, (int)span.TotalSeconds)}秒";
    }
}
