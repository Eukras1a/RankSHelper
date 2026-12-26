using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;

namespace RankSHelper;

internal sealed class CounterMonitor(HuntCatalog catalog, CounterSync sync, CounterWindow overlay)
{
    private readonly SpawnPresence presence = new();
    private long nextCheck;
    private uint visibleSpawn, candidate;

    internal static bool Loading => Services.Condition[ConditionFlag.BetweenAreas] || Services.Condition[ConditionFlag.BetweenAreas51];

    // 只向计数服务同步有计数规则的地图。读图或离开时清除位置。
    internal static Zone? Location(Zone zone) =>
        zone.World != 0 && HuntRules.Tracks(zone.Territory) && !Loading ? zone : null;

    internal void OnPresence()
    {
        if (!Loading) presence.Record(Services.CurrentZone, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    // 拆分和舍弃之间可能出现 S 怪，发出操作前直接复查附近目标。
    internal string? DiscardUnavailable(Zone zone) => FindSpawn(zone) != 0
        ? "附近已出现 S 怪，已取消舍弃。" : sync.DiscardUnavailable(zone);

    internal void OnCount(Zone zone, KillCounter.Session run)
    {
        sync.Publish(zone, run);
        RefreshCounter(zone);
    }

    internal void RefreshCounter(Zone zone)
    {
        if (zone == Services.CurrentZone) overlay.RefreshVisibility();
    }

    internal void Update(Zone zone)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        zone = Location(zone) ?? default;
        sync.Field.Visit(zone);
        if (presence.Visit(zone, now)) visibleSpawn = candidate = 0;
        else if (now < nextCheck) return;
        nextCheck = now + 1_000;
        if (zone.World == 0)
        {
            overlay.UpdateAvailability(zone, default);
            return;
        }
        var timing = sync.RefreshTiming(zone);
        overlay.UpdateAvailability(zone, timing);
        var minions = HuntRules.MinionsRequired(zone.Territory) > 0;
        var spawn = minions ? sync.Field.ScanMinions(timing) : FindSpawn(zone);
        if (spawn == 0) { visibleSpawn = candidate = 0; return; }
        sync.Field.LastSeenAt = now;
        if (visibleSpawn == spawn || (!sync.Ready && !sync.HasRun(zone))) return;
        var at = minions || HuntRules.IsCraftTerritory(zone.Territory) ? null : presence.Recent(now);
        // 对象可能比日志先到一帧，等下一次扫描再按普通目击静默结算。
        if (at == null && candidate != spawn) { candidate = spawn; return; }
        if (!sync.ReportSpawn(zone, spawn, at)) return;
        visibleSpawn = spawn;
        presence.Clear();
    }

    private uint FindSpawn(Zone zone)
    {
        if (catalog.ForTerritory(zone.Territory) is not { } hunt) return 0;
        foreach (var obj in Services.Objects)
            if (obj is IBattleNpc npc && npc.NameId == hunt.NpcId && !npc.IsDead) return npc.EntityId;
        return 0;
    }

    internal void Logout()
    {
        presence.Visit(default, 0);
        visibleSpawn = candidate = 0;
        overlay.UpdateAvailability(default, default);
    }
}
