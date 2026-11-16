using System.Collections.Generic;
using UnityEngine;

namespace FakeFantasyOnline.Presentation.ReferenceAssets
{
/// <summary>
/// Short fading afterimages for same-map dashes (0x8078). Each emission copies the currently
/// visible, non-additive body layers (sprite, flip, world transform, sorting) into pooled ghost
/// renderers that use Unity's default sprite material, so the vertex-colour fade is honoured
/// regardless of the iso depth shader on the live layers. Additive glow layers, name tags and HP
/// bars are never copied. Ghosts live under one scene object that is rebuilt after a map reload.
/// </summary>
internal sealed class DashAfterimage : MonoBehaviour
{
    private const float Lifetime = 0.22f;
    private const float StartAlpha = 0.45f;
    private const int MaxGhosts = 96;
    private static readonly Color Tint = new Color(0.72f, 0.86f, 1f, 1f);

    private struct Ghost
    {
        public SpriteRenderer Renderer;
        public float Born;
    }

    private static DashAfterimage host;
    private readonly List<Ghost> live = new List<Ghost>(MaxGhosts);
    private readonly Stack<SpriteRenderer> pool = new Stack<SpriteRenderer>();

    /// <param name="bodyMaterial">
    /// When set, only layers drawn with this (body) material are copied, which excludes the
    /// additive glow layers ApplyPose switches to their own glow materials.
    /// </param>
    public static void Emit(IReadOnlyList<SpriteRenderer> sources, Material bodyMaterial)
    {
        if (sources == null || sources.Count == 0) return;
        if (host == null)
        {
            GameObject root = new GameObject("DashAfterimages");
            host = root.AddComponent<DashAfterimage>();
        }

        for (int i = 0; i < sources.Count; i++)
        {
            SpriteRenderer source = sources[i];
            if (source == null) continue;
            if (bodyMaterial != null && source.sharedMaterial != bodyMaterial) continue;
            host.Copy(source);
        }
    }

    private void Copy(SpriteRenderer source)
    {
        if (source == null || !source.enabled || source.sprite == null || !source.gameObject.activeInHierarchy)
            return;
        if (live.Count >= MaxGhosts) return;

        SpriteRenderer ghost = pool.Count > 0 ? pool.Pop() : CreateGhost();
        Transform from = source.transform;
        Transform to = ghost.transform;
        to.SetPositionAndRotation(from.position, from.rotation);
        to.localScale = from.lossyScale;
        ghost.sprite = source.sprite;
        ghost.flipX = source.flipX;
        ghost.flipY = source.flipY;
        ghost.sortingLayerID = source.sortingLayerID;
        ghost.sortingOrder = source.sortingOrder - 1;
        Color color = Tint;
        color.a = StartAlpha;
        ghost.color = color;
        ghost.gameObject.SetActive(true);
        live.Add(new Ghost { Renderer = ghost, Born = Time.time });
    }

    private SpriteRenderer CreateGhost()
    {
        GameObject go = new GameObject("DashGhost");
        go.transform.SetParent(transform, false);
        return go.AddComponent<SpriteRenderer>();
    }

    private void Update()
    {
        float now = Time.time;
        for (int i = live.Count - 1; i >= 0; i--)
        {
            Ghost ghost = live[i];
            float age = now - ghost.Born;
            if (ghost.Renderer == null)
            {
                live.RemoveAt(i);
                continue;
            }

            if (age >= Lifetime)
            {
                ghost.Renderer.gameObject.SetActive(false);
                ghost.Renderer.sprite = null;
                pool.Push(ghost.Renderer);
                live.RemoveAt(i);
                continue;
            }

            Color color = ghost.Renderer.color;
            color.a = StartAlpha * (1f - age / Lifetime);
            ghost.Renderer.color = color;
        }
    }

    private void OnDestroy()
    {
        if (host == this) host = null;
    }
}
}
