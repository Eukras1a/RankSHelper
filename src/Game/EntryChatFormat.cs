using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace RankSHelper;

// 部队频道的游戏模板会在空发送者前后加上「[部队]<>」。保留消息的频道和时间戳，
// 仅在聊天栏排版时，对本插件发出的进图消息使用不带发送者的正文模板。
internal sealed unsafe class EntryChatFormat : IDisposable
{
    private Hook<RaptureLogModule.Delegates.FormatLogMessage>? hook;
    private bool attempted;
    // 各聊天标签页会分别排版，切换标签页还可能重排。同一条消息不能在第一次匹配时移除。
    private readonly byte[]?[] entries = new byte[32][];
    private int next;

    internal bool Enable()
    {
        if (attempted) return hook != null;
        attempted = true;
        try
        {
            var address = RaptureLogModule.Addresses.FormatLogMessage.Value;
            if (address != 0)
            {
                hook = Services.Interop.HookFromAddress<RaptureLogModule.Delegates.FormatLogMessage>(address, Format);
                hook.Enable();
                return true;
            }
            Services.Log.Warning("当前游戏版本无法调整部队频道进图消息排版，改用本机默语");
        }
        catch (Exception ex)
        {
            hook?.Dispose();
            hook = null;
            Services.Log.Warning(ex, "部队频道进图消息排版不可用，改用本机默语");
        }
        return false;
    }

    internal XivChatEntry Prepare(SeString message, bool available)
    {
        if (!available) return new() { Type = XivChatType.Echo, Message = message };
        var entry = new XivChatEntry { Type = XivChatType.FreeCompany, Message = message };
        entries[next] = entry.MessageBytes;
        next = (next + 1) % entries.Length;
        return entry;
    }

    internal uint Template(uint kind, ReadOnlySpan<byte> sender, ReadOnlySpan<byte> message)
    {
        if (kind != (uint)XivChatType.FreeCompany || !sender.IsEmpty || message.IsEmpty) return kind;
        foreach (var entry in entries)
            if (entry != null && message.SequenceEqual(entry)) return (uint)XivChatType.Echo;
        return kind;
    }

    private uint Format(RaptureLogModule* log, uint kind, Utf8String* sender, Utf8String* message,
        int* timestamp, void* args, Utf8String* output, int tab)
    {
        if (kind == (uint)XivChatType.FreeCompany && message != null)
            kind = Template(kind, sender == null ? default : sender->AsSpan(), message->AsSpan());
        return hook!.OriginalDisposeSafe(log, kind, sender, message, timestamp, args, output, tab);
    }

    public void Dispose() => hook?.Dispose();
}
