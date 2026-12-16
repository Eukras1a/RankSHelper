using Dalamud.Configuration;

namespace RankSHelper;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 2;
    public bool CountKills { get; set; } = true;
    public bool EnableDiscard { get; set; } = true;
    public HashSet<uint> DiscardItems { get; set; } = [];
    public bool CounterNoTitle { get; set; } = true;
    public bool CounterNoBackground { get; set; } = true;
    public bool CounterLocked { get; set; }
    public bool CounterCompact { get; set; }
    public List<DiscardObservation> PendingDiscards { get; set; } = [];
    public List<DiscardSighting> PendingSightings { get; set; } = [];
    public bool QueryOnZoneChange { get; set; } = true;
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
