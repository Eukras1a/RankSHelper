namespace RankSHelper;

internal enum CounterConnectionState { WaitingForLogin, Connecting, Connected, Disconnected, Outdated }

internal sealed partial class CounterSync(Configuration config, KillCounter local, Uri endpoint, string token, HuntQuery query, CounterMessages messages) : IDisposable
{
    private sealed record PendingFinish(long Epoch, KillCounter.Session? Submitted, long At, bool Automatic = false, bool Offline = false);
    private readonly Dictionary<Zone, RoundBoundary> boundaries = [];
    private readonly Dictionary<Zone, long> localAttemptEnds = [];
    private readonly Dictionary<Zone, (uint Id, long At)> recentSpawns = [];
    private readonly Dictionary<Zone, KillCounter.Session> queuedCounts = [];
    private readonly Dictionary<Zone, PendingFinish> pending = [];
    private readonly Dictionary<Zone, Queue<PendingFinish>> offlineFailures = [];
    private readonly HashSet<Zone> sentFinishes = [];
    private readonly HashSet<string> sentDiscards = [], locallyCounted = [];
    private readonly HashSet<string> stagedDiscards = [];
    private readonly HashSet<string> sentSightings = [];
    private string character = "";
    internal string ConnectedCharacter => character;
    private ulong contentId;
    private bool outboxChanged = true, hasDiscards, hasSightings;
    private bool supportsPendingWindow, supportsDiscardFailure, supportsMinionFailure, supportsSilentSightings;
    private bool supportsScopedDetails, supportsEarlyActions, supportsUntimedDiscards;
    private Zone? sentLocation;
    private DateTime nextIdentityCheck, nextCleanup, nextOutbox, publishAt;
    private (Zone Zone, TriggerWindow? Window) announcedWindow;
    internal FieldCounters Field { get; } = new();
    internal Dictionary<Zone, CounterRound> Active { get; } = [];
    private CounterRound[]? sortedActive;
    internal CounterRound[] SortedActive => sortedActive ??= Active.Values.OrderBy(r => r.Zone.Territory).ThenBy(r => r.Zone.Instance).ToArray();
    private CounterSocket? socket;
    private uint world;
    private DateTime retryAt;
    private int retrySeconds = 5;
    private DateTime nextFailureReport;
    internal CounterConnectionState ConnectionState { get; private set; } = CounterConnectionState.WaitingForLogin;
    internal bool Ready => ConnectionState == CounterConnectionState.Connected;
    internal bool SupportsCycleFailures { get; private set; }
    internal bool TrackerAttempts { get; private set; }
    internal bool SilverFailuresReady { get; private set; }
    internal CycleFailure[] CycleFailures { get; private set; } = [];
    internal bool SupportsCraftCounts { get; private set; }
    internal bool CanSync(Zone zone) => Ready && zone.World == world &&
        (SupportsCraftCounts || !HuntRules.IsCraftTerritory(zone.Territory));
    internal event Action<Zone>? CounterUpdated;
    internal event Action<Zone>? RoundFinished;

    internal void Update(Zone zone)
    {
        var now = DateTime.UtcNow;
        if (now >= nextCleanup)
        {
            PruneDiscards(new DateTimeOffset(now.AddDays(-7)).ToUnixTimeMilliseconds());
            nextCleanup = now.AddHours(1);
        }
        config.FlushChanges();
        if (zone.World == 0)
        {
            UpdateLocation(null);
            return;
        }
        if (!LoadCharacter(zone.World, now)) return;
        if (world != zone.World)
        {
            ResetView();
            world = zone.World;
        }
        if (socket != null)
            while (socket.Incoming.TryDequeue(out var reply)) Receive(reply);
        RefreshCountWindows(now);
        var currentLocation = CounterMonitor.Location(zone);
        UpdateLocation(currentLocation);
        if (outboxChanged)
        {
            hasDiscards = config.PendingDiscards.Exists(e => e.Player == character);
            hasSightings = config.PendingSightings.Exists(e => e.Player == character);
            outboxChanged = false;
        }
        if (socket == null && now >= retryAt)
        {
            socket = new(endpoint, token, world, character, currentLocation);
            sentLocation = currentLocation;
            ConnectionState = CounterConnectionState.Connecting;
        }
        if (Ready && queuedCounts.Count != 0 && now >= publishAt) FlushCounts();
        if (now >= nextOutbox)
        {
            nextOutbox = now.AddMilliseconds(500);
            if (hasDiscards) FlushDiscards();
            if (Ready)
            {
                if (offlineFailures.Count != 0)
                    foreach (var location in offlineFailures.Keys.Where(z => z.World == world).ToArray()) ResumeOfflineFailures(location);
                foreach (var (location, finish) in pending)
                    if (location.World == world && !sentFinishes.Contains(location)) SendFinish(location, finish);
                if (hasSightings) FlushSightings();
            }
        }
        if (socket == null || !socket.Completion.IsCompleted) return;
        Services.Log.Debug("计数服务连接中断 {Reason}", socket.Completion.GetAwaiter().GetResult());
        Disconnect(CounterConnectionState.Disconnected);
        retryAt = now.AddSeconds(retrySeconds * (0.8 + 0.2 * Random.Shared.NextDouble()));
        retrySeconds = Math.Min(60, retrySeconds * 2);
    }

