using System;
using System.Text;
using System.Text.RegularExpressions;

namespace FakeFantasyOnline.Foundation
{
/// <summary>Parsed <c>/report [error|warn|all] [10m|30m|2h|1d] [备注]</c>.</summary>
public sealed class ClientLogReportRequest
{
    public ClientLogReportLevel Level { get; internal set; } = ClientLogReportLevel.Warn;
    public int RangeMinutes { get; internal set; } = ClientLogReportCommand.DefaultRangeMinutes;
    public string Note { get; internal set; } = string.Empty;
    public bool Help { get; internal set; }
    /// <summary>Non-empty when the command cannot run; shown to the player as is.</summary>
    public string Error { get; internal set; } = string.Empty;
    /// <summary>Non-fatal adjustments (range capped, note shortened) to show before uploading.</summary>
    public string Notice { get; internal set; } = string.Empty;
}

/// <summary>
/// /report command line. Only the exact command words <c>/report</c> and <c>/上报</c> are claimed,
/// so the GM commands /reportallow, /reportdeny, /reportlist and /reports still reach the server.
/// Level and range are recognised by shape in any order; the first other word starts the note,
/// which keeps the player's original spacing. Defaults: warn, 30 minutes. Range is capped at 1d.
/// </summary>
public static class ClientLogReportCommand
{
    public const int DefaultRangeMinutes = 30;
    public const int MaxRangeMinutes = 24 * 60;
    public const int MaxNoteRunes = 80;
    private static readonly Regex Range = new Regex(@"^(\d{1,6})(m|min|h|d)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static readonly string[] HelpLines =
    {
        "/report [error|warn|all] [10m|30m|2h|1d] [备注]：把本机日志上传给 GM 排查问题",
        "默认 /report = warn 30m（最近 30 分钟的警告和错误）；error 只传错误，all 含普通日志；时间最长 1d",
        "例：/report error 2h 打宝箱卡住。上传前会去掉密码、token、邮箱和手机号；成功后把编号发给 GM",
    };

    public static bool IsReportCommand(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        string trimmed = text.Trim();
        string word = FirstWord(trimmed);
        return string.Equals(word, "/report", StringComparison.OrdinalIgnoreCase) || word == "/上报";
    }

    public static ClientLogReportRequest Parse(string text)
    {
        var request = new ClientLogReportRequest();
        string rest = (text ?? string.Empty).Trim();
        rest = rest.Substring(FirstWord(rest).Length).TrimStart();
        bool levelSet = false, rangeSet = false;
        var notice = new StringBuilder();
        while (rest.Length > 0)
        {
            string word = FirstWord(rest);
            string lower = word.ToLowerInvariant();
            if (!levelSet && !rangeSet && rest.Length == word.Length &&
                (lower == "help" || lower == "?" || lower == "-h" || lower == "--help" || word == "帮助"))
            {
                request.Help = true;
                return request;
            }

            if (!levelSet && TryLevel(lower, out ClientLogReportLevel level))
            {
                request.Level = level;
                levelSet = true;
            }
            else if (!rangeSet && Range.IsMatch(word))
            {
                Match match = Range.Match(word);
                long amount = long.Parse(match.Groups[1].Value);
                string unit = match.Groups[2].Value.ToLowerInvariant();
                long minutes = unit == "h" ? amount * 60 : unit == "d" ? amount * 1440 : amount;
                if (minutes <= 0)
                {
                    request.Error = "时间范围必须大于 0，例如 10m、2h、1d";
                    return request;
                }
                if (minutes > MaxRangeMinutes)
                {
                    minutes = MaxRangeMinutes;
                    notice.Append("时间范围最多 1d，已按 1d 上传。");
                }
                request.RangeMinutes = (int)minutes;
                rangeSet = true;
            }
            else
            {
                break;
            }
            rest = rest.Substring(word.Length).TrimStart();
        }

        string note = CleanNote(rest);
        if (CountRunes(note) > MaxNoteRunes)
        {
            note = TakeRunes(note, MaxNoteRunes);
            notice.Append("备注最多 80 字，已截断。");
        }
        request.Note = note;
        request.Notice = notice.ToString();
        return request;
    }

    public static string DescribeLevel(ClientLogReportLevel level)
    {
        switch (level)
        {
            case ClientLogReportLevel.Error: return "错误";
            case ClientLogReportLevel.Warn: return "警告和错误";
            default: return "全部日志";
        }
    }

    public static string DescribeRange(int minutes)
    {
        if (minutes % 1440 == 0) return (minutes / 1440) + " 天";
        if (minutes % 60 == 0) return (minutes / 60) + " 小时";
        return minutes + " 分钟";
    }

    private static bool TryLevel(string lower, out ClientLogReportLevel level)
    {
        switch (lower)
        {
            case "error":
            case "err":
            case "errors":
                level = ClientLogReportLevel.Error;
                return true;
            case "warn":
            case "warning":
            case "warnings":
                level = ClientLogReportLevel.Warn;
                return true;
            case "info":
            case "all":
                level = ClientLogReportLevel.Info;
                return true;
            default:
                level = ClientLogReportLevel.Warn;
                return false;
        }
    }

    private static string FirstWord(string text)
    {
        for (int i = 0; i < text.Length; i++)
            if (char.IsWhiteSpace(text[i])) return text.Substring(0, i);
        return text;
    }

    private static string CleanNote(string note)
    {
        var builder = new StringBuilder(note.Length);
        foreach (char c in note)
            builder.Append(char.IsControl(c) ? ' ' : c);
        return builder.ToString().Trim();
    }

    /// <summary>The note as sent in Begin: redacted, still within the 80-character limit.</summary>
    public static string RedactNote(string note)
    {
        string redacted = ClientLogRedactor.Redact(note ?? string.Empty);
        return CountRunes(redacted) > MaxNoteRunes ? TakeRunes(redacted, MaxNoteRunes) : redacted;
    }

    public static int CountRunes(string text)
    {
        int runes = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            runes++;
        }
        return runes;
    }

    private static string TakeRunes(string text, int runes)
    {
        int i = 0, taken = 0;
        while (i < text.Length && taken < runes)
        {
            i += char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
            taken++;
        }
        return text.Substring(0, i);
    }
}
}
