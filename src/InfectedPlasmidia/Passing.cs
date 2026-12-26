using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>
/// 她死的时候感染退掉：脓包一个个破掉，翅膀和眼睛熄灭，身体变回原来的冷色，地上留下脓液（前作的残破容器死后也是橙色退掉、眼睛变空）。
/// 最后身体撑不住，里面剩下的脓液一起炸出来，溅一地。
/// 只改尸体的样子。原版尸体的状态机（停 0.2 秒、冒汽 3.5 秒、爆开、写剧情标记、放出奖励）一步都不碰，这里在爆开之前演完。
/// </summary>
internal sealed class Passing : MonoBehaviour
{
    // 实测她爆开是在尸体出现后 3.26 秒，开头约 0.6 秒是原版的最后一击黑闪；全部在 2.7 秒前结束，留半秒安静的
    private const float PopFrom = 0.60f, PopTo = 2.00f, FadeFrom = 1.20f, FadeTo = 2.40f, Clean = 2.70f;

    /// <summary>尸体用到的那几帧（只播 Roar）熄灭以后的样子，tools/cold.py 画的。</summary>
    private static readonly Dictionary<int, Sprite> cold = new();
    private static bool loaded;

    private sealed class Fall
    {
        internal Vector3 From;
        internal float Width, At, Y;
        internal Collider2D? On;
    }

    private tk2dBaseSprite tk = null!;
    private Pustules skin = null!;
    private Renderer body = null!;
    private SpriteRenderer? over;
    private InfectionFx? fx;
    private readonly List<(float at, int blob)> pops = new();
    private readonly List<Fall> falls = new();
    private float t;
    private int bigs;
    private float widest;
    private bool going, clean, burst;

    internal static void Prepare(GameObject corpse, tk2dBaseSprite tk, Pustules skin)
    {
        Load();
        Passing p = corpse.AddComponent<Passing>();
        p.tk = tk;
        p.skin = skin;
        p.body = corpse.GetComponent<Renderer>();
        if (cold.Count > 0)
        {
            p.over = FxAtlas.Renderer("Cold", corpse.transform, corpse.layer);
            p.over.sortingLayerID = p.body.sortingLayerID;
            p.over.sortingOrder = p.body.sortingOrder;
            p.over.enabled = false;
        }
    }

