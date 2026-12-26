using System;
using System.Collections.Generic;
using GlobalEnums;
using UnityEngine;
using UnityEngine.SceneManagement;
using Random = UnityEngine.Random;

namespace InfectedPlasmidia;

/// <summary>留在地上、墙上的脓液，以及带脓的招式。全是贴图，没有判定。</summary>
internal static class Goo
{
    private const int MostPuddles = 12, MostSplats = 6, MostPillars = 5;
    /// <summary>素材是按原作的亮度反算的，这里再压一点。</summary>
    internal static readonly Color Dull = new(0.88f, 0.84f, 0.78f, 1f);
    internal static int Puddles, Splats, Pillars;
    private static float window;
    private static int inWindow;

    /// <summary>大黄蜂身边很亮，橙的会照成黄：离她越近越往回压。</summary>
    internal static Color Near(Vector3 p)
    {
        HeroController hero = HeroController.SilentInstance;
        float d = hero != null ? Vector2.Distance(hero.transform.position, p) : 99f;
        return Color.Lerp(new Color(0.90f, 0.74f, 0.80f), Color.white, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2f, 8f, d)));
    }

    internal static bool On => Plugin.GooShots.Value && FxAtlas.Has("goo_stand") && FxAtlas.Has("splat") && FxAtlas.Has("goop0");

    /// <summary>从 from 往下找地面。</summary>
    internal static bool Ground(Vector3 from, float far, out RaycastHit2D hit)
    {
        hit = Physics2D.Raycast(from, Vector2.down, far, 1 << (int)PhysLayers.TERRAIN);
        return hit.collider != null && !hit.collider.isTrigger;
    }

    /// <summary>在一个表面上留一滩脓液：宽 width（世界单位），life 秒后缩掉。没有判定，只是好看。</summary>
    internal static void Puddle(Scene scene, Vector3 at, Vector2 normal, float width, float life)
    {
        if (!On)
        {
            return;
        }
        InfectionFx.Splash(at, 3);
        if (!scene.isLoaded || GooPuddle.Merge(at, width, life))
        {
            return;
        }
        if (GooPuddle.All.Count >= MostPuddles)
        {
            GooPuddle.All[0].Retire();
        }
        GooPuddle.Make(scene, at, normal, width, life);
        Puddles++;
    }

    /// <summary>溅开的一下（前作 shot_effect），朝 normal 的方向。清场时一大批追踪弹同时破，只给前几颗。</summary>
    internal static void Splat(Scene scene, Vector3 at, Vector2 normal, float width)
    {
        if (!On)
        {
            return;
        }
        if (Time.time - window > 0.2f)
        {
            window = Time.time;
            inWindow = 0;
        }
        if (GooSplat.Alive >= MostSplats || ++inWindow > 3 || !scene.isLoaded)
        {
            return;
        }
        GooSplat.Make(scene, at, normal, width);
        Splats++;
    }

    /// <summary>脓柱（前作 down_slam_blasts）。wait：先在根部鼓着，等 Go。</summary>
    internal static GooPillar? Pillar(Scene scene, Vector3 at, float scale, bool wait, float hold)
    {
        if (!On || GooPillar.All.Count >= MostPillars || !scene.isLoaded)
        {
            return null;
        }
        Pillars++;
        return GooPillar.Make(scene, at, scale, wait, hold);
    }

    internal static void Clear()
    {
        if (Puddles + Splats + Pillars > 0)
        {
            Plugin.Log.LogInfo($"goo this fight: {Puddles} puddles, {Splats} splats, {Pillars} pillars");
        }
        foreach (GooPuddle p in GooPuddle.All.ToArray())
        {
            Drop(p);
        }
        foreach (GooPillar p in GooPillar.All.ToArray())
        {
            Drop(p);
        }
        GooPuddle.All.Clear();
        GooPillar.All.Clear();
        GooSplat.Alive = 0;
        GooWatch.End();
        Puddles = Splats = Pillars = 0;
    }

    private static void Drop(Component c)
    {
        if (c != null)
        {
            UnityEngine.Object.Destroy(c.gameObject);
        }
    }

    internal static SpriteRenderer Picture(string name, Scene scene)
    {
        SpriteRenderer r = FxAtlas.Renderer(name, null, (int)PhysLayers.DEFAULT);
        SceneManager.MoveGameObjectToScene(r.gameObject, scene);
        r.color = Dull;
        return r;
    }
}

