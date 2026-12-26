using System.Collections.Generic;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>
/// 前作的脓包原图，挂在她身上跟着每一帧走。一部分在身体后面、撑破轮廓；平时微微起伏，发作时鼓起来。
/// 身体是 tk2d 精灵（战斗、尸体）或普通精灵（抓取演出）。
/// </summary>
internal sealed class Pustules : MonoBehaviour
{
    private tk2dBaseSprite? tk;
    private SpriteRenderer? still;
    private Renderer body = null!;
    private List<FxAtlas.Blob> plan = null!;
    private SpriteRenderer[] made = null!;
    private float swell, shown, punch;

    /// <summary>0 = 平时，1 = 鼓到最大。</summary>
    internal float Swell { get; set; }

    internal static Pustules? Attach(GameObject g)
    {
        if (!FxAtlas.Ready || g.GetComponent<Pustules>() is { } old && old != null)
        {
            return g.GetComponent<Pustules>();
        }
        tk2dBaseSprite tk = g.GetComponent<tk2dBaseSprite>();
        SpriteRenderer sr = g.GetComponent<SpriteRenderer>();
        bool isBody = tk != null && tk.Collection != null && tk.Collection.name.StartsWith("Blue Angel", System.StringComparison.Ordinal);
        if (!isBody && (sr == null || sr.sprite == null || !FxAtlas.Stills.ContainsKey(sr.sprite.name)))
        {
            return null;
        }
        Pustules p = g.AddComponent<Pustules>();
        p.tk = isBody ? tk : null;
        p.still = isBody ? null : sr;
        p.body = g.GetComponent<Renderer>();
        p.plan = isBody ? FxAtlas.Blobs : FxAtlas.StillBlobs;
        p.Build();
        return p;
    }

    private void Build()
    {
        made = new SpriteRenderer[plan.Count];
        for (int i = 0; i < made.Length; i++)
        {
            SpriteRenderer r = FxAtlas.Renderer("Pustule " + i, transform, gameObject.layer);
            r.sprite = FxAtlas.Sprite("blob" + plan[i].Kind);
            r.sortingLayerID = body.sortingLayerID;
            r.sortingOrder = body.sortingOrder;
            r.enabled = false;
            made[i] = r;
        }
    }

    internal void Punch() => punch = 1f;

    private void Hide()
    {
        shown = 0f;
        foreach (SpriteRenderer r in made)
        {
            if (r != null)
            {
                r.enabled = false;
            }
        }
    }

    private void OnDisable() => Hide();

    private void OnDestroy()
    {
        foreach (SpriteRenderer r in made)
        {
            if (r != null)
            {
                Destroy(r.gameObject);
            }
        }
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        swell = Mathf.MoveTowards(swell, Swell, dt * (Swell > swell ? 1.6f : 2.6f));
        punch = Mathf.MoveTowards(punch, 0f, dt * 5f);
        if (!body.enabled)
        {
            Hide();
            return;
        }
        FxAtlas.Frame? f = null;
        Vector2 org = default, scale = Vector2.one;
        float unit, alpha;
        if (tk != null)
        {
            tk2dSpriteDefinition d = tk.CurrentSprite;
            if (d == null || !FxAtlas.Frames.TryGetValue(tk.spriteId, out f))
            {
                Hide();         // 瞬移溶解的几帧
                return;
            }
            Vector2 min = d.positions[0], max = d.positions[0];
            foreach (Vector3 v in d.positions)
            {
                min = Vector2.Min(min, v);
                max = Vector2.Max(max, v);
            }
            unit = (max.x - min.x) / f.W;
            org = new Vector2(min.x, max.y);
            scale = tk.scale;
            alpha = tk.color.a;
        }
        else if (still != null && still.sprite != null && FxAtlas.Stills.TryGetValue(still.sprite.name, out Vector2 chest))
        {
            unit = 1f / still.sprite.pixelsPerUnit;
            org = (chest - still.sprite.pivot) * unit;
            scale = new Vector2(still.flipX ? -1f : 1f, still.flipY ? -1f : 1f);
            alpha = still.color.a;
        }
        else
        {
            Hide();
            return;
        }
        shown = Mathf.MoveTowards(shown, 1f, dt * 9f);
        float now = Time.time;
        for (int i = 0; i < made.Length; i++)
        {
            FxAtlas.Blob b = plan[i];
            float x, y, turn;           // 像素，y 朝下
            if (f != null)
            {
                float a = f.Angle[b.Part], c = Mathf.Cos(a), s = Mathf.Sin(a);
                x = f.At[b.Part].x + c * b.Along - s * b.Side;
                y = f.At[b.Part].y + s * b.Along + c * b.Side;
                turn = b.Turn + a - Mathf.PI / 2f;
            }
            else
            {
                x = b.Along;
                y = b.Side;
                turn = b.Turn;
            }
            float ph = i * 1.7f;
            float k = 1f + 0.03f * Mathf.Sin(now * 2.2f + ph) + 0.12f * punch + swell * ((b.Back ? 0.62f : 0.42f) + 0.12f * Mathf.Sin(ph) + 0.05f * Mathf.Sin(now * 34f + ph));
            Transform t = made[i].transform;
            t.localPosition = new Vector3((org.x + x * unit) * scale.x, (org.y - y * unit) * scale.y, b.Back ? 0.0012f + i * 0.0001f : -0.0012f - i * 0.0001f);
            t.localRotation = Quaternion.Euler(0f, 0f, -turn * Mathf.Rad2Deg * Mathf.Sign(scale.x * scale.y));
            float z = b.Size * unit * k * Mathf.Lerp(0.55f, 1f, shown);
            t.localScale = new Vector3(z * scale.x, z * scale.y, 1f);
            made[i].color = new Color(1f, 1f, 1f, alpha);
            made[i].enabled = alpha > 0.02f;
        }
    }
}