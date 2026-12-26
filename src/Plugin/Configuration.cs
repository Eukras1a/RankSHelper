using Dalamud.Configuration;

namespace RankSHelper;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    internal const ushort DefaultSpawnedMessageColor = 59;
    internal const ushort DefaultFailedMessageColor = 518;
    internal const ushort DefaultHighlightColor = 71;
    internal const ushort DefaultTriggerableColor = 59;
    internal const ushort DefaultUntriggerableColor = 508;

    public int Version { get; set; } = 2;
    public bool EnableDiscard { get; set; } = true;
    public HashSet<uint> DiscardItems { get; set; } = [];
    public bool CounterNoTitle { get; set; } = true;
    public bool CounterNoBackground { get; set; } = true;
    public bool CounterLocked { get; set; }
    public bool CounterCompact { get; set; }
    public bool AutoCopyDetails { get; set; } = true;
    public ushort SpawnedMessageColor { get; set; } = DefaultSpawnedMessageColor;
    public ushort FailedMessageColor { get; set; } = DefaultFailedMessageColor;
    public ushort HighlightColor { get; set; } = DefaultHighlightColor;
    public bool ShowTimerWindow { get; set; }
    public bool ShowTimerOnPresence { get; set; } = true;
    public bool TimerReminderEnabled { get; set; } = true;
    public int TimerReminderSeconds { get; set; } = 10;
    public string TimerReminderChannel { get; set; } = "/e";
    public string TimerReminderText { get; set; } = "<se.1><se.1><se.1>";
    public bool TimerFromChat { get; set; } = true;
    public bool TimerChatTime { get; set; } = true;
    public List<DiscardObservation> PendingDiscards { get; set; } = [];
    public List<DiscardSighting> PendingSightings { get; set; } = [];
    public bool QueryOnZoneChange { get; set; } = true;
    public ushort TriggerableColor { get; set; } = DefaultTriggerableColor;
    public ushort UntriggerableColor { get; set; } = DefaultUntriggerableColor;
    public bool ShowPointsOnZoneChange { get; set; } = true;
    public bool QueryFishEyes { get; set; }
    private bool dirty;
    private DateTime nextSave;

    internal void MarkDirty() => dirty = true;

    internal void FlushChanges(bool force = false)
    {
        if (dirty && (force || DateTime.UtcNow >= nextSave)) Save();
    }

    internal void Save()
    {
        Services.Plugin.SavePluginConfig(this);
        dirty = false;
        nextSave = DateTime.UtcNow.AddSeconds(1);
    }
}
