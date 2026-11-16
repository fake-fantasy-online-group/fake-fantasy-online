using System;
using System.Threading;
using System.Threading.Tasks;
using FakeFantasyOnline.Foundation;

namespace FakeFantasyOnline.Application
{
/// <summary>
/// /report upload capability (0x10a0 Begin / 0x10a1 Chunk / 0x10a2 End, result 0x8077), frozen in
/// server/docs/protocol/dash-and-client-log-v1.md. The implementation owns the whole exchange:
/// Begin, wait for status 0 (Ready), ordered chunks, End, then the final status.
/// </summary>
public interface IClientLogReportCommands
{
    Task<Result<ClientLogUploadReceipt>> UploadClientLogAsync(
        ClientLogUpload upload, CancellationToken cancellationToken);
}

/// <summary>One prepared upload: gzip bytes plus the Begin metadata.</summary>
public sealed class ClientLogUpload
{
    public const int MaxCompressedBytes = 2 << 20;
    public const int MaxChunkBytes = 256 << 10;
    public const int MaxRangeMinutes = 24 * 60;
    public const int MaxNoteRunes = 80;
    public const int MaxVersionBytes = 64;
    public const int MaxPlatformBytes = 32;
    public const byte FlagTruncated = 1;

    public ClientLogUpload(byte level, int rangeMinutes, bool truncated, byte[] compressed,
        byte[] sha256, string note, string version, string platform)
    {
        if (level > 2) throw new ArgumentOutOfRangeException(nameof(level));
        if (rangeMinutes < 1 || rangeMinutes > MaxRangeMinutes)
            throw new ArgumentOutOfRangeException(nameof(rangeMinutes));
        if (compressed == null || compressed.Length == 0 || compressed.Length > MaxCompressedBytes)
            throw new ArgumentException("Compressed log must be 1..2MB.", nameof(compressed));
        if (sha256 == null || sha256.Length != 32)
            throw new ArgumentException("SHA-256 must be 32 bytes.", nameof(sha256));
        Level = level;
        RangeMinutes = rangeMinutes;
        Truncated = truncated;
        Compressed = compressed;
        Sha256 = sha256;
        Note = note ?? string.Empty;
        Version = version ?? string.Empty;
        Platform = platform ?? string.Empty;
    }

    public byte Level { get; }
    public int RangeMinutes { get; }
    public bool Truncated { get; }
    public byte[] Compressed { get; }
    public byte[] Sha256 { get; }
    public string Note { get; }
    public string Version { get; }
    public string Platform { get; }
}

/// <summary>Decoded 0x8077 ClientLogResult.</summary>
public sealed class ClientLogUploadReceipt
{
    public const byte Ready = 0;
    public const byte Stored = 1;
    public const byte NotAllowed = 2;
    public const byte NotInGame = 3;
    public const byte TooLarge = 4;
    public const byte BadRequest = 5;
    public const byte Checksum = 6;
    public const byte Expired = 7;
    public const byte ServerError = 8;
    public const byte Disabled = 9;

    public ClientLogUploadReceipt(byte status, string reportNo, string message)
    {
        Status = status;
        ReportNo = reportNo ?? string.Empty;
        Message = message ?? string.Empty;
    }

    public byte Status { get; }
    public string ReportNo { get; }
    public string Message { get; }
}
}
