using Dalamud.Game.ClientState.Objects.Types;

namespace RankSHelper;

internal sealed class CounterMonitor(HuntCatalog catalog, CounterSync sync, CounterWindow overlay)
{
    private readonly SpawnPresence presence = new();
    private long nextCheck, entrySignal;
    private uint visibleSpawn, candidate;
    internal Func<bool> ExtraBusy { private get; init; } = static () => true;

    internal static bool Loading => PlayerActivity.Loading;

    // 只向计数服务同步有计数规则的地图。读图或离开时清除位置。
    internal static Zone? Location(Zone zone) =>
        zone.World != 0 && HuntRules.Tracks(zone.Territory) && !Loading ? zone : null;

    internal void OnPresence()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var zone = Services.CurrentZone;
        if (Loading || zone != sync.Field.Zone) entrySignal = now;
        else presence.Record(zone, now);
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

    internal (bool Ready, string? Text) EntryFailure(Zone zone, long entered, HuntStatus status)
    {
        if (!HuntRules.CanReportFailure(zone.Territory) || status.Seen > 0 ||
            status.Window is not { Open: > 0 } current || current.Open > entered) return (true, null);
        if (!sync.CanSync(zone)) return (false, null);
        if (sync.LastFailure(zone, entered, current, status.DeathAt) is not { } last ||
            sync.Field.Zone == zone && sync.Field.LastSeenAt >= current.Open || FindSpawn(zone) != 0)
            return (true, null);
        return (true, CycleFailure.FormatLast(zone, last, catalog.WorldName(zone.World), catalog.ZoneName(zone.Territory)));
    }

    internal void Update(Zone zone)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var location = Location(zone) ?? default;
        var moved = presence.Visit(location, now);
        // 进图气息可能早于首帧，保留原始时间，仅用于阻止自动点寄。
        if (entrySignal > 0 && !Loading && zone.World != 0 && zone.Territory != 0)
        {
            if (moved && now - entrySignal <= SpawnPresence.MaxAge) presence.Record(location, entrySignal);
            entrySignal = 0;
        }
        zone = location;
        sync.Field.Visit(zone);
        if (moved)
        {
            visibleSpawn = candidate = 0;
            sync.CancelAutoFailure();
        }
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
        if (spawn == 0)
        {
            visibleSpawn = candidate = 0;
            sync.UpdateAutoFailure(zone, timing, now, presence.LastSignal, ExtraBusy);
            return;
        }
        sync.CancelAutoFailure();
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
        entrySignal = 0;
        presence.Visit(default, 0);
        visibleSpawn = candidate = 0;
        overlay.UpdateAvailability(default, default);
    }
}
