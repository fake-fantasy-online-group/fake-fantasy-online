using System;
using System.IO;
using System.Threading;
using FakeFantasyOnline.Foundation;
using UnityEngine;

namespace FakeFantasyOnline.Presentation.ReferenceAssets
{
/// <summary>
/// Installs the /report log buffer as early as possible (SubsystemRegistration, before the first
/// scene) on every platform: Application.logMessageReceivedThreaded feeds
/// <see cref="ClientLogFileStore"/> under persistentDataPath/logs (Windows
/// …/LocalLow/&lt;company&gt;/&lt;product&gt;/logs, macOS ~/Library/Application Support/…/logs,
/// Android Android/data/&lt;package&gt;/files/logs). The callback only formats and queues; the
/// file writes happen on the store's background thread.
/// </summary>
internal static class ClientLogCapture
{
    private const int PlayerLogSampleMs = 30_000;
    private static ClientLogFileStore store;
    private static string playerLogPath;
    private static PlayerLogCheckpoints playerLogCheckpoints;
    private static Timer playerLogSampler;

    internal static string Directory => store?.Directory;

    /// <summary>Desktop players only: the live Player.log path (null in the editor and on mobile).</summary>
    internal static string PlayerLogPath => playerLogPath;

    /// <summary>Player.log length samples that let /report cut the untimed file by time.</summary>
    internal static PlayerLogCheckpoints PlayerLogCheckpoints => playerLogCheckpoints;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Install()
    {
        Shutdown(); // play-mode reentry without a domain reload
        try
        {
            string directory = Path.Combine(UnityEngine.Application.persistentDataPath, "logs");
            store = new ClientLogFileStore(directory);
            store.Start();
            UnityEngine.Application.logMessageReceivedThreaded += OnLog;
            UnityEngine.Application.quitting += Shutdown;
        }
        catch (Exception)
        {
            store = null; // never let diagnostics break startup
        }
        StartPlayerLogSampling();
    }

    // Player.log has no timestamps; sampling its length every 30s (first sample now) maps a
    // /report time range to a byte offset. consoleLogPath is read here, on the main thread.
    private static void StartPlayerLogSampling()
    {
        try
        {
            if (UnityEngine.Application.isEditor || UnityEngine.Application.isMobilePlatform) return;
            string path = UnityEngine.Application.consoleLogPath;
            if (string.IsNullOrEmpty(path)) return;
            playerLogPath = path;
            playerLogCheckpoints = new PlayerLogCheckpoints();
            SamplePlayerLog(null);
            playerLogSampler = new Timer(SamplePlayerLog, null, PlayerLogSampleMs, PlayerLogSampleMs);
        }
        catch (Exception)
        {
            playerLogPath = null;
            playerLogCheckpoints = null;
        }
    }

    private static void SamplePlayerLog(object state)
    {
        string path = playerLogPath;
        PlayerLogCheckpoints checkpoints = playerLogCheckpoints;
        if (path == null || checkpoints == null) return;
        try
        {
            var file = new FileInfo(path);
            if (file.Exists) checkpoints.Record(DateTime.UtcNow, file.Length);
        }
        catch (Exception)
        {
        }
    }

    private static void OnLog(string message, string stackTrace, LogType type)
    {
        ClientLogFileStore target = store;
        if (target == null) return;
        try
        {
            target.Enqueue(DateTime.UtcNow, (ClientLogSeverity)(int)type, message, stackTrace);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>Writes the queue out so a report includes the lines logged just before it.</summary>
    internal static void Flush() => store?.Flush();

    private static void Shutdown()
    {
        UnityEngine.Application.logMessageReceivedThreaded -= OnLog;
        UnityEngine.Application.quitting -= Shutdown;
        playerLogSampler?.Dispose();
        playerLogSampler = null;
        playerLogPath = null;
        playerLogCheckpoints = null;
        ClientLogFileStore previous = store;
        store = null;
        try
        {
            previous?.Dispose();
        }
        catch (Exception)
        {
        }
    }
}
}
