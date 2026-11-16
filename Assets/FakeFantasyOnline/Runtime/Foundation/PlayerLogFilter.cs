using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FakeFantasyOnline.Foundation
{
/// <summary>
/// Byte-length samples of the live Player.log taken while the game runs. Player.log has no
/// timestamps, but the file only grows during a session, so "length L at time T" means everything
/// after byte L was written after T. <see cref="StartOffset"/> turns a /report time range into a
/// conservative byte offset: at most one sample interval of older text is included, never less.
/// </summary>
public sealed class PlayerLogCheckpoints
{
    public const int MaxSamples = 24 * 60 * 2; // 24h at the 30s capture interval

    private readonly object sync = new object();
    private readonly List<KeyValuePair<DateTime, long>> samples = new List<KeyValuePair<DateTime, long>>();

    public int Count
    {
        get { lock (sync) return samples.Count; }
    }

    public void Record(DateTime utc, long length)
    {
        if (length < 0) return;
        lock (sync)
        {
            if (samples.Count > 0)
            {
                KeyValuePair<DateTime, long> last = samples[samples.Count - 1];
                if (utc < last.Key) return;          // clock went backwards: keep the history monotonic
                if (length < last.Value) samples.Clear(); // the file was replaced; older offsets are void
            }
            samples.Add(new KeyValuePair<DateTime, long>(utc, length));
            if (samples.Count > MaxSamples) samples.RemoveRange(0, samples.Count - MaxSamples);
        }
    }

    /// <summary>Length at the latest sample taken at or before <paramref name="sinceUtc"/>; 0 if none.</summary>
    public long StartOffset(DateTime sinceUtc)
    {
        lock (sync)
        {
            long offset = 0;
            for (int i = 0; i < samples.Count && samples[i].Key <= sinceUtc; i++) offset = samples[i].Value;
            return offset;
        }
    }
}

/// <summary>
/// Level and time filtering for the desktop Player.log / Player-prev.log attachments.
/// <para>Level: the project logs every LogType with a ScriptOnly stack (ProjectSettings
/// m_StackTraceTypes), so each managed message in Player.log is a block of non-blank lines that
/// ends with its stack and a blank line, and the stack names the call that logged it
/// (UnityEngine.Debug:LogWarning, :LogError, :LogException, ...). Exception headers
/// ("FooException: ...") and native crash banners also count as errors. Engine lines without such
/// a frame have no recoverable level: they are kept for "all" and left out for warn/error. Engine
/// lines printed right before a managed message share its block and follow its decision.</para>
/// <para>Time: Player.log is cut at the byte offset from <see cref="PlayerLogCheckpoints"/>.
/// Player-prev.log is the previous session and can only be judged as a whole by its last write
/// time: it is left out when that session ended before the range starts.</para>
/// </summary>
public static class PlayerLogFilter
{
    public const string CurrentName = "Player.log";
    public const string PreviousName = "Player-prev.log";

    private static readonly Regex ExceptionHeader =
        new Regex(@"^\s*(-+>\s*)?[A-Za-z_][\w.`]*Exception(:|\s*$)", RegexOptions.CultureInvariant);

    private static readonly string[] ErrorFrames =
    {
        "UnityEngine.Debug:LogError", "UnityEngine.Debug:LogException", "UnityEngine.Debug:LogAssertion",
        "UnityEngine.Debug:Assert", "UnityEngine.Logger:LogError", "UnityEngine.Logger:LogException",
        "UnityEngine.Assertions.Assert",
    };

    private static readonly string[] WarningFrames = { "UnityEngine.Debug:LogWarning", "UnityEngine.Logger:LogWarning" };
    private static readonly string[] LogFrames = { "UnityEngine.Debug:Log", "UnityEngine.Logger:Log" };

    private static readonly string[] CrashMarkers =
    {
        "Crash!!!", "Received signal SIG", "Native Crash Reporting", "OUTPUTTING STACK TRACE",
        "Fatal error in", "Caught fatal signal",
    };

    /// <summary>Level of one Player.log block, or null when the block carries no level evidence.</summary>
    public static ClientLogSeverity? Classify(IReadOnlyList<string> block)
    {
        if (block == null || block.Count == 0) return null;
        bool warning = false, log = false;
        foreach (string line in block)
        {
            if (ContainsAny(line, ErrorFrames) || ContainsAny(line, CrashMarkers)) return ClientLogSeverity.Error;
            if (ExceptionHeader.IsMatch(line)) return ClientLogSeverity.Exception;
            if (ContainsAny(line, WarningFrames)) warning = true;
            else if (ContainsAny(line, LogFrames)) log = true;
        }
        if (warning) return ClientLogSeverity.Warning;
        if (log) return ClientLogSeverity.Log;
        return null;
    }

    /// <summary>Keeps the blocks matching <paramref name="level"/>; "all" keeps everything.</summary>
    public static string Filter(string text, ClientLogReportLevel level, out int kept, out int dropped)
    {
        kept = dropped = 0;
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var output = new StringBuilder(level == ClientLogReportLevel.Info ? text.Length : 4096);
        var block = new List<string>();
        foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.Trim().Length == 0)
            {
                Flush(block, level, output, ref kept, ref dropped);
                continue;
            }
            block.Add(raw);
        }
        Flush(block, level, output, ref kept, ref dropped);
        return output.ToString();
    }

    /// <summary>The live Player.log: cut by time via checkpoints, then by level.</summary>
    public static ClientLogAttachment ReadCurrent(string path, DateTime sinceUtc, ClientLogReportLevel level,
        PlayerLogCheckpoints checkpoints, int maxBytes)
    {
        long offset = checkpoints != null ? checkpoints.StartOffset(sinceUtc) : 0;
        if (!TryRead(path, offset, maxBytes, out string text, out bool capped)) return null;
        string body = OrEmptyNotice(Filter(text, level, out int kept, out int dropped));
        string time = checkpoints != null && checkpoints.Count > 0
            ? "按写入位置检查点近似时间范围（最多多带约 30 秒）"
            : "没有写入位置检查点，未按时间筛选";
        return new ClientLogAttachment(CurrentName, body, Scope(time, level, kept, dropped, capped));
    }

    /// <summary>The previous session's Player-prev.log: whole-file time check, then by level.</summary>
    public static ClientLogAttachment ReadPrevious(string path, DateTime sinceUtc, ClientLogReportLevel level, int maxBytes)
    {
        DateTime ended;
        try
        {
            if (!File.Exists(path)) return null;
            ended = File.GetLastWriteTimeUtc(path);
        }
        catch (Exception)
        {
            return null;
        }
        string endedText = ended.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        if (ended < sinceUtc)
            return new ClientLogAttachment(PreviousName, "上一会话于 " + endedText + " 结束，早于所选时间范围，整份略去\n",
                "按最后写入时间整份判断");
        if (!TryRead(path, 0, maxBytes, out string text, out bool capped)) return null;
        string body = OrEmptyNotice(Filter(text, level, out int kept, out int dropped));
        return new ClientLogAttachment(PreviousName, body,
            Scope("上一会话于 " + endedText + " 结束；文件无时间戳，会话内不再按时间细分", level, kept, dropped, capped));
    }

    // An empty section still tells the reader the file existed and was filtered.
    private static string OrEmptyNotice(string body) => body.Length > 0 ? body : "（筛选后没有符合条件的内容）\n";

    private static string Scope(string time, ClientLogReportLevel level, int kept, int dropped, bool capped)
    {
        string levelText = level == ClientLogReportLevel.Info
            ? "全部级别"
            : "按 Unity 堆栈帧识别级别，保留 " + kept + " 段、略去 " + dropped + " 段（含无法识别级别的引擎输出）";
        return time + "；" + levelText + (capped ? "；只读取末尾 1MB" : string.Empty);
    }

    private static void Flush(List<string> block, ClientLogReportLevel level, StringBuilder output,
        ref int kept, ref int dropped)
    {
        if (block.Count == 0) return;
        ClientLogSeverity? severity = Classify(block);
        bool keep = level == ClientLogReportLevel.Info ||
                    severity.HasValue && new ClientLogEntry(DateTime.MinValue, severity.Value, string.Empty).Matches(level);
        if (keep)
        {
            kept++;
            foreach (string line in block) output.Append(line).Append('\n');
            output.Append('\n');
        }
        else
        {
            dropped++;
        }
        block.Clear();
    }

    private static bool ContainsAny(string line, string[] needles)
    {
        foreach (string needle in needles)
            if (line.IndexOf(needle, StringComparison.Ordinal) >= 0) return true;
        return false;
    }

    // Reads from max(offset, length - maxBytes); a cut start skips to the next full line.
    private static bool TryRead(string path, long offset, int maxBytes, out string text, out bool capped)
    {
        text = string.Empty;
        capped = false;
        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long length = stream.Length;
                if (offset > length) offset = 0;
                long start = offset;
                if (length - start > maxBytes)
                {
                    start = length - maxBytes;
                    capped = true;
                }
                stream.Seek(start, SeekOrigin.Begin);
                var buffer = new byte[length - start];
                int read = 0;
                while (read < buffer.Length)
                {
                    int n = stream.Read(buffer, read, buffer.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                int from = 0;
                if (start > 0)
                {
                    int newline = Array.IndexOf(buffer, (byte)'\n', 0, read);
                    from = newline < 0 ? read : newline + 1;
                }
                text = Encoding.UTF8.GetString(buffer, from, read - from);
                return true;
            }
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
}
