using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using FakeFantasyOnline.Application;
using FakeFantasyOnline.Foundation;
using FakeFantasyOnline.Protocol;

// /report contract: command parsing, rolling buffer, filtering, redaction, truncation, wire codec
// against server/docs/protocol/dash-and-client-log-v1.md, and the chat interception guards.
internal static class ClientLogReportContract
{
    private static int failures;

    private static void Check(bool ok, string what)
    {
        if (!ok)
        {
            failures++;
            Console.WriteLine("FAIL " + what);
        }
    }

    private static int Main(string[] args)
    {
        string root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
        string temp = Path.Combine(Path.GetTempPath(), "ffo-clientlog-" + Guid.NewGuid().ToString("N"));
        try
        {
            Command();
            Redaction();
            Buffer(temp);
            Builder();
            PlayerLog(temp + "-player");
            Codec();
            Sources(Path.Combine(root, "Assets/FakeFantasyOnline/Runtime"));
        }
        finally
        {
            if (Directory.Exists(temp)) Directory.Delete(temp, true);
            if (Directory.Exists(temp + "-player")) Directory.Delete(temp + "-player", true);
        }
        Console.WriteLine(failures == 0 ? "PASS client-log report contract" : failures + " failure(s)");
        return failures == 0 ? 0 : 1;
    }

    private static void Command()
    {
        Check(ClientLogReportCommand.IsReportCommand("/report") && ClientLogReportCommand.IsReportCommand("  /REPORT all") &&
              ClientLogReportCommand.IsReportCommand("/上报 2h"), "report words claimed");
        foreach (string gm in new[] { "/reportallow 张三", "/reportdeny 张三", "/reportlist", "/reports 张三", "/pos", "report" })
            Check(!ClientLogReportCommand.IsReportCommand(gm), "not claimed: " + gm);

        ClientLogReportRequest d = ClientLogReportCommand.Parse("/report");
        Check(d.Level == ClientLogReportLevel.Warn && d.RangeMinutes == 30 && d.Note == "" && !d.Help && d.Error == "",
            "default warn + 30m");
        ClientLogReportRequest a = ClientLogReportCommand.Parse("/report 2h error 打宝箱  卡住了");
        Check(a.Level == ClientLogReportLevel.Error && a.RangeMinutes == 120 && a.Note == "打宝箱  卡住了",
            "any order, note keeps spacing");
        Check(ClientLogReportCommand.Parse("/report all 10m").Level == ClientLogReportLevel.Info, "all => info(2)");
        Check(ClientLogReportCommand.Parse("/report info").Level == ClientLogReportLevel.Info, "info => 2");
        Check(ClientLogReportCommand.Parse("/report 1d").RangeMinutes == 1440, "1d");
        ClientLogReportRequest big = ClientLogReportCommand.Parse("/report 3d");
        Check(big.RangeMinutes == 1440 && big.Notice.Contains("1d"), "range capped at 1d with notice");
        Check(ClientLogReportCommand.Parse("/report 0m").Error.Length > 0, "zero range rejected");
        Check(ClientLogReportCommand.Parse("/report help").Help && ClientLogReportCommand.Parse("/上报 帮助").Help, "help");
        Check(!ClientLogReportCommand.Parse("/report help me").Help, "help only as the sole argument");
        Check(ClientLogReportCommand.Parse("/report warn 进副本 30m").Note == "进副本 30m", "first other word starts the note");
        string longNote = new string('卡', 79) + "😀😀";
        ClientLogReportRequest n = ClientLogReportCommand.Parse("/report " + longNote);
        Check(ClientLogReportCommand.CountRunes(n.Note) == 80 && n.Note.EndsWith("😀") && n.Notice.Contains("80"),
            "note capped at 80 runes without splitting a surrogate pair");
        Check(ClientLogReportCommand.Parse("/report a\tb").Note == "a b", "control characters removed from note");
        Check(ClientLogReportCommand.RedactNote("联系 a@b.com") == "联系 [email]", "note is redacted before Begin");
        Check(ClientLogReportCommand.DescribeRange(30) == "30 分钟" && ClientLogReportCommand.DescribeRange(120) == "2 小时" &&
              ClientLogReportCommand.DescribeRange(1440) == "1 天", "range wording");
    }

