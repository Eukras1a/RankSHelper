using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;

namespace RankSHelper;

// 进图和图内触发共用 9331。只有在同一服、图、线稳定停留后收到的提示才可用于播报。
internal sealed class SpawnPresence
{
    private const long EntryDelay = 5_000;
    internal const long MaxAge = 60_000;
    private Zone current;
    private long entered, signal;

    internal bool Visit(Zone zone, long now)
    {
        if (current == zone) return false;
        current = zone;
        entered = now;
        signal = 0;
        return true;
    }

    internal void Record(Zone zone, long now)
    {
        // 进图提示也记下原始时间，不能让它的重复日志在读图结束后变成现场触发。
        if (zone.World != 0 && zone == current && (signal == 0 || now - signal > MaxAge)) signal = now;
    }

    internal long? Recent(long now) => signal - entered >= EntryDelay && now - signal is >= 0 and <= MaxAge ? signal : null;
    internal void Clear() => signal = 0;
}

internal sealed class CounterMonitor(HuntCatalog catalog, CounterSync sync, CounterWindow overlay)
{
    private readonly SpawnPresence presence = new();
    private long nextCheck;
    private uint visibleSpawn, candidate;

    private static bool Loading => Services.Condition[ConditionFlag.BetweenAreas] || Services.Condition[ConditionFlag.BetweenAreas51];

    // 只向计数服务同步有计数规则的地图。读图或离开时清除位置。
    internal static Zone? Location(Zone zone) =>
        zone.World != 0 && !HuntRules.Targets(zone.Territory).IsEmpty && !Loading ? zone : null;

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
        ShowCounter(zone);
    }

    internal void ShowCounter(Zone zone)
    {
        if (zone == Services.CurrentZone) overlay.IsOpen = overlay.DrawConditions();
    }

    internal void OnFinished(Zone zone)
    {
        if (zone == Services.CurrentZone && (!NeedsCounter(zone) || !overlay.DrawConditions())) overlay.IsOpen = false;
    }

    private bool NeedsCounter(Zone zone) => sync.HasRun(zone) || HuntRules.DiscardFor(zone.Territory) != null;

    internal void Update(Zone zone)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        zone = Location(zone) ?? default;
        if (presence.Visit(zone, now)) visibleSpawn = candidate = 0;
        else if (now < nextCheck) return;
        nextCheck = now + 1_000;
        if (zone.World == 0)
        {
            overlay.UpdateAvailability(zone, default, false);
            return;
        }
        overlay.UpdateAvailability(zone, sync.RefreshTiming(zone), NeedsCounter(zone));
        var spawn = FindSpawn(zone);
        if (spawn == 0) { visibleSpawn = candidate = 0; return; }
        if (visibleSpawn == spawn || (!sync.Ready && !sync.HasRun(zone))) return;
        var at = presence.Recent(now);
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
        overlay.UpdateAvailability(default, default, false);
    }
}