/// <summary>一滩脓液：铺开，几秒后缩掉。站着的台子动它跟着动，台子没了它也缩掉。</summary>
internal sealed class GooPuddle : MonoBehaviour
{
    private const float Grow = 0.3f, Shrink = 0.9f;
    internal static readonly List<GooPuddle> All = new();
    private SpriteRenderer pic = null!;
    private Collider2D? ground;
    private Transform? on;
    private Vector3 local;
    private bool held;
    private float t, life, width, most, unit, high, side, end = -1f;

    internal static void Make(Scene scene, Vector3 at, Vector2 normal, float width, float life)
    {
        normal = normal.sqrMagnitude < 0.01f ? Vector2.up : normal.normalized;
        SpriteRenderer r = Goo.Picture("Infected Puddle", scene);
        r.sprite = FxAtlas.Sprite(width > 1.9f ? "goop0" : width > 0.95f ? "goop1" : "goop2");
        GooPuddle p = r.gameObject.AddComponent<GooPuddle>();
        Vector2 u = r.sprite.bounds.size;
        p.pic = r;
        p.unit = u.x;
        p.width = width;
        p.most = width * 1.5f;
        p.life = life;
        p.high = Mathf.Clamp(width / u.x, 0.6f, 1f);
        p.side = Random.value < 0.5f ? -1f : 1f;
        RaycastHit2D h = Physics2D.Raycast((Vector2)at + normal * 0.25f, -normal, 0.7f, 1 << (int)PhysLayers.TERRAIN);
        if (h.collider != null && !h.collider.isTrigger)
        {
            p.ground = h.collider;
            p.on = h.collider.transform;
            p.held = true;
            at = h.point;
        }
        Vector2 q = (Vector2)at - normal * (u.y * p.high * 0.4f);       // 陷进地面一点，边缘挂在台沿上
        r.transform.SetPositionAndRotation(new Vector3(q.x, q.y, 0.0035f), Quaternion.FromToRotation(Vector3.up, normal));
        if (p.on != null)
        {
            p.local = p.on.InverseTransformPoint(r.transform.position);
        }
        p.Show();
        All.Add(p);
    }

    /// <summary>落在已有的一滩上：那一滩摊大一点、多留一会儿，不再叠新的。</summary>
    internal static bool Merge(Vector3 at, float width, float life)
    {
        foreach (GooPuddle p in All)
        {
            Vector3 d = p.transform.position - at;
            if (Mathf.Abs(d.x) < (p.width + width) * 0.35f && Mathf.Abs(d.y) < 0.4f)
            {
                p.life = Mathf.Max(p.life, p.t + life);
                p.width = Mathf.Min(p.width * 1.15f, p.most);
                return true;
            }
        }
        return false;
    }

    internal void Retire()
    {
        if (end < 0f)
        {
            end = t;
            All.Remove(this);
        }
    }

    private void OnDestroy() => All.Remove(this);

    private void LateUpdate()
    {
        t += Time.deltaTime;
        if (t > life || held && (ground == null || !ground.enabled || !ground.gameObject.activeInHierarchy))
        {
            Retire();
        }
        if (on != null)
        {
            Vector3 p = on.TransformPoint(local);
            transform.position = new Vector3(p.x, p.y, 0.0035f);
        }
        if (end >= 0f && t - end >= Shrink)
        {
            Destroy(gameObject);
            return;
        }
        Show();
    }

    private void Show()
    {
        float k = Mathf.SmoothStep(0f, 1f, t / Grow);
        if (end >= 0f)
        {
            k *= 1f - Mathf.SmoothStep(0f, 1f, (t - end) / Shrink);
        }
        transform.localScale = new Vector3(side * width / unit * Mathf.Lerp(0.55f, 1f, k), high * k, 1f);
        Color c = Goo.Dull;
        c.a = Mathf.Clamp01(k * 1.6f);
        pic.color = c;
    }
}