    private static void Redaction()
    {
        string R(string s) => ClientLogRedactor.Redact(s);
        Check(R("token=abc123 next") == "token=*** next", "token");
        Check(R("{\"ticket\":\"T-99\"}") == "{\"ticket\":\"***\"}", "json ticket");
        Check(R("sessionId: s1, ok") == "sessionId: ***, ok", "session key variants");
        Check(R("password=hunter2&x=1") == "password=***&x=1", "password");
        Check(R("密码：123456") == "密码：***", "Chinese key with full-width colon");
        Check(R("Authorization: Bearer abc.def") == "Authorization: ***", "authorization header");
        Check(R("mail me at foo.bar@example.com now") == "mail me at [email] now", "email");
        Check(R("tel 13812345678 / +86 13912345678") == "tel [phone] / [phone]", "mainland mobile");
        Check(R("id 12345678901234") == "id 12345678901234", "long ids are not phones");
        Check(R("sha d41d8cd98f00b204e9800998ecf8427e end") == "sha [hex] end", "hex >= 32");
        Check(R("k=QWxhZGRpbjpvcGVuIHNlc2FtZSBzZXNhbWUxMjM0NTY3OA==") == "k=[b64]", "base64 secret");
        string path = "at Assets/FakeFantasyOnline/Runtime/Presentation/ReferenceAssets/ChatUI.cs:57";
        Check(R(path) == path, "stack-trace paths survive (letters-only runs are not secrets)");
        Check(R("session started") == "session started", "plain words are not masked");
    }

    private static void Buffer(string dir)
    {
        DateTime clock = new DateTime(2026, 11, 16, 10, 0, 0, DateTimeKind.Utc);
        var store = new ClientLogFileStore(dir, () => clock, maxTotalBytes: 6000, maxFileBytes: 2000);
        store.Enqueue(clock, ClientLogSeverity.Log, "hello", "ignored stack");
        store.Enqueue(clock.AddSeconds(1), ClientLogSeverity.Warning, "warn line\nsecond line", "at A()\nat B()");
        store.Enqueue(clock.AddSeconds(2), ClientLogSeverity.Exception, "boom", "at C()");
        store.Flush();
        List<ClientLogEntry> all = ClientLogFileStore.ReadEntries(dir, clock.AddMinutes(-1), clock.AddMinutes(1));
        Check(all.Count == 3, "three entries read back, got " + all.Count);
        if (all.Count == 3)
        {
            Check(all[0].Text == "2026-11-16T10:00:00.000Z INFO hello\n", "info header, no stack: " + all[0].Text);
            Check(all[1].Text == "2026-11-16T10:00:01.000Z WARN warn line\n\tsecond line\n\tat A()\n\tat B()\n",
                "warning keeps continuation and stack lines: " + all[1].Text);
            Check(all[2].Severity == ClientLogSeverity.Exception && all[2].Text.Contains("\tat C()"), "exception stack");
            Check(!all[0].Matches(ClientLogReportLevel.Warn) && all[1].Matches(ClientLogReportLevel.Warn) &&
                  !all[1].Matches(ClientLogReportLevel.Error) && all[2].Matches(ClientLogReportLevel.Error) &&
                  all[0].Matches(ClientLogReportLevel.Info), "cumulative level filter");
        }
        Check(ClientLogFileStore.ReadEntries(dir, clock.AddSeconds(2), clock.AddMinutes(1)).Count == 1, "time window filter");

        // Hourly rotation and 24h retention.
        clock = clock.AddHours(1).AddMinutes(1);
        store.Enqueue(clock, ClientLogSeverity.Error, "next hour", null);
        store.Flush();
        Check(Directory.GetFiles(dir, "client-*.log").Length == 2, "rotates after an hour");
        clock = clock.AddHours(25);
        store.Enqueue(clock, ClientLogSeverity.Error, "a day later", null);
        store.Flush();
        string[] left = Directory.GetFiles(dir, "client-*.log");
        Check(left.Length == 2, "files whose last entry is older than 24h are deleted, left " + left.Length);
        Check(ClientLogFileStore.ReadEntries(dir, clock.AddDays(-3), clock).Count == 2, "only the newer two entries remain");

        // Size cap: 2000-byte files, 6000 bytes in total.
        for (int i = 0; i < 200; i++)
        {
            clock = clock.AddSeconds(1);
            store.Enqueue(clock, ClientLogSeverity.Error, "spam " + i + new string('x', 80), null);
            store.Flush();
        }
        long total = 0;
        foreach (string file in Directory.GetFiles(dir, "client-*.log")) total += new FileInfo(file).Length;
        Check(total <= 6000 + 2000, "total kept near the cap (<= cap + one live file), got " + total);
        List<ClientLogEntry> newest = ClientLogFileStore.ReadEntries(dir, clock.AddDays(-3), clock);
        Check(newest.Count > 0 && newest[newest.Count - 1].Text.Contains("spam 199"), "newest entry survives pruning");

        string huge = new string('y', ClientLogFileStore.MaxMessageChars + 10);
        Check(ClientLogFileStore.FormatEntry(clock, ClientLogSeverity.Log, huge, null).Contains("已截断 10 字符"),
            "oversized messages are capped");
        store.Dispose();
    }

