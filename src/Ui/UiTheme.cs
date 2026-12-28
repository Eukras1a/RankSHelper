using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace RankSHelper.Ui;

internal static class UiTheme
{
    // Eorzean Obsidian & Aetheric Gold Palette
    internal const uint WindowRgb = 0x111319;
    internal static readonly Vector4 BgWindow = Hex(WindowRgb, 0.97f);
    internal static readonly Vector4 BgSidebar = Hex(0x0C0E13, 0.98f);
    internal static readonly Vector4 BgHeader = Hex(0x0E1017, 0.98f);
    internal static readonly Vector4 BgCard = Hex(0x181C26, 0.96f);
    internal static readonly Vector4 BgCardHover = Hex(0x1F2533, 0.98f);
    internal static readonly Vector4 BgInput = Hex(0x12151E, 1.00f);
    internal static readonly Vector4 BgInputHover = Hex(0x1B202D, 1.00f);
    internal static readonly Vector4 BgButtonActive = Hex(0x283042);
    internal static readonly Vector4 BgPopup = Hex(0x161A24, 0.99f);

    internal static readonly Vector4 BorderSubtle = Hex(0x262C3B, 1.00f);
    internal static readonly Vector4 BorderAccent = Hex(0xE2B75B, 0.45f);

    internal static readonly Vector4 Gold = Hex(0xE2B75B, 1.00f);
    internal static readonly Vector4 GoldBright = Hex(0xF3CF7A, 1.00f);
    internal static readonly Vector4 GoldSoft = Hex(0xE2B75B, 0.16f);

    internal static readonly Vector4 Aether = Hex(0x4ECDC4, 1.00f);
    internal static readonly Vector4 AetherBright = Hex(0x6CE5DD, 1.00f);
    internal static readonly Vector4 AetherSoft = Hex(0x4ECDC4, 0.15f);

    internal static readonly Vector4 Success = Hex(0x4ADE80, 1.00f);
    internal static readonly Vector4 SuccessSoft = Hex(0x4ADE80, 0.16f);
    internal static readonly Vector4 Warning = Hex(0xF59E0B, 1.00f);
    internal static readonly Vector4 WarningSoft = Hex(0xF59E0B, 0.16f);
    internal static readonly Vector4 Danger = Hex(0xF87171, 1.00f);
    internal static readonly Vector4 DangerSoft = Hex(0xF87171, 0.18f);
    internal static readonly Vector4 DangerHover = Hex(0xDC2626, 0.35f);
    internal static readonly Vector4 DangerActive = Hex(0xB91C1C);

    internal static readonly Vector4 TextPrimary = Hex(0xEEF2F8, 1.00f);
    internal static readonly Vector4 TextWhite = Vector4.One;
    internal static readonly Vector4 CounterText = Hex(0xEEF5F7);
    internal static readonly Vector4 CounterShadow = Hex(0x000000);
    internal static readonly Vector4 TextSecondary = Hex(0x9BA5B8, 1.00f);
    internal static readonly Vector4 TextMuted = Hex(0x667085, 1.00f);

    private static ISharedImmediateTexture? pluginIcon;
    private static bool iconLookedUp;

    internal static float Scale => Math.Max(0.75f, ImGuiHelpers.GlobalScale);
    internal static float Px(float value) => value * Scale;

    internal static Vector4 Hex(uint rgb, float alpha = 1f) => new(
        ((rgb >> 16) & 0xFF) / 255f,
        ((rgb >> 8) & 0xFF) / 255f,
        (rgb & 0xFF) / 255f,
        alpha);

    internal static uint U32(Vector4 color) => ImGui.ColorConvertFloat4ToU32(color);
    internal static uint U32(Vector4 color, float alpha) => ImGui.ColorConvertFloat4ToU32(color with { W = alpha });

    internal static ISharedImmediateTexture? GetPluginIcon()
    {
        if (iconLookedUp) return pluginIcon;
        iconLookedUp = true;
        var dir = Services.Plugin.AssemblyLocation.DirectoryName;
        if (string.IsNullOrEmpty(dir)) return null;
        var path = Path.Combine(dir, "icon.png");
        if (!File.Exists(path)) path = Path.Combine(dir, "images", "icon.png");
        if (File.Exists(path)) pluginIcon = Services.Textures.GetFromFile(path);
        return pluginIcon;
    }

