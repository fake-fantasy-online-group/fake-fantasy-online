using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace FakeFantasyOnline.Foundation
{
/// <summary>Unity LogType values in their engine order (Error, Assert, Warning, Log, Exception).</summary>
public enum ClientLogSeverity
{
    Error = 0,
    Assert = 1,
    Warning = 2,
    Log = 3,
    Exception = 4,
}

/// <summary>/report level, cumulative, with the frozen wire values 0 error / 1 warn / 2 info.</summary>
public enum ClientLogReportLevel : byte
{
    Error = 0,
    Warn = 1,
    Info = 2,
}

/// <summary>One parsed buffered entry.</summary>
public sealed class ClientLogEntry
{
    public ClientLogEntry(DateTime utc, ClientLogSeverity severity, string text)
    {
        Utc = utc;
        Severity = severity;
        Text = text;
    }

    public DateTime Utc { get; }
    public ClientLogSeverity Severity { get; }
    /// <summary>The complete entry as stored: header line plus tab-indented continuation lines.</summary>
    public string Text { get; }

    public bool Matches(ClientLogReportLevel level)
    {
        switch (Severity)
        {
            case ClientLogSeverity.Error:
            case ClientLogSeverity.Assert:
            case ClientLogSeverity.Exception:
                return true;
            case ClientLogSeverity.Warning:
                return level >= ClientLogReportLevel.Warn;
            default:
                return level >= ClientLogReportLevel.Info;
        }
    }
}

/// <summary>
/// Local rolling log buffer behind /report, written under persistentDataPath/logs.
/// </summary>
/// <remarks>
/// <para>File layout: <c>client-yyyyMMdd-HHmmss.log</c> (UTC start). An entry is one header line
/// <c>2026-11-16T12:34:56.789Z WARN message</c>; further message lines and stack lines follow with a
/// leading tab, so an entry can always be found again by its timestamp.</para>
/// <para>Retention: a file is deleted once its last possible entry (the next file's start, or now for
/// the newest) is older than 24 hours, then the oldest files go until the total is at most 20MB.
/// A new file is started per session, every hour and at 2MB, so pruning stays fine grained.</para>
/// <para>Threading: <see cref="Enqueue"/> may be called from any thread (Unity's
/// logMessageReceivedThreaded) and only appends to an in-memory queue; a background thread writes
/// batches. Nothing here logs through Unity, so the hook can never recurse.</para>
/// </remarks>
public sealed class ClientLogFileStore : IDisposable
{
    public const long DefaultMaxTotalBytes = 20L << 20;
    public const long DefaultMaxFileBytes = 2L << 20;
    public const int MaxMessageChars = 16 << 10;
    public const int MaxStackChars = 16 << 10;
    private const int MaxPendingEntries = 20000;
    private const string Prefix = "client-";
    private const string Suffix = ".log";
    private const string NameFormat = "yyyyMMdd-HHmmss";
    private static readonly TimeSpan DefaultRetention = TimeSpan.FromHours(24);
    private static readonly TimeSpan DefaultFileSpan = TimeSpan.FromHours(1);

    private readonly string directory;
    private readonly Func<DateTime> utcNow;
    private readonly long maxTotalBytes;
    private readonly long maxFileBytes;
    private readonly TimeSpan retention;
    private readonly TimeSpan fileSpan;
    private readonly object queueSync = new object();
    private readonly object writeSync = new object();
    private readonly AutoResetEvent wake = new AutoResetEvent(false);
    private List<string> pending = new List<string>();
    private List<string> spare = new List<string>();
    private int dropped;
    private Thread writer;
    private volatile bool stopping;
    private FileStream current;
    private DateTime currentStart;
    private int failures;

    public ClientLogFileStore(string directory, Func<DateTime> utcNow = null,
        long maxTotalBytes = DefaultMaxTotalBytes, long maxFileBytes = DefaultMaxFileBytes,
        TimeSpan? retention = null, TimeSpan? fileSpan = null)
    {
        if (string.IsNullOrEmpty(directory)) throw new ArgumentException("Directory required.", nameof(directory));
        this.directory = directory;
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
        this.maxTotalBytes = maxTotalBytes;
        this.maxFileBytes = maxFileBytes;
        this.retention = retention ?? DefaultRetention;
        this.fileSpan = fileSpan ?? DefaultFileSpan;
    }

    public string Directory => directory;
    public bool Disabled => failures >= 5;

    /// <summary>Starts the background writer (tests drive <see cref="Flush"/> directly instead).</summary>
    public void Start()
    {
        if (writer != null) return;
        writer = new Thread(WriteLoop) { IsBackground = true, Name = "ClientLogWriter" };
        writer.Start();
    }

    public void Enqueue(DateTime utc, ClientLogSeverity severity, string message, string stack)
    {
        if (stopping || Disabled) return;
        string line = FormatEntry(utc, severity, message, stack);
        lock (queueSync)
        {
            if (pending.Count >= MaxPendingEntries)
            {
                dropped++;
                return;
            }
            pending.Add(line);
        }
        wake.Set();
    }

    /// <summary>Writes everything queued so far. Safe from any thread.</summary>
    public void Flush()
    {
        lock (writeSync)
        {
            List<string> batch;
            int lost;
            lock (queueSync)
            {
                batch = pending;
                pending = spare;
                spare = batch;
                lost = dropped;
                dropped = 0;
            }
            try
            {
                if (lost > 0)
                    WriteLine(FormatEntry(utcNow(), ClientLogSeverity.Warning,
                        "[client-log] 日志写入过快，丢弃了 " + lost + " 条", null));
                for (int i = 0; i < batch.Count; i++) WriteLine(batch[i]);
                current?.Flush();
                failures = 0;
            }
            catch (Exception)
            {
                failures++;
                CloseCurrent();
            }
            finally
            {
                batch.Clear();
            }
        }
    }

    public void Dispose()
    {
        stopping = true;
        wake.Set();
        if (writer != null && writer != Thread.CurrentThread) writer.Join(1000);
        Flush();
        lock (writeSync) CloseCurrent();
    }

    private void WriteLoop()
    {
        while (!stopping)
        {
            wake.WaitOne(500);
            Flush();
        }
    }

    private void WriteLine(string entry)
    {
        DateTime now = utcNow();
        byte[] bytes = Encoding.UTF8.GetBytes(entry);
        if (current == null || current.Length + bytes.Length > maxFileBytes && current.Length > 0 ||
            now - currentStart >= fileSpan)
        {
            Rotate(now);
        }
        current.Write(bytes, 0, bytes.Length);
    }

    private void Rotate(DateTime now)
    {
        CloseCurrent();
        System.IO.Directory.CreateDirectory(directory);
        DateTime start = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, DateTimeKind.Utc);
        List<LogFile> files = List(directory);
        if (files.Count > 0 && files[files.Count - 1].Start >= start)
            start = files[files.Count - 1].Start.AddSeconds(1); // keep names unique and ordered
        string path = Path.Combine(directory, Prefix + start.ToString(NameFormat, CultureInfo.InvariantCulture) + Suffix);
        current = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        currentStart = start;
        Prune(now, path);
    }

    private void CloseCurrent()
    {
        try
        {
            current?.Dispose();
        }
        catch (Exception)
        {
        }
        current = null;
    }

    /// <summary>Applies the 24h / 20MB policy; never deletes <paramref name="keep"/>.</summary>
    internal void Prune(DateTime now, string keep)
    {
        List<LogFile> files = List(directory);
        DateTime cutoff = now - retention;
        long total = 0;
        var survivors = new List<LogFile>();
        for (int i = 0; i < files.Count; i++)
        {
            DateTime end = i + 1 < files.Count ? files[i + 1].Start : now;
            if (end < cutoff && !SamePath(files[i].Path, keep))
            {
                TryDelete(files[i].Path);
                continue;
            }
            survivors.Add(files[i]);
            total += files[i].Length;
        }
        for (int i = 0; i < survivors.Count && total > maxTotalBytes; i++)
        {
            if (SamePath(survivors[i].Path, keep)) continue;
            TryDelete(survivors[i].Path);
            total -= survivors[i].Length;
        }
    }

    /// <summary>Entries with a timestamp at or after <paramref name="sinceUtc"/>, oldest first.</summary>
    public static List<ClientLogEntry> ReadEntries(string directory, DateTime sinceUtc, DateTime nowUtc)
    {
        var entries = new List<ClientLogEntry>();
        List<LogFile> files = List(directory);
        for (int i = 0; i < files.Count; i++)
        {
            DateTime end = i + 1 < files.Count ? files[i + 1].Start : nowUtc;
            if (end < sinceUtc) continue;
            string text;
            try
            {
                using (var stream = new FileStream(files[i].Path, FileMode.Open, FileAccess.Read,
                           FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream, Encoding.UTF8))
                    text = reader.ReadToEnd();
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
            Parse(text, sinceUtc, entries);
        }
        return entries;
    }

    internal static void Parse(string text, DateTime sinceUtc, List<ClientLogEntry> into)
    {
        var block = new StringBuilder();
        DateTime stamp = default(DateTime);
        ClientLogSeverity severity = ClientLogSeverity.Log;
        bool open = false;
        int position = 0;
        while (position < text.Length)
        {
            int newline = text.IndexOf('\n', position);
            int end = newline < 0 ? text.Length : newline;
            string line = text.Substring(position, end - position).TrimEnd('\r');
            position = end + 1;
            if (line.Length == 0) continue;
            if (line[0] != '\t' && TryParseHeader(line, out DateTime utc, out ClientLogSeverity parsed))
            {
                if (open && stamp >= sinceUtc) into.Add(new ClientLogEntry(stamp, severity, block.ToString()));
                block.Clear();
                block.Append(line).Append('\n');
                stamp = utc;
                severity = parsed;
                open = true;
            }
            else if (open)
            {
                block.Append(line).Append('\n'); // continuation (or a torn line) stays with its entry
            }
        }
        if (open && stamp >= sinceUtc) into.Add(new ClientLogEntry(stamp, severity, block.ToString()));
    }

    public static string FormatEntry(DateTime utc, ClientLogSeverity severity, string message, string stack)
    {
        var builder = new StringBuilder(96);
        builder.Append(utc.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
        builder.Append(' ').Append(SeverityName(severity)).Append(' ');
        AppendLines(builder, Cap(message, MaxMessageChars), true);
        // Stacks are kept for warnings and every error kind; plain logs keep only the message.
        if (severity != ClientLogSeverity.Log && !string.IsNullOrEmpty(stack))
            AppendLines(builder, Cap(stack.TrimEnd(), MaxStackChars), false);
        return builder.ToString();
    }

    public static string SeverityName(ClientLogSeverity severity)
    {
        switch (severity)
        {
            case ClientLogSeverity.Error: return "ERROR";
            case ClientLogSeverity.Assert: return "ASSERT";
            case ClientLogSeverity.Warning: return "WARN";
            case ClientLogSeverity.Exception: return "EXCEPTION";
            default: return "INFO";
        }
    }

    internal static bool TryParseHeader(string line, out DateTime utc, out ClientLogSeverity severity)
    {
        utc = default(DateTime);
        severity = ClientLogSeverity.Log;
        if (line.Length < 26 || line[24] != ' ') return false;
        if (!DateTime.TryParseExact(line.Substring(0, 24), "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
                CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out utc))
            return false;
        int space = line.IndexOf(' ', 25);
        string name = space < 0 ? line.Substring(25) : line.Substring(25, space - 25);
        switch (name)
        {
            case "ERROR": severity = ClientLogSeverity.Error; return true;
            case "ASSERT": severity = ClientLogSeverity.Assert; return true;
            case "WARN": severity = ClientLogSeverity.Warning; return true;
            case "EXCEPTION": severity = ClientLogSeverity.Exception; return true;
            case "INFO": severity = ClientLogSeverity.Log; return true;
            default: return false;
        }
    }

    private static void AppendLines(StringBuilder builder, string text, bool first)
    {
        if (string.IsNullOrEmpty(text))
        {
            if (first) builder.Append('\n');
            return;
        }
        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (!(first && i == 0))
            {
                if (lines[i].Length == 0) continue;
                builder.Append('\t');
            }
            builder.Append(lines[i]).Append('\n');
        }
    }

    private static string Cap(string text, int max)
    {
        if (text == null) return string.Empty;
        if (text.Length <= max) return text;
        int cut = max;
        if (char.IsHighSurrogate(text[cut - 1])) cut--;
        return text.Substring(0, cut) + "…[已截断 " + (text.Length - cut) + " 字符]";
    }

    private struct LogFile
    {
        public string Path;
        public DateTime Start;
        public long Length;
    }

    private static List<LogFile> List(string directory)
    {
        var files = new List<LogFile>();
        if (!System.IO.Directory.Exists(directory)) return files;
        foreach (string path in System.IO.Directory.GetFiles(directory, Prefix + "*" + Suffix))
        {
            string name = System.IO.Path.GetFileName(path);
            string stamp = name.Substring(Prefix.Length, name.Length - Prefix.Length - Suffix.Length);
            if (!DateTime.TryParseExact(stamp, NameFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime start))
                continue;
            long length;
            try
            {
                length = new FileInfo(path).Length;
            }
            catch (IOException)
            {
                continue;
            }
            files.Add(new LogFile { Path = path, Start = start, Length = length });
        }
        files.Sort((a, b) => a.Start.CompareTo(b.Start));
        return files;
    }

    private static bool SamePath(string a, string b) =>
        b != null && string.Equals(System.IO.Path.GetFullPath(a), System.IO.Path.GetFullPath(b), StringComparison.Ordinal);

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
}