    private static string Gunzip(byte[] data)
    {
        using (var input = new GZipStream(new MemoryStream(data), CompressionMode.Decompress))
        using (var reader = new StreamReader(input, Encoding.UTF8))
            return reader.ReadToEnd();
    }

    private static void Builder()
    {
        DateTime now = new DateTime(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc);
        var entries = new List<ClientLogEntry>
        {
            new ClientLogEntry(now.AddMinutes(-40), ClientLogSeverity.Error, "2026-11-16T11:20:00.000Z ERROR too old\n"),
            new ClientLogEntry(now.AddMinutes(-10), ClientLogSeverity.Log, "2026-11-16T11:50:00.000Z INFO chatter\n"),
            new ClientLogEntry(now.AddMinutes(-5), ClientLogSeverity.Warning, "2026-11-16T11:55:00.000Z WARN token=abc\n"),
            new ClientLogEntry(now.AddMinutes(-1), ClientLogSeverity.Error, "2026-11-16T11:59:00.000Z ERROR mail x@y.cn\n"),
        };
        ClientLogReportPackage p = ClientLogReportBuilder.Build(entries, now, ClientLogReportLevel.Warn, 30, "卡住",
            "1.0.7", "macos", new[] { new ClientLogAttachment("Player.log", "pwd=1 line\n") });
        string text = Gunzip(p.Compressed);
        Check(!p.Truncated && p.Entries == 2, "warn 30m keeps two entries");
        Check(!text.Contains("too old") && !text.Contains("chatter"), "outside range / below level dropped");
        Check(text.Contains("token=***") && text.Contains("[email]") && text.Contains("pwd=***"), "entries and attachments redacted");
        Check(text.Contains("版本 1.0.7") && text.Contains("平台 macos") && text.Contains("# 备注 卡住"), "header");
        Check(text.Contains("===== 附件 Player.log"), "attachment section");
        using (SHA256 sha = SHA256.Create())
            Check(Convert.ToBase64String(sha.ComputeHash(p.Compressed)) == Convert.ToBase64String(p.Sha256),
                "sha256 covers the gzip bytes");

        // Truncation keeps the newest part under the cap and marks it.
        var rnd = new Random(7);
        var many = new List<ClientLogEntry>();
        for (int i = 0; i < 4000; i++)
        {
            var sb = new StringBuilder("2026-11-16T11:30:00.000Z ERROR entry-" + i + " ");
            for (int k = 0; k < 120; k++) sb.Append((char)('a' + rnd.Next(26)));
            many.Add(new ClientLogEntry(now.AddMinutes(-30).AddMilliseconds(i * 400), ClientLogSeverity.Error, sb.Append('\n').ToString()));
        }
        const int cap = 64 << 10;
        ClientLogReportPackage t = ClientLogReportBuilder.Build(many, now, ClientLogReportLevel.Error, 60, "", "1.0.7",
            "android", new[] { new ClientLogAttachment("Player.log", new string('z', 5000)) }, cap);
        string tt = Gunzip(t.Compressed);
        Check(t.Truncated && t.Compressed.Length <= cap, "truncated under cap: " + t.Compressed.Length);
        Check(tt.Contains("entry-3999 ") && !tt.Contains("entry-0 "), "newest kept, oldest dropped");
        Check(tt.Contains("[已截断]") && t.OmittedEntries > 0 && t.OmittedAttachments == 1, "marker and counts");
        Check(t.Entries + t.OmittedEntries == 4000, "entry accounting");

        ClientLogReportPackage empty = ClientLogReportBuilder.Build(new List<ClientLogEntry>(), now,
            ClientLogReportLevel.Error, 10, "", "1.0.7", "windows", null);
        Check(Gunzip(empty.Compressed).Contains("没有符合级别的日志") && empty.Compressed.Length > 0, "empty window still uploads a header");
    }

