using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class MainWindow(Configuration config, HuntCatalog catalog, KillCounter counter, CounterSync sync,
    MapPopulation population, HuntQuery query, CounterWindow overlay, DiscardMenu discardMenu, TimerWindow timerWindow)
    : Window("S怪小助手###RankSHelper")
{
    private enum NavTab { Counter, Cycles, Population, Query, Discard, Timer }

    private NavTab activeTab = NavTab.Counter;
    private readonly CounterPage counterPage = new(config, catalog, counter, sync, overlay.Widgets);
    private readonly CyclesPage cyclesPage = new(catalog, counter, sync, overlay.Widgets);
    private readonly DiscardPage discardPage = new(config, catalog, discardMenu);
    private IDisposable? themeScope;
    private bool minimized;
    private Vector2? expandedSize;

    internal void ToggleMain()
    {
        if (IsOpen && minimized)
        {
            minimized = false;
            BringToFront();
        }
        else Toggle();
    }

    internal void OpenPopulation()
    {
        minimized = false;
        IsOpen = true;
        activeTab = NavTab.Population;
        BringToFront();
    }

    public override void OnOpen()
    {
        minimized = false;
        Size = new Vector2(780, 540);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.NoTitleBar;
        var minimum = new Vector2(680f, 440f);
        var maximum = new Vector2(float.MaxValue);
        if (minimized)
        {
            Flags |= ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoSavedSettings;
            minimum = maximum = new Vector2(256f, 50f);
        }
        else if (expandedSize is { } size)
        {
            minimum = maximum = size;
            expandedSize = null;
        }
        SizeConstraints = new WindowSizeConstraints { MinimumSize = minimum, MaximumSize = maximum };
        themeScope = UiTheme.PushTheme(windowPadding: 0f);
    }

    public override void PostDraw()
    {
        themeScope?.Dispose();
        themeScope = null;
    }

    public override void Draw()
    {
        var compact = minimized;
        var version = typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "1.2.2";
        UiWidgets.DrawWindowHeader(
            "main_win",
            "S怪小助手",
            compact ? null : $"v{version}",
            () => IsOpen = false,
            compact ? null : sync.ConnectionState,
            rightActions: !compact && overlay.DrawConditions() ? DrawHudHeaderToggle : null,
            onToggleMinimized: ToggleMinimized, minimized: compact);
        if (compact) return;

        var avail = ImGui.GetContentRegionAvail();
        var sidebarW = UiTheme.Px(176f);
        DrawSidebar(sidebarW, avail.Y);
        ImGui.SameLine(0f, 0f);
        DrawContent(avail.Y);
    }

    private void ToggleMinimized()
    {
        if (!minimized) expandedSize = ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;
        minimized = !minimized;
    }

    private void DrawHudHeaderToggle()
    {
        if (UiWidgets.IconButton(
                "##hdr_hud_toggle",
                overlay.IsOpen ? FontAwesomeIcon.Eye : FontAwesomeIcon.EyeSlash,
                overlay.IsOpen ? "隐藏计数悬浮窗" : "显示计数悬浮窗",
                active: overlay.IsOpen,
                activeColor: UiTheme.Aether,
                size: UiTheme.Px(28f)))
        {
            overlay.Toggle();
        }
    }

    private void DrawSidebar(float width, float height)
    {
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(pos, pos + new Vector2(width, height), UiTheme.U32(UiTheme.BgSidebar), UiTheme.Px(10f), ImDrawFlags.RoundCornersBottomLeft);
        draw.AddLine(pos + new Vector2(width - 1f, 0f), pos + new Vector2(width - 1f, height), UiTheme.U32(UiTheme.BorderSubtle), 1f);

        using var pad = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(UiTheme.Px(12f), UiTheme.Px(14f)));
        if (ImGui.BeginChild("##main_sidebar", new Vector2(width, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            var activeCount = sync.Ready && sync.Active.Count > 0 ? sync.Active.Count.ToString() : null;

            if (UiWidgets.SidebarNavItem("##nav_counter", FontAwesomeIcon.Bullseye, "实时计数", activeTab == NavTab.Counter))
                activeTab = NavTab.Counter;
            if (UiWidgets.SidebarNavItem("##nav_cycles", FontAwesomeIcon.Bolt, "触发周期", activeTab == NavTab.Cycles, activeCount, UiTheme.Aether))
                activeTab = NavTab.Cycles;
            if (UiWidgets.SidebarNavItem("##nav_discard", FontAwesomeIcon.TrashAlt, "物品舍弃", activeTab == NavTab.Discard))
                activeTab = NavTab.Discard;
            if (UiWidgets.SidebarNavItem("##nav_pop", FontAwesomeIcon.Users, "地图人数", activeTab == NavTab.Population))
                activeTab = NavTab.Population;
            if (UiWidgets.SidebarNavItem("##nav_query", FontAwesomeIcon.SearchLocation, "熊站查询", activeTab == NavTab.Query))
                activeTab = NavTab.Query;
            if (UiWidgets.SidebarNavItem("##nav_timer", FontAwesomeIcon.Clock, "开怪计时", activeTab == NavTab.Timer))
                activeTab = NavTab.Timer;

            var character = Services.Character;
            var lineHeight = ImGui.GetTextLineHeight();
            var cardHeight = character.Length > 0
                ? Math.Max(UiTheme.Px(34f), lineHeight + UiTheme.Px(14f))
                : Math.Max(UiTheme.Px(44f), lineHeight * 2f + UiTheme.Px(16f));
            var spacing = ImGui.GetStyle().ItemSpacing.Y;
            var bottomH = cardHeight + spacing;
            var showOverlayButton = overlay.DrawConditions();
            if (showOverlayButton) bottomH += UiTheme.Px(30f) + 2f * spacing;
            var remaining = ImGui.GetContentRegionAvail().Y - bottomH;
            if (remaining > 0f) ImGui.Dummy(new Vector2(0f, remaining));

            if (showOverlayButton)
            {
                if (UiWidgets.ActionButton(
                        "##side_hud_btn",
                        overlay.IsOpen ? "隐藏计数窗" : "显示计数窗",
                        overlay.IsOpen ? FontAwesomeIcon.EyeSlash : FontAwesomeIcon.Eye,
                        ButtonVariant.Secondary,
                        new Vector2(ImGui.GetContentRegionAvail().X, UiTheme.Px(30f))))
                {
                    overlay.Toggle();
                }
                ImGui.Spacing();
            }

            DrawSidebarIdentityCard(character, cardHeight);
        }
        ImGui.EndChild();
    }

    private static void DrawSidebarIdentityCard(string character, float height)
    {
        var loggedIn = character.Length > 0;
        var pos = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var draw = ImGui.GetWindowDrawList();

        draw.AddRectFilled(pos, pos + new Vector2(w, height), UiTheme.U32(UiTheme.BgCard), UiTheme.Px(8f));
        draw.AddRect(pos, pos + new Vector2(w, height), UiTheme.U32(UiTheme.BorderSubtle), UiTheme.Px(8f));

        var label = loggedIn ? character : "未登录角色";
        var padX = UiTheme.Px(10f);
        draw.PushClipRect(pos, pos + new Vector2(w - padX * 0.5f, height), true);
        if (loggedIn)
        {
            var textY = pos.Y + (height - ImGui.GetFontSize()) * 0.5f;
            draw.AddText(new Vector2(pos.X + padX, textY), UiTheme.U32(UiTheme.TextPrimary), label);
        }
        else
        {
            draw.AddText(pos + new Vector2(padX, UiTheme.Px(7f)), UiTheme.U32(UiTheme.TextMuted), label);
            draw.AddText(pos + new Vector2(padX, UiTheme.Px(7f) + ImGui.GetFontSize() + UiTheme.Px(2f)), UiTheme.U32(UiTheme.TextMuted), "登录后自动连接");
        }
        draw.PopClipRect();

        ImGui.Dummy(new Vector2(w, height));
    }

    private void DrawContent(float height)
    {
        using var pad = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(UiTheme.Px(20f), UiTheme.Px(16f)));
        if (ImGui.BeginChild("##main_content", new Vector2(0f, height), false, ImGuiWindowFlags.AlwaysUseWindowPadding))
        {
            switch (activeTab)
            {
                case NavTab.Counter: counterPage.Draw(); break;
                case NavTab.Cycles: cyclesPage.Draw(); break;
                case NavTab.Discard: discardPage.Draw(); break;
                case NavTab.Population: population.Draw(); break;
                case NavTab.Query: query.Draw(); break;
                case NavTab.Timer: timerWindow.DrawPage(); break;
            }
        }
        ImGui.EndChild();
    }
}
