using System.Numerics;
using Dalamud.Configuration;
using RankSHelper.Ui;

namespace RankSHelper;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    internal const ushort DefaultSpawnedMessageColor = 59;
    internal const ushort DefaultFailedMessageColor = 518;
    internal const ushort DefaultDetailTextColor = 0;
    internal const ushort DefaultHighlightColor = 71;
    internal const ushort DefaultSpawnedBriefColor = 45;
    internal const ushort DefaultFailedBriefColor = 17;
    internal const ushort DefaultTriggerableColor = 59;
    internal const ushort DefaultUntriggerableColor = 508;

    public int Version { get; set; } = 2;
    public bool AutoDiscard { get; set; } = true;
    public HashSet<uint> DiscardItems { get; set; } = [];
    public bool AutoPet { get; set; } = true;
    public bool CounterNoTitle { get; set; } = true;
    public bool CounterNoBackground { get; set; } = true;
    public bool CounterLocked { get; set; }
    public OverlayAppearance CounterAppearance { get; set; } = new();
    public OverlayAppearance TimerAppearance { get; set; } = new() { Opacity = 97 };
    public bool AutoCopyDetails { get; set; } = true;
    public bool AutoReportFailure { get; set; }
    public ushort SpawnedMessageColor { get; set; } = DefaultSpawnedMessageColor;
    public ushort FailedMessageColor { get; set; } = DefaultFailedMessageColor;
    public ushort DetailTextColor { get; set; } = DefaultDetailTextColor;
    public ushort HighlightColor { get; set; } = DefaultHighlightColor;
    public ushort SpawnedBriefColor { get; set; } = DefaultSpawnedBriefColor;
    public ushort FailedBriefColor { get; set; } = DefaultFailedBriefColor;
    public bool ShowTimerWindow { get; set; }
    public bool ShowTimerOnPresence { get; set; } = true;
    public bool TimerReminderEnabled { get; set; } = true;
    public int TimerReminderSeconds { get; set; } = 10;
    public string TimerReminderChannel { get; set; } = "/e";
    public string TimerReminderText { get; set; } = "<se.1><se.1><se.1>";
    public bool TimerFromChat { get; set; } = true;
    public bool TimerChatTime { get; set; } = true;
    public List<DiscardObservation> PendingDiscards { get; set; } = [];
    public List<LochsDiscard> LochsDiscards { get; set; } = [];
    public List<DiscardSighting> PendingSightings { get; set; } = [];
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

[Serializable]
public sealed class OverlayAppearance
{
    internal const int MaxShadowOffset = 2;
    internal const int MaxShadowBlur = 2;
    private const int DefaultShadowOpacity = 85;
    private const int DefaultShadowOffset = 1;

    public int FontPercent { get; set; } = 100;
    public bool ShadowEnabled { get; set; } = true;
    public uint? ShadowRgb { get; set; }
    public int ShadowOpacity { get; set; } = DefaultShadowOpacity;
    public int ShadowOffsetX { get; set; } = DefaultShadowOffset;
    public int ShadowOffsetY { get; set; } = DefaultShadowOffset;
    public int ShadowBlur { get; set; }
    public uint? PrimaryRgb { get; set; }
    public uint? SecondaryRgb { get; set; }
    public uint? PersonalRgb { get; set; }
    public uint BackgroundRgb { get; set; } = UiTheme.WindowRgb;
    public int Opacity { get; set; }
    public bool ManualSize { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    internal float FontScale => Math.Clamp(FontPercent, 75, 200) / 100f;
    internal float Alpha => Math.Clamp(Opacity, 0, 100) / 100f;
    internal Vector4? Primary => PrimaryRgb is { } rgb ? UiTheme.Hex(rgb) : null;
    internal Vector4? Secondary => SecondaryRgb is { } rgb ? UiTheme.Hex(rgb) : null;
    internal Vector4 CounterPrimary => Primary ?? UiTheme.CounterText;
    internal Vector4 CounterSecondary => Secondary ?? UiTheme.TextSecondary;
    internal Vector4 Personal => PersonalRgb is { } rgb ? UiTheme.Hex(rgb) : UiTheme.Aether;

    internal void ResetShadow()
    {
        ShadowEnabled = true;
        ShadowRgb = null;
        ShadowOpacity = DefaultShadowOpacity;
        ShadowOffsetX = ShadowOffsetY = DefaultShadowOffset;
        ShadowBlur = 0;
    }
}