    // Shapes as Unity writes them with ScriptOnly stacks: message, stack, blank line.
    private const string WarnBlock = "Bag full\nUnityEngine.Debug:LogWarning (object)\nBag:Add () (at Assets/Bag.cs:10)\n\n";
    private const string ErrorBlock = "Load failed\nUnityEngine.Debug:LogError (object)\nLoader:Run () (at Assets/Loader.cs:3)\n\n";
    private const string LogBlock = "Entered map 3\nUnityEngine.Debug:Log (object)\nMap:Enter () (at Assets/Map.cs:7)\n\n";
    private const string ExceptionBlock = "NullReferenceException: Object reference not set to an instance of an object\n  at Foo.Bar () [0x00000] in <abc>:0\n\n";
    private const string EngineBlock = "Initialize engine version: 6000.4.9f1\nGfxDevice: creating device client\n\n";

    private static void PlayerLog(string dir)
    {
        string Keep(string text, ClientLogReportLevel level) => PlayerLogFilter.Filter(text, level, out _, out _);
        string all = EngineBlock + LogBlock + WarnBlock + ErrorBlock + ExceptionBlock;
        string warn = PlayerLogFilter.Filter(all, ClientLogReportLevel.Warn, out int kept, out int dropped);
        Check(warn == WarnBlock + ErrorBlock + ExceptionBlock && kept == 3 && dropped == 2,
            "warn keeps warning/error/exception blocks, drops log and level-less engine lines: " + warn);
        Check(Keep(all, ClientLogReportLevel.Error) == ErrorBlock + ExceptionBlock, "error keeps errors and exceptions only");
        Check(Keep(all, ClientLogReportLevel.Info) == all, "all keeps every block, engine output included");
        Check(Keep("Crash!!!\nReceived signal SIGSEGV\n\n", ClientLogReportLevel.Error).Contains("SIGSEGV"), "native crash banner is an error");
        Check(Keep("x\r\nUnityEngine.Debug:LogWarning(Object)\r\n\r\n", ClientLogReportLevel.Warn).Contains("LogWarning"),
            "CRLF and the older frame spelling are recognised");
        Check(Keep("System.InvalidOperationException\n\n", ClientLogReportLevel.Error).Length > 0, "bare exception header line");
        Check(Keep("Warning: low memory\n\n", ClientLogReportLevel.Warn).Length == 0, "free text without a frame has no level");

        var points = new PlayerLogCheckpoints();
        DateTime t0 = new DateTime(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc);
        Check(points.StartOffset(t0) == 0, "no samples => whole file");
        points.Record(t0, 100);
        points.Record(t0.AddSeconds(30), 250);
        points.Record(t0.AddSeconds(60), 400);
        Check(points.StartOffset(t0.AddSeconds(-5)) == 0 && points.StartOffset(t0.AddSeconds(45)) == 250 &&
              points.StartOffset(t0.AddMinutes(5)) == 400, "offset = length at the latest sample not after since");
        points.Record(t0.AddSeconds(10), 999);
        Check(points.Count == 3, "out-of-order samples ignored");
        points.Record(t0.AddSeconds(90), 50);
        Check(points.Count == 1 && points.StartOffset(t0.AddSeconds(45)) == 0, "a shorter file voids older offsets");

        Directory.CreateDirectory(dir);
        string current = Path.Combine(dir, PlayerLogFilter.CurrentName);
        string old = "old line\n" + ErrorBlock;
        File.WriteAllText(current, old);
        var cps = new PlayerLogCheckpoints();
        cps.Record(t0, new FileInfo(current).Length);
        File.AppendAllText(current, LogBlock + WarnBlock);
        ClientLogAttachment cur = PlayerLogFilter.ReadCurrent(current, t0.AddSeconds(10), ClientLogReportLevel.Warn, cps, 1 << 20);
        Check(cur != null && cur.Text == WarnBlock && cur.Scope.Contains("检查点") && cur.Scope.Contains("保留 1 段"),
            "Player.log cut at the checkpoint offset, then by level: " + cur?.Text + " | " + cur?.Scope);
        ClientLogAttachment wide = PlayerLogFilter.ReadCurrent(current, t0.AddSeconds(-10), ClientLogReportLevel.Warn, cps, 1 << 20);
        Check(wide.Text == "old line\n" + ErrorBlock + WarnBlock,
            "a range older than the first sample reads the whole session; an engine line glued to a message follows it");
        ClientLogAttachment tail = PlayerLogFilter.ReadCurrent(current, t0.AddSeconds(-10), ClientLogReportLevel.Info, null, 40);
        Check(tail.Scope.Contains("末尾") && tail.Scope.Contains("未按时间") && !tail.Text.StartsWith("ld line"),
            "byte cap starts at a full line and is reported");
        ClientLogAttachment none = PlayerLogFilter.ReadCurrent(current, t0.AddSeconds(10), ClientLogReportLevel.Error, cps, 1 << 20);
        Check(none.Text.Contains("没有符合条件"), "an emptied section still says it was filtered");
        Check(PlayerLogFilter.ReadCurrent(Path.Combine(dir, "missing.log"), t0, ClientLogReportLevel.Warn, cps, 1 << 20) == null,
            "missing Player.log is skipped");

        string prev = Path.Combine(dir, PlayerLogFilter.PreviousName);
        File.WriteAllText(prev, LogBlock + ErrorBlock);
        DateTime ended = DateTime.UtcNow.AddHours(-3);
        File.SetLastWriteTimeUtc(prev, ended);
        ClientLogAttachment stale = PlayerLogFilter.ReadPrevious(prev, ended.AddMinutes(30), ClientLogReportLevel.Warn, 1 << 20);
        Check(stale.Text.Contains("整份略去") && !stale.Text.Contains("Load failed"), "previous session ended before the range is left out");
        ClientLogAttachment recent = PlayerLogFilter.ReadPrevious(prev, ended.AddMinutes(-30), ClientLogReportLevel.Warn, 1 << 20);
        Check(recent.Text == ErrorBlock && recent.Scope.Contains("不再按时间细分"), "previous session inside the range is level filtered");

        DateTime now = t0.AddMinutes(1);
        ClientLogReportPackage p = ClientLogReportBuilder.Build(new List<ClientLogEntry>(), now, ClientLogReportLevel.Warn, 30, "",
            "1.0.7", "macos", new[] { cur });
        string text = Gunzip(p.Compressed);
        Check(text.Contains("===== 附件 Player.log，" + cur.Scope + " =====") && text.Contains("Bag full"),
            "section header states how the attachment was selected");
        Check(new ClientLogAttachment("x", "y").Scope == ClientLogAttachment.UnfilteredScope, "default scope says unfiltered");
    }

