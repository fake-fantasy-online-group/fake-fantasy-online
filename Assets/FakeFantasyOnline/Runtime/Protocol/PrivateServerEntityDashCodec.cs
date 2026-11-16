using System.IO;

namespace FakeFantasyOnline.Protocol
{
/// <summary>Decoded 0x8078 SCEntityDash.</summary>
internal readonly struct EntityDashState
{
    public EntityDashState(int id, int x, int y, byte dir, ushort durationMs)
    {
        Id = id;
        X = x;
        Y = y;
        Dir = dir;
        DurationMs = durationMs;
    }

    public int Id { get; }
    public int X { get; }
    public int Y { get; }
    public byte Dir { get; }
    public ushort DurationMs { get; }
}

/// <summary>
/// 0x8078 codec (server/docs/protocol/dash-and-client-log-v1.md): 17 bytes including the opcode,
/// i.e. a fixed 15-byte payload <c>id i32 | x i32 | y i32 | dir u8 | durationMS u16</c>, little
/// endian. Only sessions that announced capability bit 1 &lt;&lt; 8 receive it.
/// </summary>
internal static class PrivateServerEntityDashCodec
{
    public const int PayloadBytes = 15;

    public static EntityDashState Decode(byte[] payload)
    {
        if (payload == null || payload.Length != PayloadBytes)
            throw new InvalidDataException("The server sent an invalid entity-dash packet.");
        return new EntityDashState(
            I32(payload, 0), I32(payload, 4), I32(payload, 8), payload[12],
            (ushort)(payload[13] | (payload[14] << 8)));
    }

    /// <summary>
    /// The exact legacy 0x8018 Snap a capability-less session receives for the same event
    /// (<c>id i32 | speed i32 = -1 | count u8 = 1 | x i32 | y i32</c>). Used when the bound
    /// receive owner cannot interpolate, so the entity still lands on the server position.
    /// </summary>
    public static byte[] ToLegacySnapPath(EntityDashState dash)
    {
        byte[] path = new byte[17];
        Put(path, 0, dash.Id);
        Put(path, 4, -1);
        path[8] = 1;
        Put(path, 9, dash.X);
        Put(path, 13, dash.Y);
        return path;
    }

    private static int I32(byte[] b, int o) =>
        b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);

    private static void Put(byte[] b, int o, int v)
    {
        b[o] = (byte)v;
        b[o + 1] = (byte)(v >> 8);
        b[o + 2] = (byte)(v >> 16);
        b[o + 3] = (byte)(v >> 24);
    }
}
}
