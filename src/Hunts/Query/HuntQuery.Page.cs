using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed partial class HuntQuery
{
    private uint worldsFor;
    private GameWorld[] worlds = [];
    private bool allWorlds;

    internal void Draw()
    {
        UiWidgets.SectionHeader("熊站刷新查询", "按刷新时间、天气和时段估算可触发时间，结果使用本地时间", FontAwesomeIcon.SearchLocation);

        UiWidgets.BeginCard("query_auto", accentLeft: UiTheme.Aether);
        var auto = config.QueryOnZoneChange;
        if (UiWidgets.ToggleSwitch("##qry_auto", "进图时自动查询并在聊天栏提示", ref auto, "进入 S 怪所在地图时自动查询当前分线的触发状态"))
        {
            config.QueryOnZoneChange = auto;
            config.Save();
        }
        DrawEntryOptions();
        ImGui.Spacing();
        var fishEyes = config.QueryFishEyes;
        if (UiWidgets.ToggleSwitch("##qry_fish_eyes", "审判鳐时段外按使用鱼眼估算", ref fishEyes, "仅影响查询提示，不会使用技能或修改 Extra 设置"))
        {
            config.QueryFishEyes = fishEyes;
            config.Save();
        }
        UiWidgets.EndCard();
        ImGui.Spacing();

        if (!Services.Client.IsLoggedIn || catalog.Hunts.Length == 0)
        {
            UiWidgets.BeginCard("query_login_hint", accentLeft: UiTheme.TextMuted);
            ImGui.TextColored(UiTheme.TextSecondary, "登录角色后可查询支持的 S 怪刷新状态与点位。");
            UiWidgets.EndCard();
            return;
        }
        var zone = Services.CurrentZone;
        if (worldsFor != zone.World)
        {
            worldsFor = zone.World;
            worlds = catalog.RelatedWorlds(worldsFor);
            if (!worlds.Any(w => w.Id == selectedWorld)) selectedWorld = zone.World;
        }
        if (worlds.Length == 0)
        {
            UiWidgets.BeginCard("query_worlds_wait", accentLeft: UiTheme.Warning);
            ImGui.TextColored(UiTheme.TextSecondary, "当前区服信息尚未加载，请稍候。");
            UiWidgets.EndCard();
            return;
        }

        UiWidgets.BeginCard("query_controls", accentLeft: UiTheme.Gold);
        var availW = UiWidgets.AvailWidth;
        var labelW = UiTheme.Px(74f);
        var comboW = Math.Max(120f, availW - labelW);

        DrawLabeledCombo("目标 S 怪", labelW, comboW, catalog.Hunts[selectedHunt].Name, () =>
        {
            for (var i = 0; i < catalog.Hunts.Length; i++)
            {
                var hunt = catalog.Hunts[i];
                if (ImGui.Selectable($"{hunt.Name} · {catalog.ZoneName(hunt.Territory)}##{hunt.NpcId}", i == selectedHunt))
                    selectedHunt = i;
            }
        });

        DrawLabeledCombo("目标服务器", labelW, comboW, allWorlds ? "当前大区全部服务器" : catalog.WorldName(selectedWorld), () =>
        {
            if (ImGui.Selectable("当前大区全部服务器", allWorlds)) allWorlds = true;
            foreach (var world in worlds)
                if (ImGui.Selectable(world.Name, !allWorlds && selectedWorld == world.Id))
                { selectedWorld = world.Id; allWorlds = false; }
        });

        DrawLabeledCombo("分线范围", labelW, comboW, selectedInstance == 0 ? "默认" : $"{selectedInstance} 线", () =>
        {
            if (ImGui.Selectable("默认", selectedInstance == 0)) selectedInstance = 0;
            for (var line = 1; line <= 9; line++)
                if (ImGui.Selectable($"{line} 线", selectedInstance == line)) selectedInstance = line;
        });

        ImGui.Spacing();
        if (UiWidgets.ActionButton(
                "##qry_status_btn",
                "查询触发状态",
                FontAwesomeIcon.Clock,
                ButtonVariant.Primary,
                disabled: statusTask != null))
        {
            StartStatus(new(catalog.Hunts[selectedHunt], (uint)selectedInstance),
                allWorlds ? worlds.Select(w => w.Name).ToArray() : [catalog.WorldName(selectedWorld)]);
        }
        ImGui.SameLine();
        if (UiWidgets.ActionButton(
                "##qry_points_btn",
                "查询候选点位",
                FontAwesomeIcon.MapMarkedAlt,
                ButtonVariant.Secondary,
                disabled: pointsTask != null || allWorlds))
        {
            StartPoints(new(catalog.Hunts[selectedHunt], (uint)selectedInstance), catalog.WorldName(selectedWorld));
        }

        RefreshVisibleResults();
        if (statusTask != null || pointsTask != null)
        {
            ImGui.SameLine();
            UiWidgets.Badge("查询熊站中…", UiTheme.Aether, UiTheme.AetherSoft, FontAwesomeIcon.Sync);
        }
        if (message.Length > 0)
        {
            ImGui.Spacing();
            UiWidgets.Badge(message, UiTheme.Danger, UiTheme.DangerSoft, FontAwesomeIcon.ExclamationCircle);
        }
        UiWidgets.EndCard();

        if (requested == null || results.Length == 0) return;

        ImGui.Spacing();
        var headerTitle = Zone.WithInstance(requested.Hunt.Name, requested.Instance);
        ImGui.TextColored(UiTheme.GoldBright, headerTitle);
        ImGui.SameLine();
        UiWidgets.Badge($"{results.Length} 个服务器", UiTheme.TextSecondary, UiTheme.BgCardHover);
        ImGui.Spacing();

        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        foreach (var row in results)
        {
            var outlook = row.Status?.Outlook(requested.Hunt.NpcId, nowMs, conditions);
            var accent = row.Status switch
            {
                null => UiTheme.Danger,
                { Seen: > 0 } => UiTheme.Success,
                { Window: { } window } when nowMs < window.Open => UiTheme.TextSecondary,
                _ when outlook is { CanAttempt: true } => UiTheme.Aether,
                _ => UiTheme.Warning,
            };

            UiWidgets.BeginCard($"qry_res_{row.World}", accentLeft: accent, padding: 12f);
            var rowPos = ImGui.GetCursorScreenPos();
            var rowW = UiWidgets.AvailWidth;

            ImGui.TextColored(UiTheme.TextPrimary, row.World);
            if (row.Status is { } status && outlook is { } view)
            {
                var btnW = UiTheme.Px(92f);
                var btnH = UiTheme.Px(24f);
                ImGui.SetCursorScreenPos(new Vector2(rowPos.X + rowW - btnW, rowPos.Y - UiTheme.Px(2f)));
                if (UiWidgets.ActionButton($"##pts_{row.World}", "查看点位", FontAwesomeIcon.MapPin, ButtonVariant.Secondary, new Vector2(btnW, btnH), disabled: pointsTask != null))
                    StartPoints(requested, row.World);

                ImGui.SetCursorScreenPos(new Vector2(rowPos.X, rowPos.Y + Math.Max(ImGui.GetFontSize() + UiTheme.Px(8f), btnH + UiTheme.Px(6f))));
                if (status.Seen > 0 || status.Window == null)
                    ImGui.TextColored(accent, view.Phase);
                else
                    UiWidgets.WindowTimeline(nowMs, status.Window, view.Phase, accent);
                if (view.Forecast is { } next)
                {
                    ImGui.Spacing();
                    ImGui.TextColored(next.Unknown ? UiTheme.Warning : UiTheme.Aether, next.Label);
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip(next.Requirement);
                }
            }
            else
            {
                ImGui.TextColored(UiTheme.Danger, row.Error ?? "查询失败");
            }
            UiWidgets.EndCard();
            ImGui.Dummy(new Vector2(0f, UiTheme.Px(4f)));
        }
    }

    private void DrawEntryOptions()
    {
        if (!config.QueryOnZoneChange) return;
        ImGui.Spacing();
        var colors = new ChatColorRow("进图配色");
        var available = colors.Pick("可触发", config.TriggerableColor, Configuration.DefaultTriggerableColor);
        var unavailable = colors.Pick("不可触发", config.UntriggerableColor, Configuration.DefaultUntriggerableColor);
        if (available != config.TriggerableColor || unavailable != config.UntriggerableColor)
        {
            config.TriggerableColor = available;
            config.UntriggerableColor = unavailable;
            config.Save();
        }

        ImGui.Spacing();
        var autoPoints = config.ShowPointsOnZoneChange;
        if (UiWidgets.ToggleSwitch("##qry_autopoints", "可触发时自动弹出候选点位地图", ref autoPoints, "仅限需要点位且满足当前时间与天气条件的地图"))
        {
            config.ShowPointsOnZoneChange = autoPoints;
            config.Save();
        }
    }

    private static void DrawLabeledCombo(string label, float labelW, float comboW, string preview, Action items)
    {
        var rowPos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var textY = rowPos.Y + (ImGui.GetFrameHeight() - ImGui.GetFontSize()) * 0.5f;
        draw.AddText(new Vector2(rowPos.X, textY), UiTheme.U32(UiTheme.TextSecondary), label);
        ImGui.SetCursorScreenPos(new Vector2(rowPos.X + labelW, rowPos.Y));
        ImGui.SetNextItemWidth(comboW);
        if (ImGui.BeginCombo($"##combo_{label}", preview))
        {
            items();
            ImGui.EndCombo();
        }
    }
}