    private static void Codec()
    {
        byte[] gz = { 1, 2, 3, 4, 5 };
        byte[] sha = new byte[32];
        for (int i = 0; i < 32; i++) sha[i] = (byte)i;
        var upload = new ClientLogUpload(1, 30, true, gz, sha, "卡", "1.0.7", "macos");
        byte[] begin = PrivateServerClientLogCodec.EncodeBegin(upload);
        var expected = new List<byte> { 1, 30, 0, 1, 5, 0, 0, 0 };
        expected.AddRange(sha);
        expected.AddRange(new byte[] { 3, 0, 0xe5, 0x8d, 0xa1 });
        expected.AddRange(new byte[] { 5, 0 }); expected.AddRange(Encoding.ASCII.GetBytes("1.0.7"));
        expected.AddRange(new byte[] { 5, 0 }); expected.AddRange(Encoding.ASCII.GetBytes("macos"));
        Check(begin.Length == expected.Count, "begin length " + begin.Length);
        for (int i = 0; i < Math.Min(begin.Length, expected.Count); i++)
            Check(begin[i] == expected[i], "begin byte " + i);

        bool threw = false;
        try { PrivateServerClientLogCodec.EncodeBegin(new ClientLogUpload(0, 10, false, gz, sha, new string('a', 81), "", "")); }
        catch (ArgumentException) { threw = true; }
        Check(threw, "note > 80 runes rejected before sending");
        threw = false;
        try { PrivateServerClientLogCodec.EncodeBegin(new ClientLogUpload(0, 10, false, gz, sha, "", new string('v', 65), "")); }
        catch (ArgumentException) { threw = true; }
        Check(threw, "version > 64 bytes rejected");
        foreach (int range in new[] { 0, 1441 })
        {
            threw = false;
            try { new ClientLogUpload(0, range, false, gz, sha, "", "", ""); } catch (ArgumentOutOfRangeException) { threw = true; }
            Check(threw, "range " + range + " rejected");
        }
        threw = false;
        try { new ClientLogUpload(0, 10, false, new byte[(2 << 20) + 1], sha, "", "", ""); } catch (ArgumentException) { threw = true; }
        Check(threw, "compressed > 2MB rejected");

        byte[] data = new byte[300 << 10];
        byte[] chunk = PrivateServerClientLogCodec.EncodeChunk(256 << 10, data, 256 << 10, data.Length - (256 << 10));
        Check(chunk.Length == 8 + (44 << 10) && chunk[0] == 0 && chunk[1] == 0 && chunk[2] == 4 && chunk[3] == 0 &&
              chunk[4] == 0 && chunk[5] == 0xb0 && chunk[6] == 0 && chunk[7] == 0, "chunk offset/len little endian");
        threw = false;
        try { PrivateServerClientLogCodec.EncodeChunk(0, data, 0, (256 << 10) + 1); } catch (ArgumentOutOfRangeException) { threw = true; }
        Check(threw, "chunk > 256KB rejected");
        Check(PrivateServerClientLogCodec.EncodeEnd().Length == 0, "end is empty");

        byte[] result = { 1, 14, 0 };
        var r = new List<byte>(result);
        r.AddRange(Encoding.ASCII.GetBytes("R20261116-0042"));
        byte[] msg = Encoding.UTF8.GetBytes("已保存");
        r.Add((byte)msg.Length); r.Add(0); r.AddRange(msg);
        ClientLogUploadReceipt receipt = PrivateServerClientLogCodec.DecodeResult(r.ToArray());
        Check(receipt.Status == ClientLogUploadReceipt.Stored && receipt.ReportNo == "R20261116-0042" &&
              receipt.Message == "已保存", "decode 0x8077");
        foreach (byte[] bad in new[] { new byte[] { 0, 0 }, new byte[] { 0, 5, 0, 1, 0, 0 }, new byte[] { 0, 0, 0, 0, 0, 9 } })
        {
            threw = false;
            try { PrivateServerClientLogCodec.DecodeResult(bad); } catch (InvalidDataException) { threw = true; }
            Check(threw, "malformed result rejected (" + bad.Length + " bytes)");
        }
        Check(ClientLogUploadReceipt.Ready == 0 && ClientLogUploadReceipt.NotAllowed == 2 && ClientLogUploadReceipt.Disabled == 9,
            "status constants match the frozen table");
    }

