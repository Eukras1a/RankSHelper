using Dalamud.Game.ClientState.Objects.Types;

namespace RankSHelper;

internal sealed class CounterMonitor(HuntCatalog catalog, CounterSync sync, CounterWindow overlay)
{
    private DateTime nextCheck;
    private Zone sightingZone;
    private uint visibleSpawn;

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
        if (catalog.ForTerritory(zone.Territory) is not { } hunt) return;
        foreach (var obj in Services.Objects)
        {
            if (obj is not IBattleNpc npc || npc.NameId != hunt.NpcId || npc.IsDead) continue;
            if (visibleSpawn != npc.EntityId && (sync.Ready || sync.HasRun(zone)) && sync.ReportSpawn(zone, npc.EntityId))
                visibleSpawn = npc.EntityId;
            return;
        }
        visibleSpawn = 0;
    }

    internal void Logout()
    {
        sightingZone = default;
        visibleSpawn = 0;
        overlay.UpdateAvailability(default, default, false);
    }
}
