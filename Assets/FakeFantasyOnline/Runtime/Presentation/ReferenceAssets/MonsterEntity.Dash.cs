using System.Collections.Generic;
using FakeFantasyOnline.Application;
using UnityEngine;

namespace FakeFantasyOnline.Presentation.ReferenceAssets
{
/// <summary>
/// Monster half of the same-map dash (0x8078), e.g. a server-side pull: the body is drawn along
/// <see cref="WorldDashMotion"/> instead of snapping. Any later 0x8018 path lands it first.
/// </summary>
public partial class MonsterEntity
{
    private readonly WorldDashMotion dash = new WorldDashMotion();
    private readonly List<SpriteRenderer> dashGhostSources = new List<SpriteRenderer>(1);

    public void BeginDash(int x, int y, int durationMs)
    {
        if (body == null || dying || !dash.Begin(worldX, worldY, x, y, durationMs, Time.time))
        {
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

    private void AdvanceDashFrame()
    {
        float x, y;
        bool running = dash.Step(Time.time, out x, out y);
        worldX = x;
        worldY = y;
        if (running && dash.TakeAfterimage(Time.time)) EmitDashAfterimage();
        if (!running) moving = false;
        transform.position = new Vector3(
            (Mathf.Round(worldX) - worldW * 0.5f) / ppu,
            (worldH * 0.5f - Mathf.Round(worldY)) / ppu,
            0f);
        body.sortingOrder = Mathf.Clamp((int)worldY, 0, 30000);
    }

    private void EmitDashAfterimage()
    {
        dashGhostSources.Clear();
        dashGhostSources.Add(body);
        DashAfterimage.Emit(dashGhostSources, null);
    }
}
}
