using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace RankSHelper;

// 保留实际频道和时间戳。仅在聊天栏排版时，给小助手的本机消息套用不含发送者的正文模板。
internal sealed unsafe class NoticeChatFormat : IDisposable
{
    private Hook<RaptureLogModule.Delegates.FormatLogMessage>? hook;
    private bool? available;
    // 各聊天标签页会分别排版，切换标签页还可能重排。同一条消息不能在第一次匹配时移除。
    private readonly XivChatEntry?[] entries = new XivChatEntry[256];
    private int next;

    private bool Enable()
    {
        try
        {
            var address = RaptureLogModule.Addresses.FormatLogMessage.Value;
            if (address != 0)
            {
                hook = Services.Interop.HookFromAddress<RaptureLogModule.Delegates.FormatLogMessage>(address, Format);
                hook.Enable();
                return true;
            }
            Services.Log.Warning("当前游戏版本无法隐藏频道前缀，改用本机默语");
        }
        catch (Exception ex)
        {
            hook?.Dispose();
            hook = null;
            Services.Log.Warning(ex, "无法隐藏频道前缀，改用本机默语");
        }
        return false;
    }

    internal XivChatEntry Prepare(XivChatType channel, SeString message)
    {
        if (!(available ??= Enable())) return new() { Type = XivChatType.Echo, Message = message };
        var entry = new XivChatEntry { Type = channel, Message = message };
        entries[next] = entry;
        next = (next + 1) % entries.Length;
        return entry;
    }

    internal uint Template(uint kind, ReadOnlySpan<byte> sender, ReadOnlySpan<byte> message)
    {
        if (!sender.IsEmpty || message.IsEmpty) return kind;
        foreach (var entry in entries)
            if (entry?.Type is { } channel && (uint)channel == kind && message.SequenceEqual(entry.MessageBytes))
                return (uint)XivChatType.Echo;
        return kind;
    }

    private uint Format(RaptureLogModule* log, uint kind, Utf8String* sender, Utf8String* message,
        int* timestamp, void* args, Utf8String* output, int tab)
    {
        if (message != null && kind <= ushort.MaxValue && NoticeChannels.HasSender((XivChatType)kind))
            kind = Template(kind, sender == null ? default : sender->AsSpan(), message->AsSpan());
        return hook!.OriginalDisposeSafe(log, kind, sender, message, timestamp, args, output, tab);
    }

    public void Dispose() => hook?.Dispose();
}
