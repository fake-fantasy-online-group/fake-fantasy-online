using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FakeFantasyOnline.Application;
using FakeFantasyOnline.Foundation;
using UnityEngine;

namespace FakeFantasyOnline.Presentation.ReferenceAssets
{
/// <summary>
/// Local /report (alias /上报) chat command: filter, redact and gzip the local log buffer off the
/// main thread, upload it in chunks through the game connection and report each stage as a system
/// line. It is intercepted before the GmCmd branch, so it never reaches 0x1006; the GM-side
/// /reportallow, /reportdeny, /reportlist and /reports words are left untouched. There is no client
/// rate limit: the server's in-memory whitelist decides who may upload.
/// </summary>
internal partial class ChatUI
{
    private static readonly Color ReportInfoColor = new Color(120f / 255f, 200f / 255f, 1f, 1f);
    private static readonly Color ReportOkColor = new Color(120f / 255f, 230f / 255f, 120f / 255f, 1f);
    private static readonly Color ReportFailColor = new Color(1f, 140f / 255f, 120f / 255f, 1f);
    private const int PlayerLogTailBytes = 1 << 20;
    private static bool reportRunning;

    private static bool TryHandleReportCommand(string text)
    {
        if (!ClientLogReportCommand.IsReportCommand(text)) return false;
        ClientLogReportRequest request = ClientLogReportCommand.Parse(text);
        if (request.Help)
        {
            foreach (string line in ClientLogReportCommand.HelpLines) Add("系统", line, ReportInfoColor);
            return true;
        }
        if (request.Error.Length > 0)
        {
            Add("系统", "日志上报：" + request.Error, ReportFailColor);
            return true;
        }
        RunReport(request);
        return true;
    }

