using System;
using System.IO;
using System.Text;
using FakeFantasyOnline.Application;

namespace FakeFantasyOnline.Protocol
{
/// <summary>
/// /report wire codec, frozen in server/docs/protocol/dash-and-client-log-v1.md. Integers are
/// little endian, <c>str</c> is a u16 byte length followed by UTF-8.
/// <list type="bullet">
/// <item>0x10a0 Begin: <c>level u8 | rangeMinutes u16 | flags u8 | total u32 | sha256[32] | note str | version str | platform str</c></item>
/// <item>0x10a1 Chunk: <c>offset u32 | len u32 | bytes[len]</c></item>
/// <item>0x10a2 End: empty</item>
/// <item>0x8077 Result: <c>status u8 | reportNo str | message str</c></item>
/// </list>
/// The encoder enforces the same structural limits the server's DecodeClientLogBegin rejects,
/// so a malformed request fails here instead of costing a round trip.
/// </summary>
internal static class PrivateServerClientLogCodec
{
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

    public static byte[] EncodeBegin(ClientLogUpload upload)
    {
        if (upload == null) throw new ArgumentNullException(nameof(upload));
        if (CountRunes(upload.Note) > ClientLogUpload.MaxNoteRunes)
            throw new ArgumentException("Note exceeds 80 characters.", nameof(upload));
        byte[] note = Utf8.GetBytes(upload.Note);
        byte[] version = Utf8.GetBytes(upload.Version);
        byte[] platform = Utf8.GetBytes(upload.Platform);
        if (version.Length > ClientLogUpload.MaxVersionBytes)
            throw new ArgumentException("Version exceeds 64 bytes.", nameof(upload));
        if (platform.Length > ClientLogUpload.MaxPlatformBytes)
            throw new ArgumentException("Platform exceeds 32 bytes.", nameof(upload));

        var stream = new MemoryStream(48 + note.Length + version.Length + platform.Length);
        stream.WriteByte(upload.Level);
        U16(stream, upload.RangeMinutes);
        stream.WriteByte(upload.Truncated ? ClientLogUpload.FlagTruncated : (byte)0);
        U32(stream, (uint)upload.Compressed.Length);
        stream.Write(upload.Sha256, 0, 32);
        Str(stream, note);
        Str(stream, version);
        Str(stream, platform);
        return stream.ToArray();
    }

    public static byte[] EncodeChunk(int offset, byte[] data, int start, int count)
    {
        if (data == null) throw new ArgumentNullException(nameof(data));
        if (count < 1 || count > ClientLogUpload.MaxChunkBytes || start < 0 || start + count > data.Length)
            throw new ArgumentOutOfRangeException(nameof(count));
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
        byte[] payload = new byte[8 + count];
        Put(payload, 0, (uint)offset);
        Put(payload, 4, (uint)count);
        Buffer.BlockCopy(data, start, payload, 8, count);
        return payload;
    }

    public static byte[] EncodeEnd() => new byte[0];

    public static ClientLogUploadReceipt DecodeResult(byte[] payload)
    {
        if (payload == null || payload.Length < 5)
            throw new InvalidDataException("The server sent an invalid client-log result packet.");
        int position = 1;
        string reportNo = ReadStr(payload, ref position);
        string message = ReadStr(payload, ref position);
        if (position != payload.Length)
            throw new InvalidDataException("The server sent an invalid client-log result packet.");
        return new ClientLogUploadReceipt(payload[0], reportNo, message);
    }

    /// <summary>Unicode scalar count, i.e. Go's len([]rune(s)) used by the server.</summary>
    public static int CountRunes(string text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int runes = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
            runes++;
        }
        return runes;
    }

    private static string ReadStr(byte[] b, ref int position)
    {
        if (position + 2 > b.Length)
            throw new InvalidDataException("The server sent an invalid client-log result packet.");
        int length = b[position] | (b[position + 1] << 8);
        position += 2;
        if (position + length > b.Length)
            throw new InvalidDataException("The server sent an invalid client-log result packet.");
        string value = Encoding.UTF8.GetString(b, position, length);
        position += length;
        return value;
    }

    private static void Str(Stream stream, byte[] utf8)
    {
        if (utf8.Length > ushort.MaxValue) throw new ArgumentException("String too long.");
        U16(stream, utf8.Length);
        stream.Write(utf8, 0, utf8.Length);
    }

    private static void U16(Stream s, int v)
    {
        s.WriteByte((byte)v);
        s.WriteByte((byte)(v >> 8));
    }

    private static void U32(Stream s, uint v)
    {
        s.WriteByte((byte)v);
        s.WriteByte((byte)(v >> 8));
        s.WriteByte((byte)(v >> 16));
        s.WriteByte((byte)(v >> 24));
    }

    private static void Put(byte[] b, int o, uint v)
    {
        b[o] = (byte)v;
        b[o + 1] = (byte)(v >> 8);
        b[o + 2] = (byte)(v >> 16);
        b[o + 3] = (byte)(v >> 24);
    }
}
}
