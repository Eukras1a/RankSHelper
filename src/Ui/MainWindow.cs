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
    private enum NavTab { Counter, Cycles, Population, Query, Discard, Timer, Pets }
    private static readonly int TabCount = Enum.GetValues<NavTab>().Length;

    private NavTab activeTab = NavTab.Counter;
    private readonly CounterPage counterPage = new(config, catalog, counter, sync, overlay.Widgets);
    private readonly CyclesPage cyclesPage = new(catalog, counter, sync, overlay.Widgets);
    private readonly DiscardPage discardPage = new(config, catalog, discardMenu);
    private readonly PetPage petPage = new(config, catalog);
    private IDisposable? themeScope;
    private bool minimized;
    private Vector2? expandedSize;
    internal FloatingIconWindow IconWindow => field ??= new(Restore);

    internal void ToggleMain()
    {
        if (IsOpen && !minimized) IsOpen = false;
        else Restore();
    }

    internal void OpenPopulation()
    {
        activeTab = NavTab.Population;
        Restore();
    }

    private void Restore()
    {
        IconWindow.IsOpen = false;
        minimized = false;
        IsOpen = true;
        BringToFront();
    }

    private void ShowIcon()
    {
        IconWindow.Position = ImGui.GetWindowPos() - ImGui.GetMainViewport().Pos;
        IconWindow.IsOpen = true;
        IsOpen = false;
    }

    public override void OnOpen()
    {
        minimized = false;
        counterPage.CollapseSettings();
        timerWindow.CollapseOverlaySettings();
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
            minimum = maximum = new Vector2(292f, 50f);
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
            onToggleMinimized: ToggleMinimized, minimized: compact, onShowIcon: ShowIcon);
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
            var character = Services.Character;
            var lineHeight = ImGui.GetTextLineHeight();
            var cardHeight = character.Length > 0
                ? Math.Max(UiTheme.Px(34f), lineHeight + UiTheme.Px(14f))
                : Math.Max(UiTheme.Px(44f), lineHeight * 2f + UiTheme.Px(16f));
            var spacing = ImGui.GetStyle().ItemSpacing.Y;
            var bottomH = cardHeight + spacing;
            var showOverlayButton = overlay.DrawConditions();
            if (showOverlayButton) bottomH += UiTheme.Px(30f) + 2f * spacing;

            var rowHeight = Math.Clamp(MathF.Floor((ImGui.GetContentRegionAvail().Y - bottomH) / TabCount - spacing),
                UiTheme.Px(28f), UiTheme.Px(38f));
            void Tab(NavTab page, string id, FontAwesomeIcon icon, string label, string? badge = null)
            {
                if (UiWidgets.SidebarNavItem(id, icon, label, activeTab == page, rowHeight, badge)) activeTab = page;
            }
            var cycleCount = cyclesPage.ActiveCount(Services.CurrentZone.World);
            Tab(NavTab.Counter, "##nav_counter", FontAwesomeIcon.Bullseye, "实时计数");
            Tab(NavTab.Cycles, "##nav_cycles", FontAwesomeIcon.Bolt, "触发周期", cycleCount > 0 ? cycleCount.ToString() : null);
            Tab(NavTab.Discard, "##nav_discard", FontAwesomeIcon.TrashAlt, "物品舍弃");
            Tab(NavTab.Pets, "##nav_pets", FontAwesomeIcon.Paw, "宠物设置");
            Tab(NavTab.Population, "##nav_pop", FontAwesomeIcon.Users, "地图人数");
            Tab(NavTab.Query, "##nav_query", FontAwesomeIcon.SearchLocation, "熊站查询");
            Tab(NavTab.Timer, "##nav_timer", FontAwesomeIcon.Clock, "开怪计时");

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
                case NavTab.Pets: petPage.Draw(); break;
                case NavTab.Population: population.Draw(); break;
                case NavTab.Query: query.Draw(); break;
                case NavTab.Timer: timerWindow.DrawPage(); break;
            }
        }
        ImGui.EndChild();
    }
}
