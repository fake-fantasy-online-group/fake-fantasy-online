using System.Collections.Generic;
using FakeFantasyOnline.Application;
using UnityEngine;

namespace FakeFantasyOnline.Presentation.ReferenceAssets
{
/// <summary>
/// Remote-player half of the same-map dash (0x8078): the drawn position follows
/// <see cref="WorldDashMotion"/> instead of the legacy speed &lt; 0 snap, both on foot (AdvancePath)
/// and mounted (StepRiding). A later 0x8018 path first lands the dash on the server point.
/// </summary>
public partial class RemotePlayer
{
    private readonly WorldDashMotion dash = new WorldDashMotion();
    private readonly List<SpriteRenderer> dashGhostSources = new List<SpriteRenderer>(18);

    public void BeginDash(int x, int y, int durationMs)
    {
        if (body == null || rideAnchorId > 0 ||
            !dash.Begin(worldX, worldY, x, y, durationMs, Time.time))
        {
            // Same observable result as the pre-capability Snap.
            dash.Cancel();
            SetPath(new[] { x }, new[] { y }, -1);
            return;
        }

        pathX = null;
        pathY = null;
        pathIdx = 0;
        catchUp = 1f;
        moving = true;
        int oct = dash.FacingOctant;
        curDir = dirByOct[oct];
        flip = flipByOct[oct];
        if (dash.TakeAfterimage(Time.time)) EmitDashAfterimage(); // slot 0: the start pose
    }

    private void LandDashBeforePath()
    {
        if (!dash.Active) return;
        dash.Cancel();
        worldX = dash.ToX;
        worldY = dash.ToY;
    }

    // Position only; returns whether a dash consumed this frame's movement.
    private bool StepDashPosition()
    {
        if (!dash.Active) return false;
        float x, y;
        bool running = dash.Step(Time.time, out x, out y);
        worldX = x;
        worldY = y;
        if (running && dash.TakeAfterimage(Time.time)) EmitDashAfterimage();
        if (!running) moving = false;
        return true;
    }

    // Full on-foot frame: position, projection, sorting and the dash's fixed facing.
    private void AdvanceDashFrame()
    {
        StepDashPosition();
        transform.position = WorldToLocal(Mathf.Round(worldX), Mathf.Round(worldY));
        if (body) body.sortingOrder = SortFor(worldY);
    }

    private void EmitDashAfterimage()
    {
        dashGhostSources.Clear();
        if (dollSr != null)
            foreach (SpriteRenderer layer in dollSr) dashGhostSources.Add(layer);
        DashAfterimage.Emit(dashGhostSources, body != null ? body.sharedMaterial : null);
        dashGhostSources.Clear();
        dashGhostSources.Add(srMount);
        dashGhostSources.Add(srMountTop);
        DashAfterimage.Emit(dashGhostSources, null);
    }

    internal bool DashingForIndependentRuntime => dash.Active;
}
}
