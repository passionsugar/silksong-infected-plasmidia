using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace InfectedPlasmidia;

/// <summary>
/// 把 Boss 场景里属于迪娅的东西（本体、投射物、光、粒子、尸体）从蓝改成感染的橙。环境和水不动，房间的大片光留冷色、压暗。
/// 她死后爆开的那一下、掉下来的东西、最后那个球也全是感染的橙，只是压暗，不爆成一团黄。
/// </summary>
internal static class Infector
{
    /// <summary>Boss Scene 下面属于环境的子物体：水面、浮台、落石、光斑、房间。</summary>
    private static readonly string[] environment = { "Surface Water Region Control", "Drop Plat Control", "Drop Plat Rise Floor", "Pickup Return", "barnacle_dapple_beam_set", "Room States" };

    /// <summary>从对象池生成、只属于这一战的预制体。</summary>
    private static readonly HashSet<string> spawnNames = new()
    {
        "BlueAngel Heatseeker", "BlueAngel Heatseeker Storm Variant", "Corpse Blue Angel", "Lifeblood Death Start",
        "Dazed Effect", "Stun Effect", "lightning_water_travel_blue",
        "Boss Death Antic Unthreaded", "Boss Death Explosion Unthreaded",
    };

    /// <summary>白色的特效，压成暖色：发光的，还有她出水时喷起的水柱（白的一变暗就被调色翻成蓝）。石头、灰尘不在里面。</summary>
    private static readonly HashSet<string> whites = new()
    {
        "flower_ring_burst", "roar_blast_particle", "treasure_tracker_ping_ring", "soul_orb", "attack_flash_death_particle_soft", "Roar_wave_white",
        "WhiteWave_01", "white_hit_particle", "water_bomb_burst", "lines",
    };

    private static readonly HashSet<int> done = new();
    /// <summary>身体周围的大片柔光。</summary>
    private static readonly HashSet<int> glows = new();
    private static readonly HashSet<int> warm = new();
    private static readonly List<SpriteRenderer> sprites = new();
    private static readonly List<ParticleSystem> particles = new();
    private static readonly List<Action> undo = new();
    private static readonly Dictionary<int, bool> spawnCache = new();
    private static readonly HashSet<SpriteFlash> flashes = new();
    private static int counted;
    /// <summary>要压暗的光，各自怎么压。dimmed 记着上次写进去的颜色。</summary>
    private static readonly Dictionary<int, Shade> shades = new();
    private static readonly Dictionary<int, Color> dimmed = new();
    /// <summary>要淡一点的粒子：透明度的倍数。deep = 白的压成更深的橙。</summary>
    private static readonly Dictionary<int, float> fades = new();
    private static readonly HashSet<int> deep = new();

    private readonly struct Shade
    {
        private readonly char kind;
        private readonly float a, b, c;

        private Shade(char kind, float a, float b, float c)
        {
            this.kind = kind;
            this.a = a;
            this.b = b;
            this.c = c;
        }

        internal static Shade Cold(float warmth, float k) => new('c', warmth, k, 0f);
        internal static Shade Warm(float k) => new('w', k, 0f, 0f);
        internal static Shade Haze(float k) => new('h', k, 0f, 0f);
        /// <summary>白图：不管原来什么颜色，就用这一个，只留透明度。</summary>
        internal static Shade Flat(Color c) => new('f', c.r, c.g, c.b);
        /// <summary>图自己带颜色的（换成橙以后）：直接乘。</summary>
        internal bool Painted => kind == 'x';
        internal static Shade Times(float r, float g, float b) => new('x', r, g, b);

        internal Color Of(Color o)
        {
            switch (kind)
            {
                case 'c':
                    return Palette.Cool(o, a, b);
                case 'h':
                    return Palette.Haze(o, a);
                case 'f':
                    return new Color(a, b, c, o.a);
                case 'x':
                    return new Color(o.r * a, o.g * b, o.b * c, o.a);
                default:
                    Color d = Palette.Warm(o);
                    return new Color(d.r * a, d.g * a, d.b * a, o.a);
            }
        }
    }

    /// <summary>裹着护罩时整张身体帧（图里自带那个大橙球）压到这么暗，破开的帧不压。</summary>
    private static readonly Color shieldTone = new(0.68f, 0.73f, 0.99f);
    private static readonly HashSet<int> shieldFrames = new();
    private static tk2dBaseSprite? skin;

    private static GameObject? corpse, blast;
    private static PlayMakerFSM? corpseFsm;
    private static bool blown, leaking;

