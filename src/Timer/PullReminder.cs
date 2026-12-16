using System.Text;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace RankSHelper;

internal sealed record PullReminder(string Channel, string Text)
{
    internal const int MaxSeconds = (int)(24 * HuntConditions.Hour / 1000);
    internal static readonly Dictionary<string, string> Channels = new()
    {
        ["/e"] = "默语（仅自己）", ["/say"] = "说话", ["/p"] = "小队", ["/a"] = "团队",
        ["/y"] = "呼喊", ["/sh"] = "喊话", ["/fc"] = "部队", ["/b"] = "新人",
        ["/pt"] = "战队", ["/l"] = "当前通讯贝", ["/cwl"] = "当前跨服贝",
    };

    static PullReminder()
    {
        for (var i = 1; i <= 8; i++) Channels.Add($"/l{i}", $"通讯贝 {i}");
        for (var i = 1; i <= 8; i++) Channels.Add($"/cwl{i}", $"跨服贝 {i}");
    }

    internal static PullReminder? Create(Configuration config, out string? error)
    {
        error = null;
        if (!config.TimerReminderEnabled || string.IsNullOrWhiteSpace(config.TimerReminderText)) return null;
        var channel = config.TimerReminderChannel;
        var text = config.TimerReminderText.Trim();
        if (channel == null || !Channels.ContainsKey(channel)) error = "请选择聊天频道";
        else if (text.Any(char.IsControl)) error = "提醒内容只能有一行";
        else if (channel.Length + 1 + Encoding.UTF8.GetByteCount(text) > 500) error = "提醒过长，含频道最多 500 字节";
        return error == null ? new(channel!, text) : null;
    }

    internal unsafe void Send()
    {
        var ui = UIModule.Instance();
        if (ui == null) return;
        var line = $"{Channel} {Text}";
        var command = new Utf8String(line);
        try
        {
            command.SanitizeString((AllowedEntities)0x27F | AllowedEntities.CJK, null);
            if (command.ToString() == line) ui->ProcessChatBoxEntry(&command);
        }
        finally { command.Dtor(); }
    }
}
