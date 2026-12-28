using System.Globalization;

namespace RankSHelper;

internal static class WorldTravelQueue
{
    internal const string Addon = "WorldTravelFinderStatus";
    internal const uint PositionNode = 7;
    internal const string Tracker = "_ToDoList";
    internal const int MessageStart = 5, MessageCount = 4;
    internal const string TrackerLabel = "传送预约等待顺序：";
    internal const string CappedPosition = "50以后";

    internal static (int Index, string Text)? TrackerEdit(string?[] messages, uint position)
    {
        if (messages.Length != MessageCount) return null;
        var index = -1;
        for (var i = 0; i < messages.Length; i++)
        {
            if (messages[i]?.StartsWith(TrackerLabel, StringComparison.Ordinal) != true) continue;
            if (index >= 0) return null;
            index = i;
        }
        return index >= 0 && TrackerReplacement(messages[index]!, position) is { } text ? (index, text) : null;
    }

    internal static string? TrackerReplacement(string line, uint position) =>
        line.StartsWith(TrackerLabel, StringComparison.Ordinal) &&
        Replacement(line.Substring(TrackerLabel.Length), position) is { } value
            ? TrackerLabel + value : null;

    internal static bool Waiting(uint world, uint destination, bool queued, bool ready, uint position) =>
        queued && !ready && world != 0 && destination is > 0 and < ushort.MaxValue &&
        world != destination && position is > 0 and <= int.MaxValue;

    // 只展开「50以后」。
    internal static string? Replacement(string text, uint position)
    {
        if (position is 0 or > int.MaxValue) return null;
        var current = text.TrimEnd(' ');
        if (current == CappedPosition)
        {
            if (position < 50) return null;
        }
        else if (current.Length < 3 || current[0] != '第' || current[1] == '0' || current.IndexOf('\0') >= 0 ||
                 !int.TryParse(current.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out var shown) ||
                 shown < 50 || shown == position) return null;
        return "第" + position.ToString(CultureInfo.InvariantCulture);
    }
}