    private static async void RunReport(ClientLogReportRequest request)
    {
        if (reportRunning)
        {
            Add("系统", "日志上报：上一次上传还没完成，请稍候", ReportFailColor);
            return;
        }
        NetClient client = NetClient.I;
        if (client == null || !client.CanUploadClientLogForIndependentRuntime)
        {
            Add("系统", "日志上报：当前未连接服务器", ReportFailColor);
            return;
        }

        reportRunning = true;
        try
        {
            if (request.Notice.Length > 0) Add("系统", "日志上报：" + request.Notice, ReportInfoColor);
            Add("系统", string.Format("正在整理最近 {0} 的{1}…",
                ClientLogReportCommand.DescribeRange(request.RangeMinutes),
                ClientLogReportCommand.DescribeLevel(request.Level)), ReportInfoColor);

            ClientLogCapture.Flush();
            string directory = ClientLogCapture.Directory;
            DateTime now = DateTime.UtcNow;
            string version = UnityEngine.Application.version ?? string.Empty;
            string platform = PlatformName();
            string playerLog = DesktopPlayerLogPath();
            ClientLogReportPackage package = await Task.Run(() =>
            {
                List<ClientLogEntry> entries = string.IsNullOrEmpty(directory)
                    ? new List<ClientLogEntry>()
                    : ClientLogFileStore.ReadEntries(directory, now.AddMinutes(-request.RangeMinutes), now);
                return ClientLogReportBuilder.Build(entries, now, request.Level, request.RangeMinutes,
                    request.Note, Clip(version, ClientLogUpload.MaxVersionBytes),
                    Clip(platform, ClientLogUpload.MaxPlatformBytes), ReadAttachments(playerLog));
            });

            Add("系统", string.Format("正在上传日志（{0} 条，压缩后 {1:0.#} KB{2}）…", package.Entries,
                package.Compressed.Length / 1024f, package.Truncated ? "，超过 2MB 已截断，只保留最新部分" : string.Empty),
                ReportInfoColor);

            var upload = new ClientLogUpload((byte)request.Level, request.RangeMinutes, package.Truncated,
                package.Compressed, package.Sha256, ClientLogReportCommand.RedactNote(request.Note),
                Clip(version, ClientLogUpload.MaxVersionBytes), Clip(platform, ClientLogUpload.MaxPlatformBytes));
            using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3)))
            {
                Result<ClientLogUploadReceipt> result =
                    await client.UploadClientLogForIndependentRuntime(upload, timeout.Token);
                ShowReportResult(result);
            }
        }
        catch (OperationCanceledException)
        {
            Add("系统", "日志上报失败：上传超时，请稍后重试", ReportFailColor);
        }
        catch (Exception exception)
        {
            Add("系统", "日志上报失败：" + exception.Message, ReportFailColor);
        }
        finally
        {
            reportRunning = false;
        }
    }

    private static void ShowReportResult(Result<ClientLogUploadReceipt> result)
    {
        if (!result.IsSuccess)
        {
            Add("系统", "日志上报失败：" + result.Error.Message, ReportFailColor);
            return;
        }

        ClientLogUploadReceipt receipt = result.Value;
        switch (receipt.Status)
        {
            case ClientLogUploadReceipt.Stored:
                bool copied = TryCopy(receipt.ReportNo);
                Add("系统", string.Format("日志上报成功，编号 {0}{1}，请把编号发给 GM", receipt.ReportNo,
                    copied ? "（已复制到剪贴板）" : string.Empty), ReportOkColor);
                break;
            case ClientLogUploadReceipt.NotAllowed:
                Add("系统", "未开通日志上报，请联系GM", ReportFailColor);
                break;
            default:
                Add("系统", "日志上报失败：" + (receipt.Message.Length > 0
                    ? receipt.Message
                    : "服务器返回状态 " + receipt.Status), ReportFailColor);
                break;
        }
    }

    private static bool TryCopy(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        try
        {
            GUIUtility.systemCopyBuffer = text;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // Player.log / Player-prev.log exist on desktop players only; the editor log is not attached.
    private static string DesktopPlayerLogPath()
    {
        if (UnityEngine.Application.isEditor || UnityEngine.Application.isMobilePlatform) return null;
        try
        {
            return UnityEngine.Application.consoleLogPath;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static List<ClientLogAttachment> ReadAttachments(string playerLog)
    {
        var attachments = new List<ClientLogAttachment>(2);
        if (string.IsNullOrEmpty(playerLog)) return attachments;
        AddTail(attachments, "Player.log", playerLog);
        string directory = Path.GetDirectoryName(playerLog);
        if (!string.IsNullOrEmpty(directory))
            AddTail(attachments, "Player-prev.log", Path.Combine(directory, "Player-prev.log"));
        return attachments;
    }

    private static void AddTail(List<ClientLogAttachment> into, string name, string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                       FileShare.ReadWrite | FileShare.Delete))
            {
                long start = Math.Max(0, stream.Length - PlayerLogTailBytes);
                stream.Seek(start, SeekOrigin.Begin);
                var buffer = new byte[stream.Length - start];
                int read = 0;
                while (read < buffer.Length)
                {
                    int n = stream.Read(buffer, read, buffer.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
                into.Add(new ClientLogAttachment(name, Encoding.UTF8.GetString(buffer, 0, read)));
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string PlatformName()
    {
        switch (UnityEngine.Application.platform)
        {
            case RuntimePlatform.WindowsPlayer: return "windows";
            case RuntimePlatform.OSXPlayer: return "macos";
            case RuntimePlatform.LinuxPlayer: return "linux";
            case RuntimePlatform.Android: return "android";
            case RuntimePlatform.IPhonePlayer: return "ios";
            case RuntimePlatform.WindowsEditor: return "editor-windows";
            case RuntimePlatform.OSXEditor: return "editor-macos";
            case RuntimePlatform.LinuxEditor: return "editor-linux";
            default: return UnityEngine.Application.platform.ToString().ToLowerInvariant();
        }
    }

    private static string Clip(string text, int maxBytes)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        while (Encoding.UTF8.GetByteCount(text) > maxBytes) text = text.Substring(0, text.Length - 1);
        return text;
    }
}
}