/// <summary>溅开的一下，四分之一秒。</summary>
internal sealed class GooSplat : MonoBehaviour
{
    internal static int Alive;
    private SpriteRenderer pic = null!;
    private FxAtlas.Clip clip = null!;
    private float t;

    internal static void Make(Scene scene, Vector3 at, Vector2 normal, float width)
    {
        SpriteRenderer r = Goo.Picture("Infected Splat", scene);
        GooSplat s = r.gameObject.AddComponent<GooSplat>();
        s.pic = r;
        s.clip = FxAtlas.Get("splat");
        r.sprite = s.clip.Frames[0];
        r.flipX = Random.value < 0.5f;
        float k = width / r.sprite.bounds.size.x * Random.Range(0.85f, 1.1f);
        r.transform.SetPositionAndRotation(new Vector3(at.x, at.y, 0.003f), Quaternion.FromToRotation(Vector3.up, normal.sqrMagnitude < 0.01f ? Vector2.up : normal));
        r.transform.localScale = new Vector3(k, k, 1f);
        Alive++;
    }

    private void OnDestroy() => Alive = Mathf.Max(0, Alive - 1);

    private void Update()
    {
        t += Time.deltaTime;
        if (t >= clip.Length)
        {
            Destroy(gameObject);
            return;
        }
        pic.sprite = clip.At(t, false);
        Color c = Goo.Dull;
        c.a = Mathf.Clamp01((clip.Length - t) / (clip.Length * 0.4f));
        pic.color = c;
    }
}

/// <summary>夹着黑丝的脓柱：根部鼓起 -> 立着 -> 散掉。</summary>
internal sealed class GooPillar : MonoBehaviour
{
    private const float Step = 0.09f, Patience = 1.6f;
    internal static readonly List<GooPillar> All = new();

    private enum Phase { Rise, Stand, Fade }

    private SpriteRenderer pic = null!;
    private FxAtlas.Clip rise = null!, stand = null!, fade = null!;
    private Phase phase;
    private bool wait;
    private float t, hold;

    internal static GooPillar Make(Scene scene, Vector3 at, float scale, bool wait, float hold)
    {
        SpriteRenderer r = Goo.Picture("Infected Pillar", scene);
        GooPillar p = r.gameObject.AddComponent<GooPillar>();
        p.pic = r;
        p.rise = FxAtlas.Get("goo_rise");
        p.stand = FxAtlas.Get("goo_stand");
        p.fade = FxAtlas.Get("goo_fade");
        p.wait = wait;
        p.hold = hold;
        r.sprite = p.rise.Frames[0];
        r.flipX = Random.value < 0.5f;
        r.transform.localScale = new Vector3(scale, scale, 1f);
        p.Move(at);
        All.Add(p);
        return p;
    }

    /// <summary>放在她和大黄蜂后面，不挡人。</summary>
    internal void Move(Vector3 at) => transform.position = new Vector3(at.x, at.y, 0.012f);

    internal bool Waiting => wait && phase == Phase.Rise;

    internal void Go(float seconds)
    {
        wait = false;
        hold = seconds;
        phase = Phase.Stand;
        t = 0f;
    }

    internal void Stop() => hold = 0f;

    private void OnDestroy() => All.Remove(this);

    private void Update()
    {
        t += Time.deltaTime;
        Color c = Goo.Dull;
        c.a = 0.92f;
        switch (phase)
        {
            case Phase.Rise:
                pic.sprite = rise.At(t, true);
                if (wait ? t > Patience || hold <= 0f : t > Step * 2f)
                {
                    phase = wait ? Phase.Fade : Phase.Stand;
                    t = 0f;
                }
                break;
            case Phase.Stand:
                // 0 = 冒头，1~3 = 立着来回，4 = 快散了
                int n = stand.Frames.Length;
                if (t < Step)
                {
                    pic.sprite = stand.Frames[0];
                }
                else if (hold > 0f)
                {
                    hold -= Time.deltaTime;
                    int i = (int)((t - Step) / Step) % (2 * (n - 3));
                    pic.sprite = stand.Frames[1 + (i <= n - 3 ? i : 2 * (n - 3) - i)];
                }
                else
                {
                    pic.sprite = stand.Frames[n - 1];
                    phase = Phase.Fade;
                    t = 0f;
                }
                break;
            default:
                float k = t / 0.32f;
                if (k >= 1f)
                {
                    Destroy(gameObject);
                    return;
                }
                if (k > 0.35f)
                {
                    pic.sprite = fade.Frames[0];
                }
                c.a *= 1f - k;
                break;
        }
        pic.color = c;
    }
}

