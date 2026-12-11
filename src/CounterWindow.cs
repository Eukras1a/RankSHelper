using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class CounterWindow(Configuration config, CounterSync sync, HuntCatalog catalog)
    : Window("计数窗口###RankSHelperCounter")
{
    private readonly Dictionary<Zone, string> locations = [];
    private IDisposable? themeScope;

    public override bool DrawConditions() => !HuntRules.Targets(Services.CurrentZone.Territory).IsEmpty;

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground;
        if (config.CounterLocked) Flags |= ImGuiWindowFlags.NoMove;
        if (config.CounterAutoResize) Flags |= ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoResize;

        SizeConstraints = config.CounterAutoResize
            ? new WindowSizeConstraints
            {
                MinimumSize = new Vector2(268f, 0f),
                MaximumSize = new Vector2(460f, float.MaxValue),
            }
            : new WindowSizeConstraints
            {
                MinimumSize = new Vector2(250f, 120f),
                MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
            };

        themeScope = UiTheme.PushTheme(windowPadding: UiTheme.Px(14f));
    }

    public override void PostDraw()
    {
        themeScope?.Dispose();
        themeScope = null;
    }

    public override void Draw()
    {
        var draw = ImGui.GetWindowDrawList();
        var winPos = ImGui.GetWindowPos();
        var winSize = ImGui.GetWindowSize();
        var rounding = UiTheme.Px(10f);

        if (config.CounterBgOpacity > 0.01f)
        {
            var alpha = Math.Clamp(config.CounterBgOpacity, 0f, 0.98f);
            draw.AddRectFilled(winPos, winPos + winSize, UiTheme.U32(UiTheme.BgWindow, alpha), rounding);
            draw.AddRect(winPos, winPos + winSize, UiTheme.U32(UiTheme.BorderSubtle, Math.Min(1f, alpha + 0.14f)), rounding);
            draw.AddRectFilledMultiColor(
                winPos + new Vector2(UiTheme.Px(12f), 0f),
                winPos + new Vector2(winSize.X - UiTheme.Px(12f), UiTheme.Px(2f)),
                UiTheme.U32(UiTheme.Gold, 0.15f * alpha),
                UiTheme.U32(UiTheme.Aether, 0.85f * alpha),
                UiTheme.U32(UiTheme.Aether, 0.85f * alpha),
                UiTheme.U32(UiTheme.Gold, 0.15f * alpha));
        }

        var zone = Services.CurrentZone;
        if (!config.CounterCompact)
        {
            DrawHudHeader(zone);
            ImGui.Spacing();
        }

        if (HuntRules.DiscardFor(zone.Territory) is { } rule)
        {
            var ruleText = rule.Item == 0
                ? "手动舍弃任意物品 · 每次记 1 次"
                : $"手动舍弃 {catalog.ItemName(rule.Item)} · ≥{rule.StackSize} 个/组";
            UiWidgets.Badge(ruleText, UiTheme.GoldBright, UiTheme.GoldSoft, FontAwesomeIcon.InfoCircle);
            ImGui.Spacing();
        }

        var own = sync.DisplayedLocal(zone);
        if (sync.Ready && sync.Active.TryGetValue(zone, out var shared))
        {
            DrawHudMeta(shared.Started, shared.Failures, shared.CycleTotal, waitingSync: false);
            DrawTargetProgressList(zone, shared.Counts, own?.Counts);
        }
        else if (own != null && (own.Counts.Count > 0 || own.Failures > 0))
        {
            DrawHudMeta(own.Started, own.Failures, own.CycleTotal, waitingSync: sync.Ready);
            DrawTargetProgressList(zone, own.Counts, ownCounts: null);
        }
        else
        {
            ImGui.TextColored(UiTheme.TextMuted, "当前地图暂无计数");
        }

        if (HuntRules.CanReportFailure(zone.Territory))
        {
            ImGui.Spacing();
            var reason = sync.FailureUnavailable(zone);
            var ready = reason == null;
            if (UiWidgets.ActionButton(
                    "##hud_report_failure",
                    ready ? "寄了点我" : "寄了点我（未达标）",
                    FontAwesomeIcon.SkullCrossbones,
                    ready ? ButtonVariant.Danger : ButtonVariant.Secondary,
                    new Vector2(ImGui.GetContentRegionAvail().X, UiTheme.Px(30f)),
                    disabled: !ready))
            {
                sync.ReportFailure();
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(reason ?? "报告本线本轮失败，本周期继续累计");
        }

        if (sync.IsFinishing(zone))
        {
            ImGui.Spacing();
            UiWidgets.Badge("等待服务确认结算…", UiTheme.Warning, UiTheme.WarningSoft, FontAwesomeIcon.Clock);
        }
    }

    private void DrawHudHeader(Zone zone)
    {
        var draw = ImGui.GetWindowDrawList();
        var availW = ImGui.GetContentRegionAvail().X;
        var rowPos = ImGui.GetCursorScreenPos();
        var btnSize = UiTheme.Px(22f);
        var (dotCol, _, connLabel) = UiWidgets.ConnectionStyle(sync.ConnectionState);

        var dotCenter = new Vector2(rowPos.X + UiTheme.Px(6f), rowPos.Y + btnSize * 0.5f);
        draw.AddCircleFilled(dotCenter, UiTheme.Px(5.5f), UiTheme.U32(dotCol, 0.25f));
        draw.AddCircleFilled(dotCenter, UiTheme.Px(3.4f), UiTheme.U32(dotCol));

        var loc = Location(zone);
        var locSize = ImGui.CalcTextSize(loc);
        var textPos = new Vector2(rowPos.X + UiTheme.Px(16f), rowPos.Y + (btnSize - locSize.Y) * 0.5f);
        draw.AddText(textPos, UiTheme.U32(UiTheme.TextPrimary), loc);

        // Hovering dot + location shows connection state tooltip
        ImGui.SetCursorScreenPos(rowPos);
        ImGui.InvisibleButton("##hud_header_drag", new Vector2(Math.Max(40f, availW - btnSize - UiTheme.Px(6f)), btnSize));
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"{connLabel}\n{(config.CounterLocked ? "悬浮窗已锁定" : "拖动此处可移动悬浮窗")}");
        if (!config.CounterLocked && ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);

        ImGui.SetCursorScreenPos(new Vector2(rowPos.X + availW - btnSize, rowPos.Y));
        if (UiWidgets.IconButton(
                "##hud_lock_toggle",
                config.CounterLocked ? FontAwesomeIcon.Lock : FontAwesomeIcon.LockOpen,
                config.CounterLocked ? "解锁悬浮窗位置" : "锁定悬浮窗位置",
                active: config.CounterLocked,
                activeColor: UiTheme.Gold,
                size: btnSize))
        {
            config.CounterLocked = !config.CounterLocked;
            config.Save();
        }

        draw.AddLine(
            new Vector2(rowPos.X, rowPos.Y + btnSize + UiTheme.Px(6f)),
            new Vector2(rowPos.X + availW, rowPos.Y + btnSize + UiTheme.Px(6f)),
            UiTheme.U32(UiTheme.BorderSubtle),
            1f);
        ImGui.SetCursorScreenPos(new Vector2(rowPos.X, rowPos.Y + btnSize + UiTheme.Px(8f)));
        ImGui.Dummy(Vector2.Zero);
    }

    private static void DrawHudMeta(long started, int failures, long cycleTotal, bool waitingSync)
    {
        var meta = waitingSync
            ? $"开始 {UiWidgets.FormatTime(started)} · 等待同步"
            : $"开始 {UiWidgets.FormatTime(started)}";
        ImGui.TextColored(UiTheme.TextMuted, meta);
        if (failures > 0)
        {
            ImGui.SameLine();
            UiWidgets.Badge($"已寄 {failures} · 累计 {cycleTotal}", UiTheme.Danger, UiTheme.DangerSoft);
        }
        ImGui.Spacing();
    }

    internal void DrawTargetProgressList(Zone zone, Dictionary<uint, long> counts, Dictionary<uint, long>? ownCounts)
    {
        var targets = HuntRules.Targets(zone.Territory);
        var killsReq = HuntRules.KillsPerTarget(zone.Territory);
        var gathersReq = HuntRules.GathersRequired(zone.Territory);
        var availW = UiWidgets.AvailWidth;
        var draw = ImGui.GetWindowDrawList();

        for (var i = 0; i < targets.Length; i++)
        {
            var target = targets[i];
            var count = counts.GetValueOrDefault(target);
            var ownCount = ownCounts?.GetValueOrDefault(target);
            var name = TargetName(zone, target);
            var req = killsReq > 0 ? killsReq : gathersReq;

            var rowPos = ImGui.GetCursorScreenPos();
            var nameSize = ImGui.CalcTextSize(name);
            var countText = req > 0 ? $"{count} / {req}" : $"{count}";
            var ownText = ownCount.HasValue ? $"  (本机 {ownCount.Value})" : "";
            var rightText = countText + ownText;
            var rightSize = ImGui.CalcTextSize(rightText);
            var countSize = ImGui.CalcTextSize(countText);

            var met = req > 0 && count >= req;
            var countColor = met ? UiTheme.Success : UiTheme.TextPrimary;

            draw.AddText(rowPos, UiTheme.U32(UiTheme.TextSecondary), name);
            var rightX = rowPos.X + Math.Max(nameSize.X + UiTheme.Px(12f), availW - rightSize.X);
            draw.AddText(new Vector2(rightX, rowPos.Y), UiTheme.U32(countColor), countText);
            if (ownText.Length > 0)
                draw.AddText(new Vector2(rightX + countSize.X, rowPos.Y), UiTheme.U32(UiTheme.Aether), ownText);

            ImGui.SetCursorScreenPos(new Vector2(rowPos.X, rowPos.Y + Math.Max(nameSize.Y, rightSize.Y) + UiTheme.Px(4f)));
            ImGui.Dummy(Vector2.Zero);

            if (req > 0)
            {
                var frac = Math.Clamp((float)count / req, 0f, 1f);
                var startCol = met ? UiTheme.Success : UiTheme.Aether;
                var endCol = met ? UiTheme.AetherBright : UiTheme.GoldBright;
                UiWidgets.ProgressBar(frac, availW, UiTheme.Px(5f), startCol, endCol);
            }

            if (i < targets.Length - 1)
                ImGui.Dummy(new Vector2(0f, UiTheme.Px(3f)));
        }
    }

    internal void DrawOverlaySettings()
    {
        var locked = config.CounterLocked;
        if (UiWidgets.ToggleSwitch("##cfg_locked", "锁定悬浮窗位置", ref locked, "开启后不可拖动计数悬浮窗"))
        {
            config.CounterLocked = locked;
            config.Save();
        }
        ImGui.Spacing();

        var autoResize = config.CounterAutoResize;
        if (UiWidgets.ToggleSwitch("##cfg_autoresize", "自动调整大小", ref autoResize, "根据当前地图目标数量自适应尺寸"))
        {
            config.CounterAutoResize = autoResize;
            config.Save();
        }
        ImGui.Spacing();

        var compact = config.CounterCompact;
        if (UiWidgets.ToggleSwitch("##cfg_compact", "精简模式", ref compact, "隐藏悬浮窗顶部的地图与连接状态栏"))
        {
            config.CounterCompact = compact;
            config.Save();
        }
        ImGui.Spacing();

        var opacity = config.CounterBgOpacity * 100f;
        ImGui.TextColored(UiTheme.TextSecondary, $"底框玻璃透明度：{opacity:0}%");
        ImGui.SetNextItemWidth(UiWidgets.AvailWidth);
        if (ImGui.SliderFloat("##cfg_opacity", ref opacity, 0f, 95f, "%.0f%%"))
        {
            config.CounterBgOpacity = Math.Clamp(opacity / 100f, 0f, 0.95f);
            config.Save();
        }
    }

    internal void DrawCycleCard(CounterRound row, bool expanded, Action onToggle)
    {
        var counts = row.CycleCounts ?? row.Counts;
        var started = row.CycleStarted == 0 ? row.Started : row.CycleStarted;
        var accent = row.Failures > 0 ? UiTheme.Danger : row.Window != null ? UiTheme.Aether : UiTheme.Gold;

        UiWidgets.BeginCard($"cycle_{row.Id}", accentLeft: accent);
        var availW = UiWidgets.AvailWidth;
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();

        var loc = Location(row.Zone);
        var huntName = catalog.ForTerritory(row.Zone.Territory)?.Name;
        var title = string.IsNullOrEmpty(huntName) ? loc : $"{loc} · {huntName}";
        var titleSize = ImGui.CalcTextSize(title);

        var headerH = Math.Max(UiTheme.Px(26f), titleSize.Y + UiTheme.Px(4f));
        if (ImGui.InvisibleButton($"##cycle_hdr_{row.Id}", new Vector2(availW, headerH)))
            onToggle();
        var hovered = ImGui.IsItemHovered();

        var chevron = expanded ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight;
        UiWidgets.DrawCenteredIcon(draw, pos, new Vector2(UiTheme.Px(16f), headerH), chevron, hovered ? UiTheme.GoldBright : UiTheme.TextSecondary);
        draw.AddText(new Vector2(pos.X + UiTheme.Px(22f), pos.Y + (headerH - titleSize.Y) * 0.5f), UiTheme.U32(hovered ? UiTheme.GoldBright : UiTheme.TextPrimary), title);

        // Right-aligned badges: total count + optional failures
        var totalStr = $"累计 {row.CycleTotal} 次";
        var totalSize = ImGui.CalcTextSize(totalStr);
        var badgeH = totalSize.Y + UiTheme.Px(6f);
        var badgeW = totalSize.X + UiTheme.Px(16f);
        var badgePos = new Vector2(pos.X + availW - badgeW, pos.Y + (headerH - badgeH) * 0.5f);
        draw.AddRectFilled(badgePos, badgePos + new Vector2(badgeW, badgeH), UiTheme.U32(UiTheme.GoldSoft), badgeH * 0.5f);
        draw.AddText(badgePos + new Vector2(UiTheme.Px(8f), UiTheme.Px(3f)), UiTheme.U32(UiTheme.GoldBright), totalStr);

        if (row.Failures > 0)
        {
            var failStr = $"已寄 {row.Failures}";
            var failSize = ImGui.CalcTextSize(failStr);
            var fW = failSize.X + UiTheme.Px(14f);
            var fPos = new Vector2(badgePos.X - fW - UiTheme.Px(6f), badgePos.Y);
            draw.AddRectFilled(fPos, fPos + new Vector2(fW, badgeH), UiTheme.U32(UiTheme.DangerSoft), badgeH * 0.5f);
            draw.AddText(fPos + new Vector2(UiTheme.Px(7f), UiTheme.Px(3f)), UiTheme.U32(UiTheme.Danger), failStr);
        }

        if (expanded)
        {
            ImGui.Spacing();
            var meta = row.Failures > 0
                ? $"开始于 {UiWidgets.FormatTime(started)}  ·  本轮已完成 {row.AttemptTotal} 次"
                : $"开始于 {UiWidgets.FormatTime(started)}";
            ImGui.TextColored(UiTheme.TextMuted, meta);

            if (row.Window != null)
            {
                ImGui.Spacing();
                UiWidgets.WindowTimeline(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), row.Window);
            }

            ImGui.Spacing();
            DrawTargetProgressList(row.Zone, counts, ownCounts: null);

            if (row.Contributors is { Count: > 0 })
            {
                ImGui.Spacing();
                ImGui.TextColored(UiTheme.TextSecondary, $"参与角色 ({row.Contributors.Count})");
                ImGui.Spacing();
                DrawContributorChips(row.RankedContributors, availW);
            }
        }

        UiWidgets.EndCard();
    }

    private static void DrawContributorChips(KeyValuePair<string, long>[] contributors, float maxWidth)
    {
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var x = start.X;
        var y = start.Y;
        var gapX = UiTheme.Px(6f);
        var gapY = UiTheme.Px(6f);
        var lineH = ImGui.GetFontSize() + UiTheme.Px(8f);

        for (var i = 0; i < contributors.Length; i++)
        {
            var (player, count) = contributors[i];
            var label = i == 0 ? $"#1 {player} · {count}" : $"{player} · {count}";
            var size = ImGui.CalcTextSize(label);
            var chipW = size.X + UiTheme.Px(14f);
            if (x > start.X && x + chipW > start.X + maxWidth)
            {
                x = start.X;
                y += lineH + gapY;
            }
            var isTop = i == 0;
            var bg = isTop ? UiTheme.GoldSoft : UiTheme.BgInput;
            var border = isTop ? UiTheme.BorderAccent : UiTheme.BorderSubtle;
            var fg = isTop ? UiTheme.GoldBright : UiTheme.TextSecondary;
            var chipPos = new Vector2(x, y);
            draw.AddRectFilled(chipPos, chipPos + new Vector2(chipW, lineH), UiTheme.U32(bg), lineH * 0.5f);
            draw.AddRect(chipPos, chipPos + new Vector2(chipW, lineH), UiTheme.U32(border), lineH * 0.5f);
            draw.AddText(chipPos + new Vector2(UiTheme.Px(7f), UiTheme.Px(4f)), UiTheme.U32(fg), label);
            x += chipW + gapX;
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, y + lineH));
        ImGui.Dummy(Vector2.Zero);
    }

    internal string Location(Zone zone) =>
        locations.TryGetValue(zone, out var label) ? label :
            locations[zone] = Zone.WithInstance($"{catalog.WorldName(zone.World)} · {catalog.ZoneName(zone.Territory)}", zone.Instance);

    internal string TargetName(Zone zone, uint id) => HuntRules.IsKillTerritory(zone.Territory)
        ? catalog.NpcName(id) : id == 0 ? "舍弃次数" : catalog.ItemName(id);
}
