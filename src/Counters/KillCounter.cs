using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Network;

namespace RankSHelper;

internal sealed class KillCounter : IDisposable
{
    internal sealed class Session
    {
        internal Dictionary<uint, long> Counts { get; } = [];
        internal string Source { get; } = Guid.NewGuid().ToString("N");
        internal long Started { get; private set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        internal long LastUpdate { get; set; }
        internal long? Epoch { get; set; }
        internal List<long> Discards { get; } = [];
        private List<(long At, uint Target)>? kills;
        private int sentKills;
        internal TriggerWindow? Window { get; private set; }
        internal Dictionary<uint, long> PreviousCounts { get; private init; } = [];
        internal long CycleStarted { get; private set; }
        internal int Failures { get; private set; }
        private Dictionary<uint, long>? cycleCounts;
        private long? cycleTotal;
        internal long CycleTotal => cycleTotal ??= CycleCounts().Values.Sum();

        internal void AddCount(uint target, long amount)
        {
            Counts[target] = Counts.GetValueOrDefault(target) + amount;
            cycleCounts = null;
            cycleTotal = null;
        }

        internal void AddKill(uint target, long at)
        {
            (kills ??= []).Add((at, target));
            AddCount(target, 1);
            LastUpdate = at;
        }

        // 熊站计时可能晚于首只击杀到达。跨周期时只把新周期的击杀放进全新的上报来源。
        internal void MarkSent() => sentKills = kills?.Count ?? 0;

        internal Session? KillsSince(long open, long retainedFrom)
        {
            if (Started >= open)
            {
                if (CycleStarted > 0 && CycleStarted < open)
                {
                    PreviousCounts.Clear();
                    CycleStarted = Failures = 0;
                    cycleCounts = null;
                    cycleTotal = null;
                }
                return this;
            }
            if (kills == null || LastUpdate < open) return null;
            Session? current = null;
            // 同周期校时会保留原来源已经上报的击杀，只有未发送的部分需要换来源。
            var first = retainedFrom > 0 && Started >= retainedFrom ? sentKills : 0;
            for (var i = first; i < kills.Count; i++)
            {
                var (at, target) = kills[i];
                if (at < open) continue;
                current ??= new() { Started = at };
                current.AddKill(target, at);
            }
            return current;
        }

        internal void Merge(Session next)
        {
            if (next.kills != null) (kills ??= []).AddRange(next.kills);
            foreach (var (target, count) in next.Counts) AddCount(target, count);
            LastUpdate = next.LastUpdate;
        }

        internal Dictionary<uint, long> CycleCounts()
        {
            if (PreviousCounts.Count == 0) return Counts;
            if (cycleCounts != null) return cycleCounts;
            cycleCounts = new(PreviousCounts);
            foreach (var (target, count) in Counts) cycleCounts[target] = cycleCounts.GetValueOrDefault(target) + count;
            return cycleCounts;
        }

        internal Session NextAttempt() => new()
        {
            PreviousCounts = new(CycleCounts()), CycleStarted = CycleStarted == 0 ? Started : CycleStarted,
            Failures = Failures + 1,
        };

        internal void StartDiscardAttempt(uint target, long ended)
        {
            Started = ended;
            Discards.RemoveAll(at => at <= ended);
            Classify(target, Window);
        }

        internal void Classify(uint target, TriggerWindow? window)
        {
            if (window != null) Window = window;
            var confirmed = Window == null ? 0 : Discards.LongCount(at => at >= Window.Open);
            if (confirmed == 0) Counts.Remove(target);
            else Counts[target] = confirmed;
            cycleCounts = null;
            cycleTotal = null;
        }
    }

    private readonly Configuration config;
    private readonly Hook<PacketDispatcher.Delegates.HandleActorControlPacket>? hook;
    internal Dictionary<Zone, Session> Sessions { get; } = [];
    internal bool Available => hook != null;
    internal event Action<Zone, Session>? CountChanged;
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
            Record(zone, npcId);
        }
        catch (Exception ex)
        {
            Services.Log.Error(ex, "Failed to process a hunt kill");
        }
    }

    internal void Record(Zone zone, uint target)
    {
        if (disposed || !config.CountKills) return;
        if (!Sessions.TryGetValue(zone, out var run)) Sessions[zone] = run = new();
        var at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (HuntRules.IsKillTerritory(zone.Territory)) run.AddKill(target, at);
        else
        {
            run.AddCount(target, 1);
            run.LastUpdate = at;
        }
        CountChanged?.Invoke(zone, run);
    }

    internal void RecordDiscard(Zone zone, long at, TriggerWindow? window)
    {
        if (disposed || !config.CountKills || HuntRules.DiscardFor(zone.Territory) is not { } rule) return;
        if (!Sessions.TryGetValue(zone, out var run)) Sessions[zone] = run = new();
        run.Discards.Add(at);
        run.LastUpdate = Math.Max(run.LastUpdate, at);
        if (window != null && run.Window == window)
        {
            if (at >= window.Open) run.AddCount(rule.Item, 1);
        }
        else run.Classify(rule.Item, window);
        CountChanged?.Invoke(zone, run);
    }

    public void Dispose()
    {
        disposed = true;
        hook?.Dispose();
    }
}
