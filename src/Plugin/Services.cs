using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Dalamud.Game.Text.SeStringHandling;

namespace RankSHelper;

internal sealed class Services
{
    [PluginService] internal static IDalamudPluginInterface Plugin { get; private set; } = null!;
    [PluginService] internal static IClientState Client { get; private set; } = null!;
    [PluginService] internal static IPlayerState Player { get; private set; } = null!;
    [PluginService] internal static IUnlockState Unlocks { get; private set; } = null!;
    [PluginService] internal static IObjectTable Objects { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider Interop { get; private set; } = null!;
    [PluginService] internal static IDataManager Data { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static IContextMenu ContextMenu { get; private set; } = null!;
    [PluginService] internal static IGameGui GameGui { get; private set; } = null!;
    [PluginService] internal static IAddonLifecycle Addons { get; private set; } = null!;
    [PluginService] internal static ITextureProvider Textures { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    internal static Zone CurrentZone => Client.IsLoggedIn && Player.IsLoaded
        ? new(Player.CurrentWorld.RowId, Client.TerritoryType, Client.Instance) : default;
    internal static void Print(string message) => Chat.Print($"[S怪小助手] {message}");
    internal static string Character
    {
        get
        {
            if (!Client.IsLoggedIn || !Player.IsLoaded || Player.HomeWorld.RowId == 0 || Player.HomeWorld.ValueNullable is not { } home) return "";
            var name = Player.CharacterName;
            var world = home.Name.ExtractText();
            return string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(world) ? "" : $"{name}@{world}";
        }
    }
    internal static SeStringBuilder ChatPrefix() => new SeStringBuilder()
        .AddUiForeground(1).AddText("[").AddUiForeground(35).AddText("S怪小助手").AddUiForegroundOff().AddText("] ");

    internal static void PrintOutcome(string message, ushort color) => Chat.Print(new SeStringBuilder()
        .AddUiForeground($"[S怪小助手] {message}", color).Build());
}