    private static void Load()
    {
        if (loaded)
        {
            return;
        }
        loaded = true;
        try
        {
            string dir = Path.Combine(Plugin.Dir, "textures");
            Texture2D tex = new(2, 2, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, name = "infection gone", wrapMode = TextureWrapMode.Clamp };
            tex.LoadImage(File.ReadAllBytes(Path.Combine(dir, "cold.png")));
            foreach (string line in File.ReadAllLines(Path.Combine(dir, "cold.txt")))
            {
                int[] v = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                if (v.Length == 5)
                {
                    Sprite s = Sprite.Create(tex, new Rect(v[1], v[2], v[3], v[4]), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
                    s.hideFlags = HideFlags.HideAndDontSave;
                    cold[v[0]] = s;
                }
            }
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning("no picture of her without the infection, she only loses the pustules: " + e.Message);
        }
    }

    // 尸体开场就做好了，一直关着；打开的那一刻就是她死的那一刻
    private void Begin()
    {
        going = true;
        if (fx == null)
        {
            fx = gameObject.AddComponent<InfectionFx>();        // 她本体已经关掉了，溅脓液要用尸体自己的粒子
        }
        fx.Flow = 1.5f;
        List<int> l = skin.Present();
        // 大致从小到大，夹一点随机；间隔按数量摊开
        l = l.OrderBy(i => skin.SizeOf(i) + UnityEngine.Random.Range(-22f, 22f)).ToList();
        float gap = l.Count > 1 ? Mathf.Clamp((PopTo - PopFrom) / (l.Count - 1), 0.05f, 0.42f) : 0f;
        for (int i = 0; i < l.Count; i++)
        {
            pops.Add((PopFrom + gap * (i + (i > 0 ? UnityEngine.Random.Range(-0.3f, 0.3f) : 0f)), l[i]));
        }
        Plugin.Log.LogInfo($"infection leaves her corpse: {l.Count} pustules");
    }

    private void Update()
    {
        if (skin == null || tk == null)
        {
            return;
        }
        if (!going)
        {
            Begin();
        }
        t += Time.deltaTime;
        while (pops.Count > 0 && t >= pops[0].at)
        {
            Vector3 at = skin.Pop(pops[0].blob, out float w);
            pops.RemoveAt(0);
            if (!body.enabled)
            {
                continue;
            }
            bool big = w > 0.85f;
            bigs += big ? 1 : 0;
            widest = Mathf.Max(widest, w);
            InfectionFx.Splash(at, big ? 9 : w > 0.5f ? 6 : 4, 0.6f);
            Sounds.Play(big ? "burst" : "pop", at, big ? 0.28f : 0.32f, 0.9f, 1.2f);
            if (w > 0.45f && falls.Count < 5)
            {
                falls.Add(new Fall { From = at + new Vector3(UnityEngine.Random.Range(-0.6f, 0.6f), 0f, 0f), Width = Mathf.Clamp(w * 1.3f, 0.7f, 1.8f), At = t + 0.5f });
            }
        }
        if (fx != null)
        {
            fx.Flow = 1.5f * (1f - Mathf.InverseLerp(FadeFrom, FadeTo, t));
        }
        for (int i = falls.Count - 1; i >= 0; i--)
        {
            if (t >= falls[i].At && Land(falls[i]))
            {
                falls.RemoveAt(i);
            }
        }
        if (!clean && t >= Clean && body.enabled)
        {
            clean = true;
            Plugin.Log.LogInfo($"her corpse is clean after {t:F2}s ({bigs} big ones, widest {widest:F2})");
        }
        if (!burst && t > 1f && !body.enabled)
        {
            burst = true;
            Plugin.Log.LogInfo($"her corpse bursts after {t:F2}s{(clean ? "" : ", NOT clean yet")}");
            Vector3 at = transform.position;
            InfectionFx.Splash(at, 38, 1.5f);
            for (int i = 0; i < 4; i++)
            {
                falls.Add(new Fall { From = at + new Vector3(-3.6f + 2.4f * i + UnityEngine.Random.Range(-0.6f, 0.6f), 0f, 0f), Width = UnityEngine.Random.Range(1.1f, 2.1f), At = t + 0.45f + 0.1f * i });
            }
        }
    }

    /// <summary>
    /// 滴下来的留在地上，掉进水里的不留。她死后浮台要花 3 秒重新升起来，等停稳了再留，捡珍珠时台子会沉，所以台子上的干得快。
    /// “Drop Plat Rise Floor”是托住大黄蜂的隐形地板，盖在水面上，不能算地面。返回 true = 这一滴处理完了。
    /// </summary>
    private bool Land(Fall f)
    {
        Collider2D? on = null;
        RaycastHit2D hit = default;
        foreach (RaycastHit2D h in Physics2D.RaycastAll(f.From, Vector2.down, 14f, 1 << (int)GlobalEnums.PhysLayers.TERRAIN))
        {
            Transform p = h.collider.transform.parent;
            if (!h.collider.isTrigger && (p == null || p.name != "Drop Plat Rise Floor"))
            {
                on = h.collider;
                hit = h;
                break;
            }
        }
        bool plat = false;
        for (Transform? p = on != null ? on.transform : null; p != null; p = p.parent)
        {
            plat |= p.name.StartsWith("Drop Plat ", StringComparison.Ordinal);
        }
        if (on != null && on == f.On && Mathf.Abs(hit.point.y - f.Y) < 0.02f && (!plat || t > 3.6f))
        {
            foreach (Collider2D w in Physics2D.OverlapPointAll(hit.point + Vector2.up * 0.1f))
            {
                if (w.GetComponent<SurfaceWaterRegion>() != null)
                {
                    return true;
                }
            }
            Goo.Puddle(gameObject.scene, hit.point, hit.normal, f.Width, plat ? 3f : 6f);
            Plugin.Log.LogDebug($"puddle on {on.transform.parent?.name}/{on.name} at {hit.point}");
            return true;
        }
        f.On = on;
        f.Y = hit.point.y;
        f.At = t + 0.2f;
        return t > 8f;
    }

    private void LateUpdate()
    {
        if (over == null || tk == null)
        {
            return;
        }
        float c = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(FadeFrom, FadeTo, t));
        tk2dSpriteDefinition d = tk.CurrentSprite;
        if (c <= 0f || !body.enabled || d == null || !cold.TryGetValue(tk.spriteId, out Sprite s))
        {
            over.enabled = false;
            return;
        }
        Pustules.Bounds(d, out Vector2 min, out Vector2 max);
        Vector2 k = tk.scale;
        over.sprite = s;
        Transform o = over.transform;
        o.localPosition = new Vector3((min.x + max.x) / 2f * k.x, (min.y + max.y) / 2f * k.y, -0.0006f);      // 身体前面，脓包后面
        o.localScale = new Vector3((max.x - min.x) * k.x / (s.rect.width / 100f), (max.y - min.y) * k.y / (s.rect.height / 100f), 1f);
        over.color = new Color(1f, 1f, 1f, c);
        over.enabled = true;
        // 冷色的盖严了，再把下面橙的收掉，翅膀边上的橙光才会跟着灭
        float under = 1f - Mathf.InverseLerp(FadeTo, Clean, t);
        if (Mathf.Abs(tk.color.a - under) > 0.004f && under < 1f)
        {
            Color q = tk.color;
            q.a = under;
            tk.color = q;
        }
    }
}