    private void UpdateLocation(Zone? location)
    {
        if (!Ready || !supportsScopedDetails || sentLocation == location) return;
        socket!.Send(new { type = "Location", zone = location });
        sentLocation = location;
    }

    private bool LoadCharacter(uint currentWorld, DateTime now)
    {
        var playerId = Services.Player.ContentId;
        if (playerId != 0 && playerId == contentId && world == currentWorld && now < nextIdentityCheck) return true;
        var player = playerId == 0 ? "" : Services.Character;
        if (player.Length == 0)
        {
            if (socket != null) Disconnect(CounterConnectionState.WaitingForLogin, drain: true);
            nextIdentityCheck = DateTime.MinValue;
            return false;
        }
        if (character.Length != 0 && (character != player || contentId != playerId))
        {
            Logout();
            local.Sessions.Clear();
        }
        if (character != player) outboxChanged = true;
        character = player;
        contentId = playerId;
        nextIdentityCheck = now.AddSeconds(1);
        return true;
    }

    private void Disconnect(CounterConnectionState state, bool drain = false)
    {
        CancelAutoFailure();
        if (drain && Ready && socket != null)
        {
            FlushCounts();
            socket.CloseAfterSending();
        }
        else socket?.Dispose();
        socket = null;
        queuedCounts.Clear();
        // 断线前仍在等计时或回执的点寄，换连接后只能补结算。
        foreach (var (zone, finish) in pending.ToArray())
            pending[zone] = finish with { Offline = true };
        sentFinishes.Clear();
        sentDiscards.Clear();
        stagedDiscards.Clear();
        supportsPendingWindow = supportsDiscardFailure = supportsMinionFailure = supportsMinionCall = supportsSilentSightings = false;
        supportsScopedDetails = supportsEarlyActions = supportsUntimedDiscards = false;
        supportsKillWindows = supportsGatherWindows = false;
        SupportsCycleFailures = SilverFailuresReady = TrackerAttempts = false;
        CycleFailures = [];
        SupportsCraftCounts = false;
        sentCountWindows.Clear();
        sentLocation = null;
        sentSightings.Clear();
        announcedWindow = default;
        ConnectionState = state;
    }

    private void ResetView()
    {
        Disconnect(CounterConnectionState.WaitingForLogin, drain: true);
        boundaries.Clear();
        checkingCounts.Clear();
        nextCountCheck = DateTime.MinValue;
        Active.Clear();
        sortedActive = null;
        retrySeconds = 5;
        retryAt = DateTime.MinValue;
    }

    internal void Logout()
    {
        Field.Visit(default);
        ResetView();
        localAttemptEnds.Clear();
        reportedAttempts.Clear();
        pending.Clear();
        offlineFailures.Clear();
        locallyCounted.Clear();
        recentSpawns.Clear();
        countWindows.Clear();
        outboxChanged = true;
        character = "";
        contentId = 0;
        nextFailureReport = DateTime.MinValue;
        world = 0;
        config.FlushChanges(force: true);
    }

    public void Dispose()
    {
        Disconnect(CounterConnectionState.Disconnected, drain: true);
        config.FlushChanges(force: true);
    }
}
