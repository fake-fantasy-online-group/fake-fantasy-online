using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace FakeFantasyOnline.Foundation
{
/// <summary>A supplementary text such as the desktop Player.log (see <see cref="PlayerLogFilter"/>).</summary>
public sealed class ClientLogAttachment
{
    public const string UnfilteredScope = "无时间戳、未按级别筛选";

    public ClientLogAttachment(string name, string text, string scope = null)
    {
        Name = name ?? string.Empty;
        Text = text ?? string.Empty;
        Scope = string.IsNullOrEmpty(scope) ? UnfilteredScope : scope;
    }

    public string Name { get; }
    public string Text { get; }
    /// <summary>How the text was selected (time / level), printed in the section header.</summary>
    public string Scope { get; }
}

/// <summary>The gzip body ready for upload.</summary>
public sealed class ClientLogReportPackage
{
    internal ClientLogReportPackage(byte[] compressed, byte[] sha256, bool truncated, int entries,
        int omittedEntries, int omittedAttachments, long plainBytes)
    {
        Compressed = compressed;
        Sha256 = sha256;
        Truncated = truncated;
        Entries = entries;
        OmittedEntries = omittedEntries;
        OmittedAttachments = omittedAttachments;
        PlainBytes = plainBytes;
    }

    public byte[] Compressed { get; }
    public byte[] Sha256 { get; }
    public bool Truncated { get; }
    public int Entries { get; }
    public int OmittedEntries { get; }
    public int OmittedAttachments { get; }
    public long PlainBytes { get; }
}

/// <summary>
/// Builds one /report body: buffered entries inside the time window and level, redacted, followed by
/// optional attachments, gzip compressed. Over the 2MB compressed limit the newest part is kept:
/// attachments go first (their time range is only approximate), then the oldest entries, and a marker line
/// at the top records what was left out; the Begin flag bit0 carries the same fact.
/// </summary>
public static class ClientLogReportBuilder
{
    public const int MaxCompressedBytes = 2 << 20;
    public const int MaxAttachmentChars = 1 << 20;

    public static ClientLogReportPackage Build(IReadOnlyList<ClientLogEntry> buffered, DateTime nowUtc,
        ClientLogReportLevel level, int rangeMinutes, string note, string version, string platform,
        IReadOnlyList<ClientLogAttachment> attachments, int maxCompressedBytes = MaxCompressedBytes)
    {
        DateTime since = nowUtc.AddMinutes(-rangeMinutes);
        var entries = new List<string>();
        if (buffered != null)
        {
            foreach (ClientLogEntry entry in buffered)
                if (entry.Utc >= since && entry.Utc <= nowUtc.AddMinutes(1) && entry.Matches(level))
                    entries.Add(ClientLogRedactor.Redact(entry.Text));
        }

        var extras = new List<string>();
        if (attachments != null)
        {
            foreach (ClientLogAttachment attachment in attachments)
            {
                if (attachment == null || attachment.Text.Length == 0) continue;
                string text = attachment.Text;
                string cut = string.Empty;
                if (text.Length > MaxAttachmentChars)
                {
                    text = text.Substring(text.Length - MaxAttachmentChars);
                    int line = text.IndexOf('\n');
                    if (line >= 0 && line + 1 < text.Length) text = text.Substring(line + 1);
                    cut = "（只保留末尾约 1MB）";
                }
                extras.Add("===== 附件 " + attachment.Name + cut + "，" + attachment.Scope + " =====\n" +
                           ClientLogRedactor.Redact(text).TrimEnd('\n') + "\n");
            }
        }

        string header = Header(nowUtc, level, rangeMinutes, note, version, platform);
        int skip = 0;
        int keepExtras = extras.Count;
        byte[] gz = Compose(header, entries, skip, extras, keepExtras, out long plain);
        if (gz.Length > maxCompressedBytes)
        {
            while (keepExtras > 0 && gz.Length > maxCompressedBytes)
            {
                keepExtras--;
                gz = Compose(header, entries, skip, extras, keepExtras, out plain);
            }

            // Shrink from the oldest side: first by the measured ratio, then 15% steps.
            int attempt = 0;
            while (gz.Length > maxCompressedBytes && skip < entries.Count)
            {
                int remaining = entries.Count - skip;
                double keepFraction = attempt == 0
                    ? Math.Min(0.95, (double)maxCompressedBytes / gz.Length * 0.92)
                    : 0.85;
                int keep = Math.Max(0, (int)(remaining * keepFraction));
                if (keep >= remaining) keep = remaining - 1;
                skip = entries.Count - keep;
                gz = Compose(header, entries, skip, extras, keepExtras, out plain);
                attempt++;
            }
        }

        bool truncated = skip > 0 || keepExtras < extras.Count;
        if (gz.Length > maxCompressedBytes)
            throw new InvalidOperationException("日志头部本身超过上传上限");
        byte[] sha;
        using (SHA256 hash = SHA256.Create()) sha = hash.ComputeHash(gz);
        return new ClientLogReportPackage(gz, sha, truncated, entries.Count - skip, skip,
            extras.Count - keepExtras, plain);
    }

    private static string Header(DateTime nowUtc, ClientLogReportLevel level, int rangeMinutes,
        string note, string version, string platform)
    {
        var builder = new StringBuilder(256);
        builder.Append("# fake-fantasy-online 客户端日志 /report\n");
        builder.Append("# 生成 ").Append(nowUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))
            .Append("  版本 ").Append(version).Append("  平台 ").Append(platform).Append('\n');
        builder.Append("# 级别 ").Append(level.ToString().ToLowerInvariant()).Append("  范围 最近 ")
            .Append(ClientLogReportCommand.DescribeRange(rangeMinutes)).Append("  时间为 UTC，已在本机脱敏\n");
        if (!string.IsNullOrEmpty(note)) builder.Append("# 备注 ").Append(ClientLogRedactor.Redact(note)).Append('\n');
        return builder.ToString();
    }

    private static byte[] Compose(string header, List<string> entries, int skip, List<string> extras,
        int keepExtras, out long plainBytes)
    {
        using (var output = new MemoryStream())
        {
            long plain = 0;
            using (var gzip = new GZipStream(output, CompressionLevel.Optimal, true))
            using (var writer = new StreamWriter(gzip, new UTF8Encoding(false), 64 << 10))
            {
                writer.Write(header);
                plain += Encoding.UTF8.GetByteCount(header);
                if (skip > 0 || keepExtras < extras.Count)
                {
                    string marker = "# [已截断] 压缩后超过 2MB：省略了较早的 " + skip + " 条日志" +
                                    (keepExtras < extras.Count ? "和 " + (extras.Count - keepExtras) + " 个附件" : string.Empty) +
                                    "，只保留最新部分\n";
                    writer.Write(marker);
                    plain += Encoding.UTF8.GetByteCount(marker);
                }
                if (entries.Count - skip == 0)
                {
                    const string empty = "# 这段时间内没有符合级别的日志\n";
                    writer.Write(empty);
                    plain += Encoding.UTF8.GetByteCount(empty);
                }
                for (int i = skip; i < entries.Count; i++)
                {
                    writer.Write(entries[i]);
                    plain += Encoding.UTF8.GetByteCount(entries[i]);
                }
                for (int i = 0; i < keepExtras; i++)
                {
                    writer.Write('\n');
                    writer.Write(extras[i]);
                    plain += 1 + Encoding.UTF8.GetByteCount(extras[i]);
                }
            }
            plainBytes = plain;
            return output.ToArray();
        }
    }
}
}