    private static void Sources(string runtime)
    {
        string Read(string relative) => File.ReadAllText(Path.Combine(runtime, relative));
        string wire = Read("Protocol/WireContracts.cs");
        Check(wire.Contains("ClientLogBeginRequest = 0x10a0;") && wire.Contains("ClientLogChunkRequest = 0x10a1;") &&
              wire.Contains("ClientLogEndRequest = 0x10a2;") && wire.Contains("ClientLogResult = 0x8077;"), "opcodes");

        string sending = Read("Presentation/ReferenceAssets/ChatUI.Sending.cs");
        int report = sending.IndexOf("TryHandleReportCommand(text)", StringComparison.Ordinal);
        int gm = sending.IndexOf("GmCmdForIndependentRuntime(", StringComparison.Ordinal);
        int team = sending.IndexOf("\"/teamdiag\"", StringComparison.Ordinal);
        Check(report > team && report < gm, "/report intercepted after /team and before GmCmd");

        string ui = Read("Presentation/ReferenceAssets/ChatUI.Report.cs");
        Check(ui.Contains("\"未开通日志上报，请联系GM\""), "whitelist hint text");
        Check(ui.Contains("Task.Run(") && ui.Contains("GUIUtility.systemCopyBuffer"), "off-main-thread build, number copied");
        Check(ui.Contains("PlayerLogFilter.ReadCurrent(playerLog, since, level, checkpoints,") &&
              ui.Contains("PlayerLogFilter.ReadPrevious(") && ui.Contains("ReadAttachments(playerLog, checkpoints, since, request.Level)"),
            "desktop Player.log attachments are filtered by the requested level and range");
        string capture = Read("Presentation/ReferenceAssets/ClientLogCapture.cs");
        Check(capture.Contains("consoleLogPath") && capture.Contains("isMobilePlatform") && capture.Contains("checkpoints.Record(DateTime.UtcNow, file.Length)"),
            "desktop-only Player.log length sampling");

        string gateway = Read("Protocol/PrivateServerGateway.ClientLogReport.cs");
        int ready = gateway.IndexOf("first.Status != ClientLogUploadReceipt.Ready", StringComparison.Ordinal);
        int firstChunk = gateway.IndexOf("ClientLogChunkRequest", StringComparison.Ordinal);
        Check(ready > 0 && ready < firstChunk, "chunks only after status 0 (Ready)");
        Check(gateway.Contains("offset += ClientLogUpload.MaxChunkBytes"), "offset equals bytes already sent");
        string dispatch = Read("Protocol/PrivateServerGateway.cs");
        Check(dispatch.Split(new[] { "if (TryReceiveClientLogPacket(opcode, payload)) return;" }, StringSplitOptions.None).Length == 3,
            "0x8077 consumed on both dispatch routes");
        Check(Read("Presentation/ReferenceAssets/ClientLogCapture.cs").Contains("logMessageReceivedThreaded"), "threaded hook");
    }
}