/// <summary>
/// 看着她的招式什么时候打出来（只看粒子有没有在喷，不碰状态机）：
/// 光柱扫过水面（RapidShot 的 Pt Spatter）-> 落点跟着一根矮脓柱；出水、俯冲入水（Splash Particles）-> 水面起一根脓柱。
/// </summary>
internal sealed class GooWatch : MonoBehaviour
{
    private sealed class Jet
    {
        internal ParticleSystem Ps = null!;
        internal GooPillar? Up;
        internal bool Was;
        internal float Next;
    }

    private static GooWatch? current;
    private readonly List<Jet> jets = new();
    private ParticleSystem[] antic = Array.Empty<ParticleSystem>(), splash = Array.Empty<ParticleSystem>();
    private Transform water = null!;
    private Collider2D? surface;
    private GooPillar? coming;
    private bool wasAntic, wasSplash, told;
    private float quiet;

    internal static void Begin(GameObject root, GameObject boss)
    {
        End();
        if (!Goo.On)
        {
            return;
        }
        GameObject g = new("Goo Watch");
        SceneManager.MoveGameObjectToScene(g, boss.scene);
        GooWatch w = current = g.AddComponent<GooWatch>();
        foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>(true))
        {
            if (ps.name == "Pt Spatter" && ps.transform.parent.name.StartsWith("RapidShot", StringComparison.Ordinal))
            {
                w.jets.Add(new Jet { Ps = ps });
            }
        }
        w.antic = Group(boss, "EmergeAntic Particles");
        w.splash = Group(boss, "Splash Particles");
        Transform s = root.transform.Find("Surface Water Region Control/Surface Water Region Boss/Splash Surface");
        if (s != null)
        {
            w.water = s;
            w.surface = s.GetComponent<Collider2D>();
        }
        Plugin.Log.LogInfo($"goo: {w.jets.Count} beams, {w.antic.Length} emerge and {w.splash.Length} splash emitters watched, water {(s != null ? "found" : "NOT found, no pillars from it")}");
    }

    internal static void End()
    {
        if (current != null)
        {
            Destroy(current.gameObject);
        }
        current = null;
    }

    private static ParticleSystem[] Group(GameObject boss, string name)
    {
        Transform t = boss.transform.Find(name);
        return t != null ? t.GetComponentsInChildren<ParticleSystem>(true) : Array.Empty<ParticleSystem>();
    }

    private static bool Any(ParticleSystem[] all)
    {
        foreach (ParticleSystem p in all)
        {
            if (p != null && p.isEmitting && p.gameObject.activeInHierarchy)
            {
                return true;
            }
        }
        return false;
    }

    private Vector3 Water(ParticleSystem[] who)
    {
        float y = surface != null && surface.enabled && surface.gameObject.activeInHierarchy ? surface.bounds.max.y : water.position.y;
        if (!told)
        {
            told = true;
            Plugin.Log.LogInfo($"goo: water surface at y {y:0.00}");
        }
        return new Vector3(who[0].transform.parent.position.x, y, 0f);
    }

    private void LateUpdate()
    {
        bool over = Infector.Dying;
        foreach (Jet j in jets)
        {
            bool on = !over && j.Ps != null && j.Ps.isEmitting && j.Ps.gameObject.activeInHierarchy;
            if (on)
            {
                Vector3 p = j.Ps!.transform.position;
                if (!j.Was)
                {
                    j.Up = Goo.Pillar(gameObject.scene, p, 0.42f, false, 6f);
                }
                if (j.Up != null)
                {
                    j.Up.Move(p);
                }
                if (Time.time >= j.Next)
                {
                    j.Next = Time.time + Random.Range(0.3f, 0.5f);
                    InfectionFx.Splash(p, 2);
                }
            }
            else if (j.Was && j.Up != null)
            {
                j.Up.Stop();
                j.Up = null;
            }
            j.Was = on;
        }
        if (water == null)
        {
            return;
        }
        bool a = !over && Any(antic), s = !over && Any(splash);
        if (a && !wasAntic && (coming == null || !coming.Waiting))
        {
            coming = Goo.Pillar(gameObject.scene, Water(antic), 0.62f, true, 1f);
        }
        if (s && !wasSplash && Time.time > quiet)
        {
            quiet = Time.time + 0.6f;
            Vector3 p = Water(splash);
            if (coming != null && coming.Waiting && Mathf.Abs(coming.transform.position.x - p.x) < 3f)
            {
                coming.Move(p);
                coming.Go(0.5f);
            }
            else
            {
                Goo.Pillar(gameObject.scene, p, 0.62f, false, 0.4f);
            }
            coming = null;
            InfectionFx.Splash(p, 6);
        }
        wasAntic = a;
        wasSplash = s;
    }
}

