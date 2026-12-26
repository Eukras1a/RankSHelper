using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;

namespace RankSHelper;

internal sealed class FieldCounters
{
    internal const int Radius = 10;
    private const uint WeeEa = 423, NarrowRift = 10622;
    private readonly HashSet<uint> nearby = [];
    private long? lastCraft;
    internal Zone Zone { get; private set; }
    internal int Nearby => nearby.Count;
    internal uint Spawn { get; private set; }
    internal long LastSeenAt { get; set; }
    internal HuntTiming Timing { get; private set; }

    internal void Visit(Zone zone)
    {
        if (Zone == zone) return;
        Zone = zone;
        nearby.Clear();
        Spawn = 0;
        LastSeenAt = 0;
        Timing = default;
        lastCraft = null;
    }

    internal uint ScanMinions(HuntTiming timing)
    {
        nearby.Clear();
        Timing = timing;
        Spawn = 0;
        if (Services.Objects.LocalPlayer is not { } self) return 0;
        var origin = self.Position;
        foreach (var obj in Services.Objects)
        {
            if (obj is IBattleNpc { NameId: NarrowRift, IsDead: false } npc) Spawn = npc.EntityId;
            else if (obj is IPlayerCharacter player && player.EntityId is not (0 or 0xE0000000) &&
                Vector3.DistanceSquared(origin, player.Position) <= Radius * Radius &&
                player.CurrentMinion?.RowId == WeeEa)
                nearby.Add(player.EntityId);
        }
        return Spawn;
    }

    internal bool AcceptCraft(Zone zone, uint message, uint item, int quantity, bool? self, bool crafting, long tick)
    {
        if (zone != Zone || !HuntRules.IsCraftTerritory(zone.Territory) || !HuntRules.Targets(zone.Territory).Contains(item) ||
            !(self ?? crafting)) return false;
        if (message is not (1156 or 1157 or 1158 or 1159) || (message is 1157 or 1159 && quantity != 3)) return false;
        if (lastCraft is { } last && tick - last < 500) return false;
        lastCraft = tick;
        return true;
    }
}