    internal static CompositeDisposable PushTheme(float windowPadding = 0f, float windowBgAlpha = -1f)
    {
        var s = Scale;
        var bg = windowBgAlpha >= 0f ? BgWindow with { W = windowBgAlpha } : BgWindow;
        var styles = new CompositeDisposable();
        styles.Add(ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(windowPadding, windowPadding)));
        styles.Add(ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 10f * s));
        styles.Add(ImGuiStyleVar.WindowBorderSize, 1f);
        styles.Add(ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, 8f * s));
        styles.Add(ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, 6f * s));
        styles.Add(ImRaii.PushStyle(ImGuiStyleVar.PopupRounding, 8f * s));
        styles.Add(ImRaii.PushStyle(ImGuiStyleVar.GrabRounding, 6f * s));
        styles.Add(ImRaii.PushStyle(ImGuiStyleVar.ScrollbarRounding, 6f * s));
        styles.Add(ImRaii.PushStyle(ImGuiStyleVar.ScrollbarSize, 8f * s));
        styles.Add(ImRaii.PushStyle(ImGuiStyleVar.FramePadding, new Vector2(10f * s, 6f * s)));
        styles.Add(ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, new Vector2(8f * s, 7f * s)));
        styles.Add(ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 1f));
        styles.Add(ImRaii.PushStyle(ImGuiStyleVar.PopupBorderSize, 1f));

        styles.Add(ImRaii.PushColor(ImGuiCol.WindowBg, bg));
        styles.Add(ImRaii.PushColor(ImGuiCol.ChildBg, Vector4.Zero));
        styles.Add(ImRaii.PushColor(ImGuiCol.PopupBg, BgPopup));
        styles.Add(ImRaii.PushColor(ImGuiCol.Border, BorderSubtle));
        styles.Add(ImRaii.PushColor(ImGuiCol.Text, TextPrimary));
        styles.Add(ImRaii.PushColor(ImGuiCol.TextDisabled, TextMuted));
        styles.Add(ImRaii.PushColor(ImGuiCol.FrameBg, BgInput));
        styles.Add(ImRaii.PushColor(ImGuiCol.FrameBgHovered, BgInputHover));
        styles.Add(ImRaii.PushColor(ImGuiCol.FrameBgActive, BgCardHover));
        styles.Add(ImRaii.PushColor(ImGuiCol.Button, BgCard));
        styles.Add(ImRaii.PushColor(ImGuiCol.ButtonHovered, BgCardHover));
        styles.Add(ImRaii.PushColor(ImGuiCol.ButtonActive, BgButtonActive));
        styles.Add(ImRaii.PushColor(ImGuiCol.Header, GoldSoft));
        styles.Add(ImRaii.PushColor(ImGuiCol.HeaderHovered, Hex(0xE2B75B, 0.24f)));
        styles.Add(ImRaii.PushColor(ImGuiCol.HeaderActive, Hex(0xE2B75B, 0.32f)));
        styles.Add(ImRaii.PushColor(ImGuiCol.CheckMark, Gold));
        styles.Add(ImRaii.PushColor(ImGuiCol.SliderGrab, Gold));
        styles.Add(ImRaii.PushColor(ImGuiCol.SliderGrabActive, GoldBright));
        styles.Add(ImRaii.PushColor(ImGuiCol.Separator, BorderSubtle));
        styles.Add(ImRaii.PushColor(ImGuiCol.ScrollbarBg, Vector4.Zero));
        styles.Add(ImRaii.PushColor(ImGuiCol.ScrollbarGrab, Hex(0x363F54, 0.7f)));
        styles.Add(ImRaii.PushColor(ImGuiCol.ScrollbarGrabHovered, Hex(0x4E5B78, 0.9f)));
        styles.Add(ImRaii.PushColor(ImGuiCol.ScrollbarGrabActive, Gold));
        styles.Add(ImRaii.PushColor(ImGuiCol.ResizeGrip, Hex(0xE2B75B, 0.25f)));
        styles.Add(ImRaii.PushColor(ImGuiCol.ResizeGripHovered, Hex(0xE2B75B, 0.6f)));
        styles.Add(ImRaii.PushColor(ImGuiCol.ResizeGripActive, Gold));
        return styles;
    }

    internal sealed class CompositeDisposable : IDisposable
    {
        private readonly List<IDisposable> items = new(36);
        internal void Add(IDisposable item) => items.Add(item);
        public void Dispose()
        {
            for (var i = items.Count - 1; i >= 0; i--) items[i].Dispose();
        }
    }
}

internal static class UiStyleExtensions
{
    internal static void Add(this UiTheme.CompositeDisposable list, ImGuiStyleVar var, float value) =>
        list.Add(ImRaii.PushStyle(var, value));
}