/// <summary>她爆开后留下的球：原版是裹着深珍珠的蓝泡泡，换成前作的大脓包，一鼓一缩。碰它、捡珍珠都还是原版的。</summary>
internal sealed class PearlSac : MonoBehaviour
{
    private Vector3 size;
    private SpriteRenderer pic = null!;
    private float t, kick;

    internal static void Dress(SpriteRenderer bubble)
    {
        if (!FxAtlas.Has("blob0") || bubble.sprite == null || bubble.transform.Find("Infected Sac") != null)
        {
            return;
        }
        SpriteRenderer r = FxAtlas.Renderer("Infected Sac", bubble.transform, bubble.gameObject.layer);
        r.sprite = FxAtlas.Sprite("blob0");
        r.sortingLayerID = bubble.sortingLayerID;
        r.sortingOrder = bubble.sortingOrder;
        r.color = Goo.Dull;
        Bounds b = bubble.sprite.bounds;
        float k = Mathf.Max(b.size.x, b.size.y) * 1.04f / r.sprite.bounds.size.x;
        r.transform.localPosition = new Vector3(b.center.x, b.center.y, -0.001f);
        r.transform.localScale = new Vector3(k, k, 1f);
        PearlSac s = r.gameObject.AddComponent<PearlSac>();
        s.size = r.transform.localScale;
        s.pic = r;
        bubble.enabled = false;
    }

    private void Update()
    {
        pic.color = Goo.Dull * Goo.Near(transform.position);
        if (!Plugin.Twitches.Value)
        {
            transform.localScale = size;
            return;
        }
        t += Time.deltaTime;
        kick -= Time.deltaTime;
        if (kick < -2.2f)
        {
            kick = 0.35f;           // 隔一阵抽一下
        }
        float a = 0.045f * Mathf.Sin(t * 4.2f) + (kick > 0f ? 0.05f * Mathf.Sin(kick * 55f) * (kick / 0.35f) : 0f);
        transform.localScale = new Vector3(size.x * (1f + a), size.y * (1f - a * 0.7f), 1f);
    }
}

/// <summary>挂在追踪弹上：炸开那几帧（0017 起，最大五格宽）画得又大又亮，原样是一团刺眼的黄，压成桃橙。飞的时候不动，要看得清。</summary>
internal sealed class SeekerTone : MonoBehaviour
{
    private const string Art = "lifeblood_homing_projectile_angel";
    private const int FirstPop = 17;
    private static readonly Color tone = new(0.80f, 0.62f, 0.80f);
    private static readonly Dictionary<int, HashSet<int>> popFrames = new();
    private tk2dBaseSprite skin = null!;
    private HashSet<int> pops = null!;
    private bool held;

