using System.Collections.Generic;
using FakeFantasyOnline.Application;
using UnityEngine;

namespace FakeFantasyOnline.Presentation.ReferenceAssets
{
/// <summary>
/// Local player half of the same-map dash (0x8078). While a dash runs the displacement step draws
/// the interpolated position, drops every queued move/follow/approach so input is locked, skips
/// portal transfer edges and suppresses position reports (GameBootstrap.PositionReporting): the
/// server already holds the landing point, so intermediate points must never be reported back.
/// The run pose plays at the dash speed (a fast slide) and a short afterimage trail is emitted.
/// </summary>
public partial class PlayerController
{
    private readonly WorldDashMotion dash = new WorldDashMotion();
    private readonly List<SpriteRenderer> dashGhostSources = new List<SpriteRenderer>(18);

    internal bool DashingForIndependentRuntime => dash.Active;

    public void BeginDash(float x, float y, int durationMs)
    {
        float tx = Mathf.Clamp(x, 0f, worldW);
        float ty = Mathf.Clamp(y, 0f, worldH);
        if (!dash.Begin(worldX, worldY, tx, ty, durationMs, Time.time))
        {
            Warp(tx, ty);
            return;
        }

        CancelMobileInput();
        ClearNavigationForDash();
        sitting = false;
        if (dash.TakeAfterimage(Time.time)) EmitDashAfterimage(); // slot 0: the start pose
    }

    /// <summary>Lands immediately on the server position (used by frames that cannot move).</summary>
    internal void FinishDashForIndependentRuntime()
    {
        if (!dash.Active) return;
        dash.Cancel();
        worldX = dash.ToX;
        worldY = dash.ToY;
        ProjectMovementForIndependentRuntime();
    }

    private void ClearNavigationForDash()
    {
        path.Clear();
        pathIdx = 0;
        pendHops = 0;
        moveToTarget = false;
        followMode = false;
    }

    private DisplacementObservation AdvanceDashDisplacement()
    {
        float x, y;
        bool running = dash.Step(Time.time, out x, out y);
        float dx = x - worldX;
        float dy = y - worldY;
        worldX = Mathf.Clamp(x, 0f, worldW);
        worldY = Mathf.Clamp(y, 0f, worldH);
        ClearNavigationForDash();
        if (running && dash.TakeAfterimage(Time.time)) EmitDashAfterimage();
        bool moved = dx != 0f || dy != 0f;
        return new DisplacementObservation(dx, dy, moved, !running, false, false);
    }

    private void EmitDashAfterimage()
    {
        dashGhostSources.Clear();
        if (dollSr != null)
            foreach (SpriteRenderer layer in dollSr) dashGhostSources.Add(layer);
        DashAfterimage.Emit(dashGhostSources, sr != null ? sr.sharedMaterial : null);
        dashGhostSources.Clear();
        dashGhostSources.Add(srMount);
        dashGhostSources.Add(srMountTop);
        DashAfterimage.Emit(dashGhostSources, null);
    }
}
}
