using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RankSHelper;

internal static partial class EtParser
{
    // Each of the four localized clock glyphs stands for ET on its own.
    private const string Marker = @"(?:(?<![A-Za-z])[Ee]\s*[Tt](?![A-Za-z])|[\uE0D2\uE0D5\uE0D8\uE0DB])";
    private const string Markers = Marker + @"(?:\s*" + Marker + @")*";
    private const string Gap = @"\s*(?:[:.=【】\[\]「」()]\s*)?";
    private const string Time = @"(?<h>[01]?[0-9]|2[0-3])\s*(?:[:.。点时-]\s*)?(?<m>[0-5][0-9])";

    // A correction in the same message supersedes an earlier call.
    [GeneratedRegex(Markers + Gap + Time + @"(?![0-9]|[:.][0-9])|(?<![0-9])(?<![0-9][:.])" + Time + Gap + Markers,
        RegexOptions.RightToLeft)]
    private static partial Regex Chat();

    [GeneratedRegex(@"\A(?:" + Markers + Gap + ")?" + Time + "(?:" + Gap + Markers + @")?\z")]
    private static partial Regex Manual();

    internal static TimeOnly? FromChat(string text) => Read(Chat().Match(Normalize(text)));
    internal static TimeOnly? FromInput(string text) => Read(Manual().Match(Normalize(text).Trim()));

    private static TimeOnly? Read(Match match) => match.Success
        ? new TimeOnly(int.Parse(match.Groups["h"].ValueSpan, CultureInfo.InvariantCulture),
            int.Parse(match.Groups["m"].ValueSpan, CultureInfo.InvariantCulture))
        : null;

    private static string Normalize(string text)
    {
        // FormKC covers full-width Latin letters, punctuation and digits. Game icons are private-use.
        var normalized = text.Normalize(NormalizationForm.FormKC);
        if (!normalized.AsSpan().ContainsAnyInRange('\uE060', '\uE0E9')) return normalized;
        var result = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            switch (c)
            {
                case '\uE075': result.Append('E'); break;
                case '\uE084': result.Append('T'); break;
                case >= '\uE060' and <= '\uE069': result.Append((char)('0' + c - '\uE060')); break;
                case >= '\uE08F' and <= '\uE0AE': result.Append(c - '\uE08F'); break; // Boxed 0–31
                case >= '\uE0E0' and <= '\uE0E9': result.Append((char)('0' + c - '\uE0E0')); break;
                default: result.Append(c); break;
            }
        }
        return result.ToString();
    }
}