    internal static SeekerTone? Arm(GameObject g)
    {
        tk2dBaseSprite s = g.GetComponent<tk2dBaseSprite>();
        if (s == null || s.Collection == null || g.GetComponent<SeekerTone>() != null)
        {
            return null;
        }
        int key = s.Collection.GetInstanceID();
        if (!popFrames.TryGetValue(key, out HashSet<int> set))
        {
            popFrames[key] = set = new HashSet<int>();
            tk2dSpriteDefinition[] defs = s.Collection.spriteDefinitions;
            for (int i = 0; i < defs.Length; i++)
            {
                if (defs[i].name.StartsWith(Art, StringComparison.Ordinal) && int.TryParse(defs[i].name.Substring(Art.Length), out int n) && n >= FirstPop)
                {
                    set.Add(i);
                }
            }
            Plugin.Log.LogInfo($"seeker burst: {set.Count} frames held down");
        }
        if (set.Count == 0)
        {
            return null;
        }
        SeekerTone t = g.AddComponent<SeekerTone>();
        t.skin = s;
        t.pops = set;
        return t;
    }

    private void LateUpdate()
    {
        bool pop = pops.Contains(skin.spriteId);
        if (pop != held)
        {
            held = pop;
            Paint(pop ? tone : Color.white);
        }
    }

    private void Paint(Color c)
    {
        c.a = skin.color.a;
        skin.color = c;
    }

    private void OnDestroy()
    {
        if (held && skin != null)
        {
            Paint(Color.white);
        }
    }
}

/// <summary>挂在追踪弹上：打进水里、撞地、破掉的那一下溅脓液，撞地时偶尔留一小滩。</summary>
internal sealed class SeekerGoo : MonoBehaviour
{
    private GameObject water = null!, pop = null!;
    private bool wasWater, wasPop;
    private Vector3 last, step;

    internal static SeekerGoo? Arm(GameObject g)
    {
        if (!Goo.On || g.GetComponent<SeekerGoo>() != null)
        {
            return null;
        }
        Transform w = g.transform.Find("Impact Water"), p = g.transform.Find("Pop Effects");
        if (w == null || p == null)
        {
            Plugin.Log.LogWarning($"{g.name}: no impact effects found, it will not splash");
            return null;
        }
        SeekerGoo s = g.AddComponent<SeekerGoo>();
        s.water = w.gameObject;
        s.pop = p.gameObject;
        s.last = g.transform.position;
        return s;
    }

    private void OnEnable()
    {
        wasWater = wasPop = false;
        last = transform.position;
        step = Vector3.zero;
    }

    private void LateUpdate()
    {
        if (Infector.Boss == null)
        {
            return;
        }
        Vector3 p = transform.position;
        if ((p - last).sqrMagnitude is > 1e-5f and < 4f)
        {
            step = p - last;
        }
        last = p;
        bool w = water.activeSelf, b = pop.activeSelf;
        Scene scene = Infector.Boss.scene;
        if (w && !wasWater)
        {
            InfectionFx.Splash(p, 4);
            Goo.Splat(scene, p, Vector2.up, 1.3f);
        }
        else if (b && !wasPop && !w)
        {
            Land(scene, p);
        }
        wasWater = w;
        wasPop = b;
    }

    private void Land(Scene scene, Vector3 p)
    {
        RaycastHit2D h = default;
        bool hit = false;
        if (step != Vector3.zero)
        {
            Vector2 d = ((Vector2)step).normalized;
            h = Physics2D.Raycast((Vector2)p - d * 0.4f, d, 1.3f, 1 << (int)PhysLayers.TERRAIN);
            hit = h.collider != null && !h.collider.isTrigger;
        }
        if (!hit)
        {
            hit = Goo.Ground(p, 0.9f, out h);
        }
        InfectionFx.Splash(hit ? (Vector3)h.point : p, 3);
        if (!hit)
        {
            return;
        }
        Goo.Splat(scene, h.point, h.normal, 1.3f);
        if (h.normal.y > 0.7f && Random.value < 0.35f)
        {
            Goo.Puddle(scene, h.point, h.normal, Random.Range(0.8f, 1.4f), Random.Range(3.5f, 5.5f));
        }
    }
}
