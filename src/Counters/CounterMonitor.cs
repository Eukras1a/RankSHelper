using Dalamud.Game.ClientState.Objects.Types;

namespace RankSHelper;

internal sealed class CounterMonitor(HuntCatalog catalog, CounterSync sync, CounterWindow overlay)
{
    private DateTime nextCheck;
    private Zone sightingZone;
    private uint visibleSpawn;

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
        var now = DateTime.UtcNow;
        var moved = sightingZone != zone;
        if (!Services.Client.IsLoggedIn || (!moved && now < nextCheck)) return;
        nextCheck = now.AddSeconds(1);
        if (moved)
        {
            visibleSpawn = 0;
            sightingZone = zone;
        }
        if (zone.World == 0 || HuntRules.Targets(zone.Territory).IsEmpty)
        {
            overlay.UpdateAvailability(zone, default, false);
            return;
        }
        overlay.UpdateAvailability(zone, sync.RefreshTiming(zone), NeedsCounter(zone));
        var spawn = FindSpawn(zone);
        if (spawn == 0) visibleSpawn = 0;
        else if (visibleSpawn != spawn && (sync.Ready || sync.HasRun(zone)) && sync.ReportSpawn(zone, spawn))
            visibleSpawn = spawn;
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
        sightingZone = default;
        visibleSpawn = 0;
        overlay.UpdateAvailability(default, default, false);
    }
}
