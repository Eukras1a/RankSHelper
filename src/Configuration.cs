using Dalamud.Configuration;

namespace RankSHelper;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;
    public bool CountKills { get; set; } = true;
    public int ExpireMinutes { get; set; } = 45;
    public bool EnableDiscard { get; set; }
    public int Repeats { get; set; } = 1;
    public int LochsItemsPerRound { get; set; } = 1;
    public HashSet<uint> DiscardItems { get; set; } = [];
    public bool QueryOnZoneChange { get; set; } = true;
    public bool ShowPointsOnZoneChange { get; set; } = true;
    internal void Save() => Services.Plugin.SavePluginConfig(this);
}
