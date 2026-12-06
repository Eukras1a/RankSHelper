using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Network;

namespace RankSSpawnHelperLocal;

internal sealed class KillCounter : IDisposable
{
    internal sealed class Session
    {
        internal readonly Dictionary<uint, int> Counts = [];
        internal DateTime LastKill { get; set; }
    }

    private readonly Configuration config;
    private readonly Hook<PacketDispatcher.Delegates.HandleActorControlPacket>? hook;
    internal Dictionary<Zone, Session> Sessions { get; } = [];
    internal bool Available => hook != null;
    internal event Action? CountChanged;
    private bool disposed;

    internal KillCounter(Configuration config)
    {
        this.config = config;
        var address = PacketDispatcher.Addresses.HandleActorControlPacket.Value;
        if (address == 0) return;
        try
        {
            hook = Services.Interop.HookFromAddress<PacketDispatcher.Delegates.HandleActorControlPacket>(address, OnActorControl);
            hook.Enable();
        }
        catch (Exception ex)
        {
            hook?.Dispose();
            hook = null;
            Services.Log.Error(ex, "The kill event is unavailable for this game version");
        }
    }

    private void OnActorControl(uint entityId, uint category, uint arg1, uint killerId, uint arg3,
        uint arg4, uint arg5, uint arg6, uint arg7, uint arg8, GameObjectId targetId, bool isRecorded)
    {
        hook!.Original(entityId, category, arg1, killerId, arg3, arg4, arg5, arg6, arg7, arg8, targetId, isRecorded);
        if (category != 6 || !config.CountKills) return;
        if (Services.Framework.IsInFrameworkUpdateThread) RecordKill(entityId, killerId);
        else _ = Services.Framework.RunOnFrameworkThread(() => RecordKill(entityId, killerId));
    }

    private void RecordKill(uint entityId, uint killerId)
    {
        if (disposed || !Services.Client.IsLoggedIn) return;
        try
        {
            if (Services.Objects.LocalPlayer is not { } player ||
                Services.Objects.SearchById(killerId) is not { } killer ||
                Services.Objects.SearchById(entityId) is not IBattleNpc victim) return;

            var zone = Services.CurrentZone;
            var npcId = victim.NameId;
            if (zone.World == 0 || !HuntRules.CountsKill(zone.Territory, npcId, player.EntityId, killer.EntityId, killer.OwnerId)) return;
            if (!Sessions.TryGetValue(zone, out var run)) Sessions[zone] = run = new();
            run.Counts[npcId] = run.Counts.GetValueOrDefault(npcId) + 1;
            run.LastKill = DateTime.UtcNow;
            CountChanged?.Invoke();
        }
        catch (Exception ex)
        {
            Services.Log.Error(ex, "Failed to process a hunt kill");
        }
    }

    internal void Expire(DateTime utcNow)
    {
        var cutoff = utcNow.AddMinutes(-Math.Clamp(config.ExpireMinutes, 1, 1440));
        foreach (var entry in Sessions.Where(x => x.Value.LastKill < cutoff).ToArray())
            Sessions.Remove(entry.Key);
    }

    public void Dispose()
    {
        disposed = true;
        hook?.Dispose();
    }
}