    internal static void Skip(Component c) => done.Add(c.GetInstanceID());

    internal static bool Active { get; private set; }
    internal static GameObject? Boss { get; private set; }

    internal static bool Owns(SpriteFlash f) => Active && flashes.Contains(f);

    /// <summary>
    /// 尸体已经爆开。尸体自己的状态机 Death：Stagger 0.2 秒 -> Steam 3.5 秒 -> Blow（爆开、放出光球）。
    /// Blow 里先从对象池取爆炸特效、后打开 Explode Effects，所以状态名和子物体两个都看。
    /// </summary>
    internal static bool Blown
    {
        get
        {
            if (!blown && Active && corpse != null && corpse.activeInHierarchy
                && (blast != null && blast.activeSelf || corpseFsm != null && corpseFsm.ActiveStateName is "Blow" or "Achievement" or "Open Gates"))
            {
                blown = true;
                Plugin.Log.LogInfo("her corpse burst");
            }
            return blown;
        }
    }

    /// <summary>死了、还没爆开（或者已经爆开）。</summary>
    internal static bool Dying => Active && (corpse != null && corpse.activeInHierarchy || blown || Boss != null && Boss.GetComponent<HealthManager>() is { isDead: true });

    internal static void Enter(Scene scene, bool first)
    {
        GameObject? root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == Plugin.BossRoot);
        Transform? bossT = root != null ? root.transform.Find(Plugin.BossName) : null;
        if (root == null || bossT == null)
        {
            if (first)
            {
                Plugin.Log.LogInfo("the arena is loaded without her (already defeated?), nothing to do");
            }
            return;
        }
        Active = true;
        Boss = bossT.gameObject;
        int before = counted;
        if (first)
        {
            Textures(root);
            ReadProfile(Boss);
            ReadShield(Boss);
        }
        FindCorpse(Boss.transform);
        foreach (Transform t in root.transform)
        {
            if (!environment.Any(e => t.name.StartsWith(e, StringComparison.Ordinal)))
            {
                Infect(t.gameObject, false);
            }
            else if (t.name.StartsWith("Drop Plat", StringComparison.Ordinal) || t.name == "Room States")
            {
                Chill(t.gameObject);
            }
        }
        // 咆哮的外圈挂在相机上，是所有 Boss 共用的：按对象池的规矩办，离场放回去
        GameCameras cams = GameCameras.SilentInstance;
        Transform? roar = cams != null ? cams.transform.Find("Roar Wave Emitter") : null;
        if (roar != null)
        {
            Infect(roar.gameObject, true);
        }
        foreach (SpriteFlash f in Boss.GetComponentsInChildren<SpriteFlash>(true))
        {
            flashes.Add(f);
        }
        EnemyHitEffectsRegular hit = Boss.GetComponent<EnemyHitEffectsRegular>();
        if (hit != null)
        {
            hit.OverrideBloodColor = true;
            hit.BloodColorOverride = Palette.Blood;
        }
        if (first)
        {
            Calm(root.transform.Find("Grab Cutscene Control"));
            Plugin.Log.LogInfo($"lights held down: {shades.Count} sprites, {fades.Count} particle systems, {shieldFrames.Count} shield frames");
            GooWatch.Begin(root, Boss);
            Air.Begin(scene, root);
        }
        Pustules.Attach(Boss);
        // 尸体是开场就做好、藏在她身上的（EnemyDeathEffects.PreInstantiate），不走 Spawned
        foreach (tk2dBaseSprite tk in Boss.GetComponentsInChildren<tk2dBaseSprite>(true))
        {
            if (tk.GetComponent<Pustules>() == null && UnderCorpse(tk.transform) && Pustules.Attach(tk.gameObject) != null)
            {
                Plugin.Log.LogInfo($"pustules on her corpse ({tk.name})");
            }
        }
        if (Boss.GetComponent<InfectionFx>() == null)
        {
            Boss.AddComponent<InfectionFx>();
        }
        if (first || counted != before)
        {
            Plugin.Log.LogInfo($"infected: {counted - before} components changed, {sprites.Count} sprites and {particles.Count} particle systems watched");
        }
    }

    /// <summary>尸体是开场就做好、藏在她身上的，直接挂在她下面。</summary>
    private static void FindCorpse(Transform boss)
    {
        if (corpse != null)
        {
            return;
        }
        foreach (Transform t in boss)
        {
            if (t.name.StartsWith("Corpse", StringComparison.Ordinal))
            {
                TakeCorpse(t.gameObject);
                return;
            }
        }
    }

    private static void TakeCorpse(GameObject g)
    {
        corpse = g;
        blast = g.transform.Find("Explode Effects") is { } e && e != null ? e.gameObject : null;
        corpseFsm = g.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f.FsmName == "Death");
        if (blast == null || corpseFsm == null)
        {
            Plugin.Log.LogWarning($"her corpse changed ({g.name}): burst effects {(blast != null ? "found" : "missing")}, state machine {(corpseFsm != null ? "found" : "missing")}");
        }
    }

    private static bool Within(Transform t, string name)
    {
        for (Transform p = t; p != null; p = p.parent)
        {
            if (p.name.StartsWith(name, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 哪些光要压、压多少。名字都是从场景包里查出来的：脚下那片“岩浆”是 Angel Room Fade-in 的水面条和水雾，
    /// 背后的高光柱是 mage_glowies，俯冲的红球是 Dive Effect，三个“小太阳”是 Angel_Rapid_Shot 的 haze2。
    /// </summary>
    private static Shade? Light(SpriteRenderer sr)
    {
        // 抓取演出由 Calm 单独压
        return Held(sr) is { } s && !Within(sr.transform, "Grab Cutscene Control") ? s : null;
    }

    private static Shade? Held(SpriteRenderer sr)
    {
        string n = sr.name;
        Transform t = sr.transform;
        if (n.StartsWith("mage_glowies", StringComparison.Ordinal))
        {
            return Shade.Cold(0.18f, 0.70f);
        }
        if (n.StartsWith("acid_top_version", StringComparison.Ordinal) || n.StartsWith("water_fog", StringComparison.Ordinal))
        {
            return Shade.Cold(0.14f, 0.70f);
        }
        if (n.StartsWith("Lift Glow", StringComparison.Ordinal))
        {
            return Shade.Cold(0.10f, 0.50f);
        }
        if (n is "bg glow" or "deep glow" or "surface_glow" or "surface_over_glow")
        {
            return Shade.Cold(0.20f, 0.80f);
        }
        if (n.StartsWith("haze2", StringComparison.Ordinal))
        {
            return Within(t, "Angel Room Fade-in") ? Shade.Cold(0.12f, 0.80f)
                : Within(t, "Angel_Main_Body") ? Shade.Cold(0.15f, 0.70f)
                : Within(t, "Dive Effect") ? Shade.Haze(0.22f)
                : Within(t, "blue_angel_ascending_light") || Within(t, "blue_angel_descending_light") ? Shade.Haze(0.45f)
                : Within(t, "Angel_Rapid_Shot") ? Shade.Haze(0.40f)
                : Within(t, "Intro Burst") ? Shade.Haze(0.50f)
                : Within(t, "Blue_Health_Blast") ? Shade.Haze(0.45f)
                : UnderCorpseOf(t) ? Shade.Haze(0.30f)
                : null;
        }
        // 她爆开：原版是一大片白和青
        if (n is "blast" or "White Wave" or "White Flash R" or "ring" && (leaking || UnderCorpseOf(t)))
        {
            return Shade.Flat(Palette.Ember);
        }
        if (n.StartsWith("Chunk", StringComparison.Ordinal) && UnderCorpseOf(t))
        {
            return Shade.Times(Dropped.r, Dropped.g, Dropped.b);
        }
        if (n == "blast bg")
        {
            return Shade.Flat(Palette.Cinder);
        }
        if (n == "Dive Effect")
        {
            return Shade.Times(0.62f, 0.66f, 0.84f);
        }
        if (n == "Antic" && Within(t, "Angel_Rapid_Shot"))
        {
            return Shade.Times(0.80f, 0.77f, 0.68f);
        }
        return n.StartsWith("Angel_eye_beam", StringComparison.Ordinal) ? Shade.Times(0.75f, 0.70f, 0.60f) : null;
    }

    /// <summary>
    /// 粒子淡多少。护罩出现、被打的圈和碎光压一半，破开的那一下（burst）不压；俯冲的光叠了好几层，只留三成。
    /// 追踪弹破掉时那圈花瓣是叠加发光的，原样留着就是一团刺眼的黄，连脓滴都被它照黄。
    /// </summary>
    private static float Faint(Transform t)
    {
        if (leaking || UnderCorpseOf(t))
        {
            return Within(t, "Bubble") ? t.name.StartsWith("flower_ring", StringComparison.Ordinal) ? 0.15f : 0.50f
                : Within(t, "Boss Death Explosion") || Within(t, "Explode Effects") ? 0.35f : 0.60f;
        }
        return Within(t, "bubble shield effects") ? Within(t, "burst") ? 1f : 0.50f : Within(t, "Dive Effect") ? 0.30f
            : Within(t, "Pop Effects") && Within(t, "BlueAngel Heatseeker") ? 0.32f : 1f;
    }

    /// <summary>她掉下来的脓块：换色以后偏黄，再压成橙。</summary>
    private static readonly Color Dropped = new(0.86f, 0.74f, 0.80f);

    /// <summary>叠加发光、透明度又归淡入淡出组管的粒子：透明度压了会被它写回来，改压颜色（叠加的效果一样）。</summary>
    private static readonly HashSet<int> rigid = new();

    private static bool UnderCorpseOf(Transform t) => corpse != null && t.IsChildOf(corpse.transform);

    /// <summary>护罩没有单独的物体，是她身体图集里的帧（BA_bubble_shield0000~0014）。</summary>
    private static void ReadShield(GameObject boss)
    {
        skin = boss.GetComponent<tk2dBaseSprite>();
        shieldFrames.Clear();
        tk2dSpriteDefinition[]? defs = skin != null && skin.Collection != null ? skin.Collection.spriteDefinitions : null;
        for (int i = 0; defs != null && i < defs.Length; i++)
        {
            if (defs[i].name.Contains("bubble_shield"))
            {
                shieldFrames.Add(i);
            }
        }
    }

    /// <summary>正裹着护罩（身体画的是护罩那几帧）。</summary>
    internal static bool Shielded => skin != null && shieldFrames.Contains(skin.spriteId);

    private static void HoldShield()
    {
        if (skin == null || shieldFrames.Count == 0)
        {
            return;
        }
        Color c = skin.color;
        bool ours = Mathf.Abs(c.r - shieldTone.r) + Mathf.Abs(c.g - shieldTone.g) + Mathf.Abs(c.b - shieldTone.b) < 0.01f;
        bool up = Shielded;
        if (up != ours)
        {
            skin.color = up ? new Color(shieldTone.r, shieldTone.g, shieldTone.b, c.a) : new Color(1f, 1f, 1f, c.a);
        }
    }

    private static bool UnderCorpse(Transform t)
    {
        for (Transform? p = t; p != null && p.gameObject != Boss; p = p.parent)
        {
            if (p.name.StartsWith("Corpse", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    internal static void Leave()
    {
        // 对象池里的东西会带去别的场景，颜色放回去；场景自己的物体跟着场景销毁。
        int back = 0, gone = 0;
        for (int i = undo.Count - 1; i >= 0; i--)
        {
            try
            {
                undo[i]();
                back++;
            }
            catch (Exception)
            {
                gone++;    // 物体已经销毁
            }
        }
        if (Active)
        {
            Plugin.Log.LogInfo($"left the arena: {back} pooled components put back, {gone} already destroyed");
        }
        undo.Clear();
        done.Clear();
        glows.Clear();
        warm.Clear();
        sprites.Clear();
        particles.Clear();
        flashes.Clear();
        spawnCache.Clear();
        shades.Clear();
        dimmed.Clear();
        fades.Clear();
        deep.Clear();
        rigid.Clear();
        shieldFrames.Clear();
        skin = null;
        corpse = blast = null;
        corpseFsm = null;
        blown = leaking = false;
        Goo.Clear();
        Air.Clear();
        Mechanics.Reset();
        Recolored.Clear();
        Active = false;
        Boss = null;
        counted = 0;
    }

    /// <summary>抓取演出：原版在这里把辉光开到很大，橙色会被烧成大红大黄。辉光调小，背景的雾光压暗，前景的她贴上脓包。</summary>
    private static void Calm(Transform? cut)
    {
        if (cut == null)
        {
            Plugin.Log.LogWarning("no grab cutscene to tone down");
            return;
        }
        int blooms = 0, lights = 0;
        foreach (SceneAppearanceRegion r in cut.GetComponentsInChildren<SceneAppearanceRegion>(true))
        {
            blooms += Set(r, "bloomIntensity", 0.35f) & Set(r, "bloomThreshold", 0.62f) ? 1 : 0;
        }
        foreach (SpriteRenderer sr in cut.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (sr.sprite == null)
            {
                continue;
            }
            string s = sr.sprite.name;
            if (s.StartsWith("white_fader", StringComparison.Ordinal))
            {
                shades[sr.GetInstanceID()] = Shade.Warm(0.42f);
                lights++;
            }
            else if (s.StartsWith("deep_pearl_protect_gleam", StringComparison.Ordinal))
            {
                shades[sr.GetInstanceID()] = Shade.Warm(0.32f);
                lights++;
            }
            else if (s == "BA_lense_grab_main_body_roots")
            {
                shades[sr.GetInstanceID()] = Shade.Warm(0.30f);           // 巨大本体根须上的蓝色荧光点
                lights++;
            }
            Pustules.Attach(sr.gameObject);
        }
        Plugin.Log.LogInfo($"grab cutscene toned down: {blooms} bloom regions, {lights} lights");
    }

    private static bool Set(object o, string field, float v)
    {
        FieldInfo? f = o.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        f?.SetValue(o, v);
        return f != null;
    }

    private static void Textures(GameObject root)
    {
        tk2dBaseSprite body = root.transform.Find(Plugin.BossName).GetComponent<tk2dBaseSprite>();
        Texture? atlas = body != null && body.Collection != null ? body.Collection.spriteDefinitions[0].material.mainTexture : null;
        Plugin.Log.LogInfo(atlas is Texture2D a ? TexturePack.Overwrite("body", a) : "body: NOT applied, no atlas on the boss sprite");
        Dictionary<string, Texture2D> found = new();
        foreach (SpriteRenderer sr in root.GetComponentsInChildren<SpriteRenderer>(true))
        {
            Texture2D? t = sr.sprite != null ? sr.sprite.texture : null;
            if (t == null)
            {
                continue;
            }
            string n = t.name;
            if (n.Contains("Bay_Angel_Bubble_Dive"))
            {
                found["dive"] = t;
            }
            else if (n.Contains("Bay_Angel"))
            {
                found["angel"] = t;
            }
        }
        foreach (string k in new[] { "angel", "dive" })
        {
            Plugin.Log.LogInfo(found.TryGetValue(k, out Texture2D t) ? TexturePack.Overwrite(k, t) : k + ": NOT applied, no sprite uses it");
        }
    }

    /// <summary>受击、死亡特效表里的预制体也算这一战的。</summary>
    private static void ReadProfile(GameObject boss)
    {
        foreach (MonoBehaviour c in boss.GetComponents<MonoBehaviour>())
        {
            if (c is not (EnemyHitEffectsRegular or EnemyDeathEffectsRegular))
            {
                continue;
            }
            object? p = c.GetType().GetField("profile", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(c);
            if (p != null)
            {
                Collect(p, 0);
            }
        }
    }

    private static void Collect(object o, int depth)
    {
        if (o is GameObject g)
        {
            if (g != null && !g.name.StartsWith("Audio", StringComparison.Ordinal))
            {
                spawnNames.Add(g.name);
            }
            return;
        }
        if (depth > 3 || o is string || o.GetType().IsPrimitive || o is UnityEngine.Object && depth > 0)
        {
            return;
        }
        if (o is Array arr)
        {
            foreach (object? e in arr)
            {
                if (e != null)
                {
                    Collect(e, depth + 1);
                }
            }
            return;
        }
        foreach (FieldInfo f in o.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
        {
            object? v = f.FieldType.IsPrimitive || f.FieldType.IsEnum ? null : f.GetValue(o);
            if (v != null)
            {
                Collect(v, depth + 1);
            }
        }
    }

    internal static void Spawned(GameObject prefab, GameObject instance)
    {
        int id = prefab.GetInstanceID();
        if (!spawnCache.TryGetValue(id, out bool ours))
        {
            ours = spawnNames.Contains(prefab.name);
            spawnCache[id] = ours;
        }
        if (ours)
        {
            if (corpse == null && prefab.name.StartsWith("Corpse", StringComparison.Ordinal))
            {
                TakeCorpse(instance);
            }
            leaking = Dying;
            try
            {
                Infect(instance, true);
            }
            finally
            {
                leaking = false;
            }
            if (prefab.name.StartsWith("BlueAngel Heatseeker", StringComparison.Ordinal))
            {
                if (SeekerGoo.Arm(instance) is { } goo)
                {
                    undo.Add(() => UnityEngine.Object.Destroy(goo));
                }
                if (SeekerTone.Arm(instance) is { } tone)
                {
                    undo.Add(() => UnityEngine.Object.Destroy(tone));
                }
            }
            if (prefab.name.StartsWith("Corpse", StringComparison.Ordinal))
            {
                foreach (tk2dBaseSprite tk in instance.GetComponentsInChildren<tk2dBaseSprite>(true))
                {
                    if (tk.GetComponent<Pustules>() == null && Pustules.Attach(tk.gameObject) is { } p)
                    {
                        undo.Add(() => UnityEngine.Object.Destroy(p));
                    }
                }
            }
        }
    }

    /// <summary>pooled：物体可能活得比场景久，记下怎么改回去。</summary>
    internal static void Infect(GameObject go, bool pooled)
    {
        foreach (Component c in go.GetComponentsInChildren<Component>(true))
        {
            if (c == null || c is Transform || !done.Add(c.GetInstanceID()))
            {
                continue;
            }
            switch (c)
            {
                case SpriteRenderer sr:
                    sprites.Add(sr);
                    if (Light(sr) is { } shade)
                    {
                        shades[sr.GetInstanceID()] = shade;
                    }
                    else if (Boss != null && sr.transform.IsChildOf(Boss.transform) && (sr.name == "HeroLight" || sr.transform.parent.name == "Glow") && sr.sprite != null && sr.sprite.name.StartsWith("light_effect", StringComparison.Ordinal))
                    {
                        glows.Add(sr.GetInstanceID());
                    }
                    else if (sr.sprite != null && whites.Contains(sr.sprite.name))
                    {
                        warm.Add(sr.GetInstanceID());
                    }
                    if (pooled)
                    {
                        Color oc = sr.color;
                        Sprite? os = sr.sprite;
                        undo.Add(() => { sr.color = oc; sr.sprite = os; });
                    }
                    Fix(sr);
                    if (sr.name == "Bubble Sprite" && UnderCorpseOf(sr.transform))
                    {
                        PearlSac.Dress(sr);
                    }
                    break;
                case GlobControl glob:
                    Blood(glob);
                    break;
                case ParticleSystem ps:
                    Particles(ps, pooled);
                    break;
                case tk2dBaseSprite tk:
                    Tk2d(tk, pooled);
                    break;
                case MeshRenderer mr when mr.GetComponent<tk2dBaseSprite>() == null:
                    Mesh(mr, pooled);
                    break;
                case Light l when Palette.IsBlue(l.color):
                {
                    Color o = l.color;
                    l.color = Palette.Tint(o);
                    counted++;
                    if (pooled)
                    {
                        undo.Add(() => l.color = o);
                    }
                    break;
                }
                case TrailRenderer tr:
                {
                    Gradient o = tr.colorGradient;
                    bool ch = false;
                    Gradient n = Palette.Tint(o, ref ch);
                    if (ch)
                    {
                        tr.colorGradient = n;
                        counted++;
                        if (pooled)
                        {
                            undo.Add(() => tr.colorGradient = o);
                        }
                    }
                    break;
                }
                case LineRenderer lr:
                {
                    Gradient o = lr.colorGradient;
                    bool ch = false;
                    Gradient n = Palette.Tint(o, ref ch);
                    if (ch)
                    {
                        lr.colorGradient = n;
                        counted++;
                        if (pooled)
                        {
                            undo.Add(() => lr.colorGradient = o);
                        }
                    }
                    break;
                }
            }
        }
    }

    /// <summary>房间和浮台不换色，只把大片的光压暗：水面条、水雾、背景光柱、浮台的托光和落下时那根直边的光柱。</summary>
    private static void Chill(GameObject go)
    {
        foreach (SpriteRenderer sr in go.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (Light(sr) is { } shade && done.Add(sr.GetInstanceID()))
            {
                shades[sr.GetInstanceID()] = shade;
                sprites.Add(sr);
                Fix(sr);
            }
        }
        foreach (MeshRenderer mr in go.GetComponentsInChildren<MeshRenderer>(true))
        {
            Material o = mr.sharedMaterial;
            if (o != null && o.name.StartsWith("Rock_Fall_BG", StringComparison.Ordinal) && done.Add(mr.GetInstanceID()))
            {
                mr.sharedMaterial = Recolored.Cooled(o, 0.10f, 0.75f);
                counted++;
            }
        }
    }
    internal static bool Knows(Component c) => done.Contains(c.GetInstanceID());

    /// <summary>针雨是样条网格，颜色画在贴图里。</summary>
    private static void Mesh(MeshRenderer mr, bool pooled)
    {
        Material o = mr.sharedMaterial;
        if (o != null && Recolored.Of(o) is { } n)
        {
            mr.sharedMaterial = n;
            counted++;
            if (pooled)
            {
                undo.Add(() => mr.sharedMaterial = o);
            }
        }
    }

    /// <summary>粒子的起始颜色。没变就返回 false；只有真的重新换了色才跟着淡一次，所以每帧重复调用不会越来越淡。</summary>
    private static bool Start(ParticleSystem ps, ParticleSystem.MinMaxGradient g, out ParticleSystem.MinMaxGradient n)
    {
        int id = ps.GetInstanceID();
        bool hit = Tone(id, g, out n);
        if (hit && fades.TryGetValue(id, out float k))
        {
            n = Fade(n, k, rigid.Contains(id));
        }
        return hit;
    }

    private static bool Tone(int id, ParticleSystem.MinMaxGradient g, out ParticleSystem.MinMaxGradient n)
    {
        if (warm.Contains(id))
        {
            Func<Color, Color> f = deep.Contains(id) ? Palette.Deep : Palette.Warm;
            n = g;
            if (g.mode == ParticleSystemGradientMode.Color)
            {
                n = new ParticleSystem.MinMaxGradient(f(g.color));
                return n.color != g.color;
            }
            if (g.mode == ParticleSystemGradientMode.TwoColors)
            {
                n = new ParticleSystem.MinMaxGradient(f(g.colorMin), f(g.colorMax));
                return n.colorMin != g.colorMin || n.colorMax != g.colorMax;
            }
        }
        return Palette.Tint(g, out n);
    }

    private static ParticleSystem.MinMaxGradient Fade(ParticleSystem.MinMaxGradient g, float k, bool colour)
    {
        Color A(Color c, float k) => colour ? new Color(c.r * k, c.g * k, c.b * k, c.a) : new Color(c.r, c.g, c.b, c.a * k);
        return g.mode switch
        {
            ParticleSystemGradientMode.Color => new ParticleSystem.MinMaxGradient(A(g.color, k)),
            ParticleSystemGradientMode.TwoColors => new ParticleSystem.MinMaxGradient(A(g.colorMin, k), A(g.colorMax, k)),
            _ => g,
        };
    }

    private static void Particles(ParticleSystem ps, bool pooled)
    {
        particles.Add(ps);
        ParticleSystemRenderer pr = ps.GetComponent<ParticleSystemRenderer>();
        Material mat = pr != null ? pr.sharedMaterial : null!;
        if (mat != null && mat.HasProperty(mainTex) && mat.mainTexture != null && whites.Contains(mat.mainTexture.name))
        {
            warm.Add(ps.GetInstanceID());
        }
        float faint = Faint(ps.transform);
        if (faint < 1f)
        {
            fades[ps.GetInstanceID()] = faint;
            if (ps.GetComponent("NestedFadeGroupParticleSystem") != null && mat != null && mat.shader.name.Contains("Additive"))
            {
                rigid.Add(ps.GetInstanceID());
            }
            if (leaking || UnderCorpseOf(ps.transform) || Within(ps.transform, "BlueAngel Heatseeker"))
            {
                deep.Add(ps.GetInstanceID());
            }
        }
        ParticleSystem.MainModule m = ps.main;
        bool hit = Start(ps, m.startColor, out ParticleSystem.MinMaxGradient n);
        if (!hit && faint < 1f)
        {
            n = Fade(m.startColor, faint, rigid.Contains(ps.GetInstanceID()));          // 颜色本来就不用换的，也要淡
            hit = true;
        }
        if (hit)
        {
            ParticleSystem.MinMaxGradient o = m.startColor;
            m.startColor = n;
            counted++;
            if (pooled)
            {
                undo.Add(() => { ParticleSystem.MainModule b = ps.main; b.startColor = o; });
            }
        }
        ParticleSystem.ColorOverLifetimeModule cl = ps.colorOverLifetime;
        if (cl.enabled && Palette.Tint(cl.color, out n))
        {
            ParticleSystem.MinMaxGradient o = cl.color;
            cl.color = n;
            counted++;
            if (pooled)
            {
                undo.Add(() => { ParticleSystem.ColorOverLifetimeModule b = ps.colorOverLifetime; b.color = o; });
            }
        }
        if (mat != null && Recolored.Of(mat) is { } nm)
        {
            pr!.sharedMaterial = nm;
            counted++;
            if (pooled)
            {
                undo.Add(() => pr.sharedMaterial = mat);
            }
        }
    }

    private static readonly MaterialPropertyBlock block = new();
    private static readonly int mainTex = Shader.PropertyToID("_MainTex");

    /// <summary>她爆开时蹦出来的五坨东西，被打碎时溅的颜色写在组件里。</summary>
    private static void Blood(GlobControl g)
    {
        System.Reflection.FieldInfo f = typeof(GlobControl).GetField("bloodColorOverride", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
        if (f != null && f.FieldType == typeof(Color))
        {
            f.SetValue(g, Palette.Blood);
            counted++;
        }
        else
        {
            Plugin.Log.LogWarning("the globs changed, their splash keeps its own colour");
        }
    }

    private static void Tk2d(tk2dBaseSprite tk, bool pooled)
    {
        if (tk.name == "Radial Burst Effect" && UnderCorpseOf(tk.transform) || tk.name == "Death Glow" && leaking)
        {
            Color o = tk.color;
            tk.color = new Color(Palette.Ember.r, Palette.Ember.g, Palette.Ember.b, o.a);
            counted++;
            if (pooled)
            {
                undo.Add(() => tk.color = o);
            }
            return;
        }
        if (Palette.IsBlue(tk.color) || tk.name is "Death Glow" or "Slam Effect")
        {
            Color o = tk.color;
            tk.color = Palette.Warm(o);
            counted++;
            if (pooled)
            {
                undo.Add(() => tk.color = o);
            }
        }
        if (tk.name.StartsWith("Blue Glob Corpse", StringComparison.Ordinal) && UnderCorpseOf(tk.transform))
        {
            tk.color = Dropped;
        }
        // 尸体里爬出来的生命血虫：整张小图集是蓝的，前作里被感染的虫子就是橙的
        if (tk.Collection != null && tk.Collection.name.StartsWith("Health Bugs", StringComparison.Ordinal))
        {
            Renderer r = tk.GetComponent<Renderer>();
            Texture src = tk.Collection.spriteDefinitions[0].material.mainTexture;
            if (r != null && src != null && Recolored.Whole(src) is { } t)
            {
                r.GetPropertyBlock(block);
                block.SetTexture(mainTex, t);
                r.SetPropertyBlock(block);
                block.Clear();
                counted++;
                if (pooled)
                {
                    undo.Add(() => r.SetPropertyBlock(null));
                }
            }
        }
    }

    private static bool Fix(SpriteRenderer sr)
    {
        bool hit = false;
        Color c = sr.color;
        int id = sr.GetInstanceID();
        if (shades.TryGetValue(id, out Shade shade))
        {
            // 动画会把颜色写回去：和上次写的不一样才重算，不会越压越暗
            if (!dimmed.TryGetValue(id, out Color was) || Mathf.Abs(was.r - c.r) + Mathf.Abs(was.g - c.g) + Mathf.Abs(was.b - c.b) > 0.004f)
            {
                Color d = shade.Of(c);
                dimmed[id] = d;
                sr.color = d;
                counted++;
            }
            if (shade.Painted && sr.sprite != null && Recolored.Of(sr.sprite) is { } p)
            {
                sr.sprite = p;
            }
            return true;
        }
        Color w = glows.Contains(id) ? Palette.Glow(c) : warm.Contains(id) ? Palette.Warm(c) : Palette.Tint(c);
        if (w != c)
        {
            sr.color = w;
            hit = true;
        }
        Sprite s = sr.sprite;
        if (s != null && Recolored.Of(s) is { } n)
        {
            sr.sprite = n;
            hit = true;
        }
        if (hit)
        {
            counted++;
        }
        return hit;
    }

    /// <summary>动画、状态机、淡入淡出组会把颜色写回蓝的，每帧看一遍正在显示的。换算是幂等的，橙的不会再变。</summary>
    internal static void Keep()
    {
        if (!Active)
        {
            return;
        }
        HoldShield();
        Air.Keep();
        if (Balloon.Alive.Count + Glob.Air.Count > 0 && Dying)
        {
            Balloon.PopAll();           // 她一死，场上的寄生球和还在飞的脓液弹也跟着破
            Glob.PopAll();
        }
        for (int i = sprites.Count - 1; i >= 0; i--)
        {
            SpriteRenderer sr = sprites[i];
            if (sr == null)
            {
                sprites.RemoveAt(i);
            }
            else if (sr.enabled && sr.gameObject.activeInHierarchy)
            {
                Fix(sr);
            }
        }
        for (int i = particles.Count - 1; i >= 0; i--)
        {
            ParticleSystem ps = particles[i];
            if (ps == null)
            {
                particles.RemoveAt(i);
            }
            else if (ps.gameObject.activeInHierarchy)
            {
                ParticleSystem.MainModule m = ps.main;
                ParticleSystem.MinMaxGradient g = m.startColor;
                if (g.mode is ParticleSystemGradientMode.Color or ParticleSystemGradientMode.TwoColors && Start(ps, g, out ParticleSystem.MinMaxGradient n))
                {
                    m.startColor = n;
                }
            }
        }
    }
}