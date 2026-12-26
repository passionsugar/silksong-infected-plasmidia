using System;
using System.Collections.Generic;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>
/// 前作的脓包原图，挂在她身上跟着每一帧走。一部分在身体后面、撑破轮廓；平时像呼吸一样起伏，发作时鼓起来。
/// 身体是 tk2d 精灵（战斗、尸体）或普通精灵（抓取演出）。
/// 感染会恶化：开场只有两个小的，每次发作后多长几个，最后才是全部。
/// </summary>
internal sealed class Pustules : MonoBehaviour
{
    internal const int Worst = 3;
    /// <summary>每个脓包从第几阶段开始有（顺序同 fx.txt 的 blob 行）：先是前面的小包，再撑破轮廓，最后是背后的大包。2、6、11、15 个。</summary>
    private static readonly int[] bodyFrom = { 3, 3, 2, 3, 3, 2, 2, 1, 0, 1, 0, 2, 1, 1, 2 };
    /// <summary>抓取演出里的（stillblob 行）：2、4、7、10 个。</summary>
    private static readonly int[] stillFrom = { 3, 2, 3, 3, 2, 1, 0, 2, 1, 0 };

    private tk2dBaseSprite? tk;
    private SpriteRenderer? still;
    private Renderer body = null!;
    private List<FxAtlas.Blob> plan = null!;
    private SpriteRenderer[] made = null!;
    private float[] grown = null!, delay = null!, popped = null!;
    private int[] from = null!;
    private float swell, shown, punch, breath;
    private int seen;
    private bool snap = true;

    /// <summary>恶化到第几阶段，0 到 3。</summary>
    internal static int Stage { get; private set; }
    internal static int Level => Plugin.Spreads.Value ? Stage : Worst;

    /// <summary>0 = 平时，1 = 鼓到最大。</summary>
    internal float Swell { get; set; }
    /// <summary>抽动时整个人歪开多少（自身坐标）：头偏得多，尾巴偏得少。只影响画面。</summary>
    internal Vector2 Jerk { get; set; }

    internal static void Reset() => Stage = 0;

    /// <summary>恶化到某一阶段。只会变重，不会变轻。</summary>
    internal static void Spread(int to, string why)
    {
        to = Mathf.Clamp(to, 0, Worst);
        if (to <= Stage)
        {
            return;
        }
        Stage = to;
        if (Plugin.Spreads.Value)
        {
            Plugin.Log.LogInfo($"pustules: stage {Stage}, {Array.FindAll(bodyFrom, f => f <= Stage).Length} of {bodyFrom.Length} ({why})");
        }
    }

    internal static Pustules? Attach(GameObject g)
    {
        if (!FxAtlas.Ready || g.GetComponent<Pustules>() is { } old && old != null)
        {
            return g.GetComponent<Pustules>();
        }
        tk2dBaseSprite tk = g.GetComponent<tk2dBaseSprite>();
        SpriteRenderer sr = g.GetComponent<SpriteRenderer>();
        bool isBody = tk != null && tk.Collection != null && tk.Collection.name.StartsWith("Blue Angel", StringComparison.Ordinal);
        if (!isBody && (sr == null || sr.sprite == null || !FxAtlas.Stills.ContainsKey(sr.sprite.name)))
        {
            return null;
        }
        Pustules p = g.AddComponent<Pustules>();
        p.tk = isBody ? tk : null;
        p.still = isBody ? null : sr;
        p.body = g.GetComponent<Renderer>();
        p.plan = isBody ? FxAtlas.Blobs : FxAtlas.StillBlobs;
        p.Build(isBody ? bodyFrom : stillFrom);
        if (isBody && (g.name.StartsWith("Corpse", StringComparison.Ordinal) || g.transform.parent is { } up && up != null && up.name.StartsWith("Corpse", StringComparison.Ordinal)))
        {
            Passing.Prepare(g, tk!, p);
        }
        return p;
    }

    private void Build(int[] stages)
    {
        int n = plan.Count;
        made = new SpriteRenderer[n];
        grown = new float[n];
        delay = new float[n];
        popped = new float[n];
        from = new int[n];
        for (int i = 0; i < n; i++)
        {
            SpriteRenderer r = FxAtlas.Renderer("Pustule " + i, transform, gameObject.layer);
            r.sprite = FxAtlas.Sprite("blob" + plan[i].Kind);
            r.sortingLayerID = body.sortingLayerID;
            r.sortingOrder = body.sortingOrder;
            r.enabled = false;
            made[i] = r;
            from[i] = i < stages.Length ? stages[i] : 0;
            popped[i] = -1f;
        }
    }

    internal void Punch(float how = 1f) => punch = Mathf.Max(punch, how);

    /// <summary>现在身上有哪些（没破的）。</summary>
    internal List<int> Present()
    {
        List<int> l = new();
        for (int i = 0; i < made.Length; i++)
        {
            if (from[i] <= Level && popped[i] < 0f)
            {
                l.Add(i);
            }
        }
        return l;
    }

    internal float SizeOf(int i) => plan[i].Size;

