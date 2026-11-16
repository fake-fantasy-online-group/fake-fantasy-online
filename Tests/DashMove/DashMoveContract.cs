using System;
using System.IO;
using FakeFantasyOnline.Application;
using FakeFantasyOnline.Protocol;

// Same-map dash (0x8078) contract: wire decode, legacy Snap fallback, interpolation and the
// source-level integration guards (capability bit, dispatch order, input/report locks).
internal static class DashMoveContract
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

    private static bool Near(float a, float b, float eps = 0.01f) => Math.Abs(a - b) <= eps;

    private static int Main(string[] args)
    {
        string root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
        Codec();
        Motion();
        Sources(Path.Combine(root, "Assets/FakeFantasyOnline/Runtime"));
        Console.WriteLine(failures == 0 ? "PASS dash-move contract" : failures + " failure(s)");
        return failures == 0 ? 0 : 1;
    }

    private static void Codec()
    {
        // Exactly the server's EntityDash(id=0x01020304, x=1234, y=-5, dir=7, 200ms) minus the opcode.
        byte[] payload = { 4, 3, 2, 1, 0xd2, 4, 0, 0, 0xfb, 0xff, 0xff, 0xff, 7, 200, 0 };
        EntityDashState dash = PrivateServerEntityDashCodec.Decode(payload);
        Check(dash.Id == 0x01020304 && dash.X == 1234 && dash.Y == -5 && dash.Dir == 7 && dash.DurationMs == 200,
            "decode little-endian 15-byte payload");
        byte[] big = { 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xff, 0xff };
        Check(PrivateServerEntityDashCodec.Decode(big).DurationMs == 65535, "duration is u16");
        foreach (int length in new[] { 0, 14, 16, 17 })
        {
            bool threw = false;
            try { PrivateServerEntityDashCodec.Decode(new byte[length]); }
            catch (InvalidDataException) { threw = true; }
            Check(threw, "reject payload length " + length);
        }
        bool nullThrew = false;
        try { PrivateServerEntityDashCodec.Decode(null); } catch (InvalidDataException) { nullThrew = true; }
        Check(nullThrew, "reject null payload");

        byte[] snap = PrivateServerEntityDashCodec.ToLegacySnapPath(dash);
        byte[] expected = { 4, 3, 2, 1, 0xff, 0xff, 0xff, 0xff, 1, 0xd2, 4, 0, 0, 0xfb, 0xff, 0xff, 0xff };
        Check(snap.Length == expected.Length, "legacy snap length 17");
        for (int i = 0; i < expected.Length && i < snap.Length; i++)
            Check(snap[i] == expected[i], "legacy snap byte " + i + " (id | speed -1 | count 1 | x | y)");
    }

    private static void Motion()
    {
        Check(WorldDashMotion.ClampDurationMs(0) == 0 && WorldDashMotion.ClampDurationMs(-3) == 0, "0/neg duration snaps");
        Check(WorldDashMotion.ClampDurationMs(1) == 150 && WorldDashMotion.ClampDurationMs(200) == 200 &&
              WorldDashMotion.ClampDurationMs(65535) == 250, "duration clamped to 150..250");

        var motion = new WorldDashMotion();
        Check(!motion.Begin(100, 100, 400, 100, 0, 10f) && !motion.Active, "zero duration => snap");
        Check(!motion.Begin(100, 100, 101, 101, 200, 10f), "<=2px => snap");
        Check(!motion.Begin(float.NaN, 0, 10, 10, 200, 10f), "NaN => snap");

        Check(motion.Begin(100, 200, 400, 200, 200, 10f) && motion.Active, "begin dash");
        Check(motion.Step(10f, out float x0, out float y0) && Near(x0, 100) && Near(y0, 200), "t=0 at start");
        Check(motion.Step(10.1f, out float xm, out _) && Near(xm, 100 + 300 * 0.875f, 0.1f), "t=0.5 cubic ease-out (87.5%)");
        float previous = xm;
        bool monotonic = true;
        for (float t = 10.1f; t < 10.2f; t += 0.01f)
        {
            motion.Step(t, out float xt, out _);
            if (xt + 1e-3f < previous) monotonic = false;
            previous = xt;
        }
        Check(monotonic, "monotonic progress");
        Check(!motion.Step(10.2001f, out float x1, out float y1) && Near(x1, 400) && Near(y1, 200) && !motion.Active,
            "lands exactly on the server point and deactivates");
        Check(!motion.Step(11f, out float x2, out _) && Near(x2, 400), "inactive step returns target");

        // A skipped frame jumps along the curve instead of stretching the dash.
        motion.Begin(0, 0, 0, 500, 150, 0f);
        Check(!motion.Step(5f, out _, out float late) && Near(late, 500), "late frame lands immediately");

        // Afterimages: slots at 0, 0.4, 0.8 of the dash, each once.
        motion.Begin(0, 0, 300, 0, 250, 0f);
        int taken = 0;
        for (float t = 0f; t <= 0.25f; t += 0.01f) if (motion.TakeAfterimage(t)) taken++;
        Check(taken == WorldDashMotion.AfterimageCount, "three afterimages per dash, got " + taken);
        motion.Begin(0, 0, 300, 0, 250, 0f);
        Check(motion.TakeAfterimage(0f) && !motion.TakeAfterimage(0f), "slot 0 taken once at start");

        motion.Begin(0, 0, 300, 0, 200, 0f);
        Check(motion.FacingOctant == 0, "east octant 0");
        motion.Begin(0, 0, 0, 300, 200, 0f);
        Check(motion.FacingOctant == 2, "+y octant 2");
        motion.Begin(0, 0, -300, 0, 200, 0f);
        Check(motion.FacingOctant == 4, "west octant 4");
        motion.Begin(0, 0, 0, -300, 200, 0f);
        Check(motion.FacingOctant == 6, "-y octant 6");
        motion.Cancel();
        Check(!motion.Active, "cancel");
    }

    private static void Sources(string runtime)
    {
        string Read(string relative) => File.ReadAllText(Path.Combine(runtime, relative));
        string wire = Read("Protocol/WireContracts.cs");
        Check(wire.Contains("EntityDash = 0x8078;"), "opcode 0x8078 registered");
        Check(Read("Protocol/NetClient.cs").Contains("payload.I32(31 | 32 | 64 | 128 | 256)"), "caps announce 1<<8 (511)");

        string gateway = Read("Protocol/PrivateServerGateway.cs");
        foreach (string entry in new[] { "private void Dispatch(ushort opcode, byte[] payload)",
                     "private void DispatchReceivedPacket(IWorldReceiveContext context, ushort opcode, byte[] payload)" })
        {
            int at = gateway.IndexOf(entry, StringComparison.Ordinal);
            Check(at >= 0, "dispatch entry present: " + entry);
            if (at < 0) continue;
            int rewrite = gateway.IndexOf("RewriteEntityDashForOwner(ref opcode, ref payload)", at, StringComparison.Ordinal);
            int tail = gateway.IndexOf("TryReceiveCombatEntityTailPacket(opcode, payload)", at, StringComparison.Ordinal);
            Check(rewrite > at && rewrite < tail, "dash handled before the 0x8018 tail in " + entry);
        }

        string owner = Read("Presentation/ReferenceAssets/ReferenceWorldReceiveOwner.CombatEntityTails.cs");
        Check(owner.Contains("IEntityDashReceiveOwner") && owner.Contains("CombatWorld.DashEntity("), "receive owner routes dash");

        string displacement = Read("Presentation/ReferenceAssets/PlayerController.Displacement.cs");
        int body = displacement.IndexOf("AdvanceDisplacementForIndependentRuntime()", StringComparison.Ordinal);
        int hook = displacement.IndexOf("if (dash.Active) return AdvanceDashDisplacement();", StringComparison.Ordinal);
        int walk = displacement.IndexOf("if (!sitting && moveToTarget)", StringComparison.Ordinal);
        Check(body >= 0 && hook > body && hook < walk, "dash owns the displacement step before path walking");
        Check(Read("Presentation/ReferenceAssets/PlayerController.Dash.cs").Contains("ClearNavigationForDash();"),
            "local movement input is dropped while dashing");
        Check(Read("Presentation/ReferenceAssets/PlayerController.Warp.cs").Contains("dash.Cancel();"), "snap cancels dash");
        Check(Read("Presentation/ReferenceAssets/PlayerController.TransferFrame.cs").Contains("if (!dash.Active && !transferred"),
            "portal edges ignored mid-dash");
        string report = Read("Presentation/ReferenceAssets/GameBootstrap.PositionReporting.cs");
        Check(report.Split(new[] { "if (LocalDashRunning()) return;" }, StringSplitOptions.None).Length == 3,
            "position reports suppressed mid-dash (Update and FlushMoveReport)");
        Check(Read("Presentation/ReferenceAssets/RemotePlayer.Navigation.cs").Contains("LandDashBeforePath();") &&
              Read("Presentation/ReferenceAssets/MonsterEntity.Movement.cs").Contains("LandDashBeforePath();"),
            "a later 0x8018 path lands remote/monster dashes first");
        Check(Read("Presentation/ReferenceAssets/RemotePlayer.RidingMovement.cs").Contains("StepDashPosition()"),
            "mounted remote players interpolate too");
    }
}
