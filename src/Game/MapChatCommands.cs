using System.Text;
using Dalamud.Game.Command;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.Shell;

namespace RankSHelper;

internal sealed unsafe class MapChatCommands : IDisposable
{
    private const string Prefix = "/s";
    private readonly List<string> registered = [];
    private readonly CommandInfo command;
    private readonly Hook<ShellCommandModule.Delegates.ExecuteCommandInner>? hook;

    internal MapChatCommands(Action showPoints, Action searchPopulation, Action toggleTimer)
    {
        var queries = new Dictionary<string, (string Description, Action Run)>(StringComparer.OrdinalIgnoreCase)
        {
            ["map"] = ("向熊站查询当前地图的 S 怪候选点位", showPoints),
            ["user"] = ("查询当前地图人数", searchPopulation),
            ["et"] = ("显示或隐藏开怪计时悬浮窗", toggleTimer),
        };

        // 卫月按第一个空格分发命令，帮助列表则用注册名自动生成「命令 → 描述」。
        command = new((_, args) =>
        {
            if (queries.TryGetValue(args.Trim(), out var query))
            {
                query.Run();
                return;
            }
            foreach (var (argument, entry) in queries)
                Services.Print($"{Prefix} {argument} → {entry.Description}");
        }) { ShowInHelp = false };

        var names = string.Join("、", queries.Keys.Select(key => $"{Prefix} {key}"));
        var address = ShellCommandModule.Addresses.ExecuteCommandInner.Value;
        if (address == 0)
        {
            Services.Print($"当前游戏版本无法启用 {names}。");
            return;
        }
        if (!Services.Commands.AddHandler(Prefix, command))
        {
            Services.Print($"/s 已被其他插件注册，无法启用 {names}。");
            return;
        }
        registered.Add(Prefix);
        try
        {
            hook = Services.Interop.HookFromAddress<ShellCommandModule.Delegates.ExecuteCommandInner>(address, ExecuteCommand);
            hook.Enable();
            foreach (var (argument, entry) in queries)
            {
                var name = $"{Prefix} {argument}";
                var info = new CommandInfo((_, _) => entry.Run()) { HelpMessage = entry.Description };
                if (Services.Commands.AddHandler(name, info)) registered.Add(name);
            }
        }
        catch (Exception ex)
        {
            Dispose();
            Services.Log.Error(ex, "Failed to enable /s commands");
            Services.Print($"无法启用 {names}。");
        }
    }

    private void ExecuteCommand(ShellCommandModule* shell, Utf8String* message, UIModule* ui)
    {
        // /s 是游戏的说话频道，原生命令先于卫月命令处理。
        if (message != null && MapArgument(message->AsSpan()) is { } argument)
            Services.Commands.DispatchCommand(Prefix, argument, command);
        else
            hook!.OriginalDisposeSafe(shell, message, ui);
    }

    private static string? MapArgument(ReadOnlySpan<byte> text)
    {
        if (text.Length < 5 || !Ascii.EqualsIgnoreCase(text[..2], "/s"u8) || text[2] is not ((byte)' ' or (byte)'\t'))
            return null;
        var argument = text[3..].Trim(" \t"u8);
        if (Ascii.EqualsIgnoreCase(argument, "et"u8)) return "et";
        if (Ascii.EqualsIgnoreCase(argument, "map"u8)) return "map";
        return Ascii.EqualsIgnoreCase(argument, "user"u8) ? "user" : null;
    }

    public void Dispose()
    {
        if (registered.Count == 0) return;
        hook?.Dispose();
        foreach (var name in registered) Services.Commands.RemoveHandler(name);
        registered.Clear();
    }
}