    /// <summary>破掉一个。返回它的位置和直径（世界单位）。</summary>
    internal Vector3 Pop(int i, out float width)
    {
        popped[i] = 0f;
        Transform t = made[i].transform;
        width = Mathf.Abs(t.lossyScale.x);
        return t.position;
    }

    private void Hide()
    {
        shown = 0f;
        if (made == null)
        {
            return;
        }
        foreach (SpriteRenderer r in made)
        {
            if (r != null)
            {
                r.enabled = false;
            }
        }
    }

    /// <summary>刚出现的（尸体、抓取演出）直接就是当时的样子，不从头长一遍。</summary>
    private void OnEnable() => snap = true;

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

    /// <summary>新长的一个接一个鼓出来，约 0.7 秒；她不显示的时候不长，所以总能看见。</summary>
    private void Grow(float dt)
    {
        int level = Level;
        if (snap || level < seen)
        {
            for (int i = 0; i < grown.Length; i++)
            {
                grown[i] = from[i] <= level ? 1f : 0f;
                delay[i] = 0f;
            }
            snap = false;
        }
        else if (level > seen)
        {
            int n = 0;
            for (int i = 0; i < grown.Length; i++)
            {
                if (from[i] <= level && from[i] > seen)
                {
                    delay[i] = 0.05f + 0.07f * n++;
                }
            }
        }
        seen = level;
        for (int i = 0; i < grown.Length; i++)
        {
            if (from[i] > level || grown[i] >= 1f)
            {
                continue;
            }
            if (delay[i] > 0f)
            {
                delay[i] -= dt;
            }
            else
            {
                grown[i] = Mathf.Min(1f, grown[i] + dt / 0.7f);
            }
        }
    }

    /// <summary>长出来时稍微鼓过头一点再收回来。</summary>
    private static float Ease(float g) => g >= 1f ? 1f : 1f + (2.2f * (g - 1f) + 1.2f) * (g - 1f) * (g - 1f);

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        swell = Mathf.MoveTowards(swell, Swell, dt * (Swell > swell ? 1.6f : 2.6f));
        punch = Mathf.MoveTowards(punch, 0f, dt * 5f);
        breath += dt * (1.5f + 0.2f * Level);
        if (!body.enabled)
        {
            Hide();
            return;
        }
        FxAtlas.Frame? f = null;
        Vector2 org = default, scale = Vector2.one;
        float unit, alpha, low = 0f, high = 1f;
        if (tk != null)
        {
            tk2dSpriteDefinition d = tk.CurrentSprite;
            if (d == null || !FxAtlas.Frames.TryGetValue(tk.spriteId, out f))
            {
                Hide();         // 瞬移溶解的几帧
                return;
            }
            Bounds(d, out Vector2 min, out Vector2 max);
            unit = (max.x - min.x) / f.W;
            org = new Vector2(min.x, max.y);
            low = min.y;
            high = max.y;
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
        Grow(dt);
        shown = Mathf.MoveTowards(shown, 1f, dt * 9f);
        float now = Time.time;
        for (int i = 0; i < made.Length; i++)
        {
            if (popped[i] >= 0f)
            {
                popped[i] += dt / 0.09f;
            }
            if (grown[i] <= 0f || popped[i] >= 1f)
            {
                made[i].enabled = false;
                continue;
            }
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
            float ph = i * 1.7f, burst = Mathf.Max(0f, popped[i]);
            // 呼吸：慢慢的，背后的大包起伏大一点
            float k = 1f + (!Plugin.Twitches.Value ? 0f : b.Back ? 0.07f : 0.055f) * Mathf.Sin(breath + ph) + 0.12f * punch + swell * ((b.Back ? 0.62f : 0.42f) + 0.12f * Mathf.Sin(ph) + 0.05f * Mathf.Sin(now * 34f + ph));
            k *= Ease(grown[i]) * (1f + 0.35f * burst);
            Vector2 at = new((org.x + x * unit) * scale.x, (org.y - y * unit) * scale.y);
            at += Jerk * Lean(at.y, low * scale.y, high * scale.y);
            Transform t = made[i].transform;
            t.localPosition = new Vector3(at.x, at.y, b.Back ? 0.0012f + i * 0.0001f : -0.0012f - i * 0.0001f);
            t.localRotation = Quaternion.Euler(0f, 0f, -turn * Mathf.Rad2Deg * Mathf.Sign(scale.x * scale.y));
            float z = b.Size * unit * k * Mathf.Lerp(0.55f, 1f, shown);
            t.localScale = new Vector3(z * scale.x, z * scale.y, 1f);
            float al = alpha * (1f - burst);
            made[i].color = new Color(1f, 1f, 1f, al);
            made[i].enabled = al > 0.02f;
        }
    }

    internal static void Bounds(tk2dSpriteDefinition d, out Vector2 min, out Vector2 max)
    {
        min = max = d.positions[0];
        foreach (Vector3 v in d.positions)
        {
            min = Vector2.Min(min, v);
            max = Vector2.Max(max, v);
        }
    }

    /// <summary>抽动时这个高度偏多少：头 1，尾巴 0.3。网格和脓包用同一个算法，才不会错开。</summary>
    internal static float Lean(float y, float low, float high) => 0.3f + 0.7f * (y - low) / Mathf.Max(0.001f, high - low);
}
