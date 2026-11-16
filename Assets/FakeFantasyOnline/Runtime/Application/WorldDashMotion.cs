using System;

namespace FakeFantasyOnline.Application
{
/// <summary>
/// Client-side interpolation of one server-authored same-map displacement (SCEntityDash 0x8078,
/// server/docs/protocol/dash-and-client-log-v1.md).
/// </summary>
/// <remarks>
/// The server has already moved the entity to (ToX, ToY) when the packet is sent; this type only
/// decides where the sprite is drawn while it catches up. The motion is time based (absolute start
/// plus duration), so a frame that skips the owner's movement step simply lands further along the
/// curve instead of stretching the dash. A zero duration, a non-finite input or a displacement of at
/// most <see cref="SnapDistance"/> pixels is applied as the legacy instant correction.
/// The duration is clamped into the frozen 150-250 ms design window.
/// </remarks>
public sealed class WorldDashMotion
{
    public const int MinDurationMs = 150;
    public const int MaxDurationMs = 250;
    public const float SnapDistance = 2f;
    public const int AfterimageCount = 3;

    public bool Active { get; private set; }
    public float FromX { get; private set; }
    public float FromY { get; private set; }
    public float ToX { get; private set; }
    public float ToY { get; private set; }
    public float StartTime { get; private set; }
    public float DurationSeconds { get; private set; }
    private int afterimagesTaken;

    /// <summary>0 means "snap"; any positive wire value is clamped into [150, 250].</summary>
    public static int ClampDurationMs(int durationMs)
    {
        if (durationMs <= 0) return 0;
        return Math.Min(Math.Max(durationMs, MinDurationMs), MaxDurationMs);
    }

    /// <summary>Starts a dash. Returns false when the caller must snap to (toX, toY) instead.</summary>
    public bool Begin(float fromX, float fromY, float toX, float toY, int durationMs, float now)
    {
        ToX = toX;
        ToY = toY;
        FromX = fromX;
        FromY = fromY;
        afterimagesTaken = 0;
        int clamped = ClampDurationMs(durationMs);
        float dx = toX - fromX;
        float dy = toY - fromY;
        bool finite = !float.IsNaN(fromX) && !float.IsNaN(fromY) && !float.IsInfinity(fromX) &&
                      !float.IsInfinity(fromY) && !float.IsNaN(toX) && !float.IsNaN(toY) &&
                      !float.IsInfinity(toX) && !float.IsInfinity(toY) &&
                      !float.IsNaN(now) && !float.IsInfinity(now);
        if (clamped == 0 || !finite || dx * dx + dy * dy <= SnapDistance * SnapDistance)
        {
            Active = false;
            return false;
        }

        StartTime = now;
        DurationSeconds = clamped / 1000f;
        Active = true;
        return true;
    }

    /// <summary>Linear progress in [0, 1].</summary>
    public float Progress(float now)
    {
        if (!Active) return 1f;
        float t = (now - StartTime) / DurationSeconds;
        if (float.IsNaN(t) || t < 0f) return 0f;
        return t > 1f ? 1f : t;
    }

    /// <summary>Cubic ease-out: a fast launch that settles onto the server position.</summary>
    public static float Ease(float t)
    {
        if (t <= 0f) return 0f;
        if (t >= 1f) return 1f;
        float u = 1f - t;
        return 1f - u * u * u;
    }

    /// <summary>
    /// Samples the drawn position. Returns true while the dash is still running after this
    /// sample; on the final sample the exact target is returned and the motion deactivates.
    /// </summary>
    public bool Step(float now, out float x, out float y)
    {
        if (!Active)
        {
            x = ToX;
            y = ToY;
            return false;
        }

        float t = Progress(now);
        if (t >= 1f)
        {
            Active = false;
            x = ToX;
            y = ToY;
            return false;
        }

        float e = Ease(t);
        x = FromX + (ToX - FromX) * e;
        y = FromY + (ToY - FromY) * e;
        return true;
    }

    /// <summary>
    /// True once per afterimage slot: slots are spread over the first 80% of the dash
    /// (0, 0.4, 0.8 for three), so the trail never trails past the landing point.
    /// </summary>
    public bool TakeAfterimage(float now)
    {
        if (!Active || afterimagesTaken >= AfterimageCount) return false;
        float due = afterimagesTaken * (0.8f / (AfterimageCount - 1));
        if (Progress(now) + 1e-4f < due) return false;
        afterimagesTaken++;
        return true;
    }

    /// <summary>Stops interpolating; the caller decides whether to land on ToX/ToY.</summary>
    public void Cancel() => Active = false;

    /// <summary>Screen-space octant 0..7 of the whole displacement (atan2 of world dy, dx).</summary>
    public int FacingOctant
    {
        get
        {
            double angle = Math.Atan2(ToY - FromY, ToX - FromX) * (180.0 / Math.PI);
            int oct = (int)Math.Round(angle / 45.0, MidpointRounding.ToEven);
            return ((oct % 8) + 8) % 8;
        }
    }
}

/// <summary>Receive owner for 0x8078. Owners without it get the decoded packet as a legacy Snap.</summary>
public interface IEntityDashReceiveOwner
{
    void ReceiveEntityDash(int id, int x, int y, int dir, int durationMs);
}
}
