using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace InfectedPlasmidia;

/// <summary>把 Boss 场景里属于迪娅的东西（本体、投射物、光、粒子、尸体）从蓝改成感染的橙。环境和水不动。</summary>
internal static class Infector
{
    /// <summary>Boss Scene 下面属于环境的子物体：水面、浮台、落石、光斑。</summary>
    private static readonly string[] environment = { "Surface Water Region Control", "Drop Plat Control", "Drop Plat Rise Floor", "Pickup Return", "barnacle_dapple_beam_set" };

    /// <summary>从对象池生成、只属于这一战的预制体。</summary>
    private static readonly HashSet<string> spawnNames = new()
    {
        "BlueAngel Heatseeker", "BlueAngel Heatseeker Storm Variant", "Corpse Blue Angel", "Lifeblood Death Start",
        "Dazed Effect", "Stun Effect", "lightning_water_travel_blue",
        "Boss Death Antic Unthreaded", "Boss Death Explosion Unthreaded",
    };

    /// <summary>白色的特效，压成暖色：发光的，还有她出水、浮台升降时喷起的水柱（白的一变暗就被调色翻成蓝）。石头、灰尘不在里面。</summary>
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
    /// <summary>抓取演出里的雾光、光斑：换成橙以后再压暗。值是倍数。</summary>
    private static readonly Dictionary<int, float> dims = new();
    private static readonly Dictionary<int, Color> dimmed = new();

    internal static void Skip(Component c) => done.Add(c.GetInstanceID());

    internal static bool Active { get; private set; }
    internal static GameObject? Boss { get; private set; }

    internal static bool Owns(SpriteFlash f) => Active && flashes.Contains(f);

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
        }
        foreach (Transform t in root.transform)
        {
            if (!environment.Any(e => t.name.StartsWith(e, StringComparison.Ordinal)))
            {
                Infect(t.gameObject, false);
            }
            else if (t.name.StartsWith("Drop Plat", StringComparison.Ordinal))
            {
                Dust(t.gameObject);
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
        dims.Clear();
        dimmed.Clear();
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
        int blooms = 0;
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
                dims[sr.GetInstanceID()] = 0.42f;
            }
            else if (s.StartsWith("deep_pearl_protect_gleam", StringComparison.Ordinal))
            {
                dims[sr.GetInstanceID()] = 0.32f;
            }
            else if (s == "BA_lense_grab_main_body_roots")
            {
                dims[sr.GetInstanceID()] = 0.30f;           // 巨大本体根须上的蓝色荧光点
            }
            Pustules.Attach(sr.gameObject);
        }
        Plugin.Log.LogInfo($"grab cutscene toned down: {blooms} bloom regions, {dims.Count} lights");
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
            Infect(instance, true);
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
                    if (Boss != null && sr.transform.IsChildOf(Boss.transform) && (sr.name == "HeroLight" || sr.transform.parent.name == "Glow") && sr.sprite != null && sr.sprite.name.StartsWith("light_effect", StringComparison.Ordinal))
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

    /// <summary>浮台落下时的光柱和尘埃：台子不动，光跟着战场走，不然一片橙里竖着一块直边的蓝。</summary>
    private static void Dust(GameObject go)
    {
        foreach (MeshRenderer mr in go.GetComponentsInChildren<MeshRenderer>(true))
        {
            Material o = mr.sharedMaterial;
            if (o != null && done.Add(mr.GetInstanceID()) && o.name.StartsWith("Rock_Fall_BG", StringComparison.Ordinal))
            {
                mr.sharedMaterial = Recolored.Tinted(o);
                counted++;
            }
        }
        foreach (tk2dBaseSprite tk in go.GetComponentsInChildren<tk2dBaseSprite>(true))
        {
            if (tk.name == "Slam Effect" && done.Add(tk.GetInstanceID()))
            {
                tk.color = Palette.Warm(tk.color);
                counted++;
            }
        }
        foreach (SpriteRenderer sr in go.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (sr.name.StartsWith("Lift Glow", StringComparison.Ordinal) && done.Add(sr.GetInstanceID()))
            {
                glows.Add(sr.GetInstanceID());
                sprites.Add(sr);
                Fix(sr);
            }
        }
        foreach (ParticleSystem ps in go.GetComponentsInChildren<ParticleSystem>(true))
        {
            ParticleSystem.MainModule m = ps.main;
            Material mat = ps.GetComponent<ParticleSystemRenderer>().sharedMaterial;
            if (mat != null && mat.HasProperty(mainTex) && mat.mainTexture != null && whites.Contains(mat.mainTexture.name))
            {
                warm.Add(ps.GetInstanceID());
            }
            if (done.Add(ps.GetInstanceID()) && Start(ps, m.startColor, out ParticleSystem.MinMaxGradient n))
            {
                m.startColor = n;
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

    private static bool Start(ParticleSystem ps, ParticleSystem.MinMaxGradient g, out ParticleSystem.MinMaxGradient n)
    {
        if (warm.Contains(ps.GetInstanceID()))
        {
            n = g;
            if (g.mode == ParticleSystemGradientMode.Color)
            {
                n = new ParticleSystem.MinMaxGradient(Palette.Warm(g.color));
                return n.color != g.color;
            }
            if (g.mode == ParticleSystemGradientMode.TwoColors)
            {
                n = new ParticleSystem.MinMaxGradient(Palette.Warm(g.colorMin), Palette.Warm(g.colorMax));
                return n.colorMin != g.colorMin || n.colorMax != g.colorMax;
            }
        }
        return Palette.Tint(g, out n);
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
        ParticleSystem.MainModule m = ps.main;
        if (Start(ps, m.startColor, out ParticleSystem.MinMaxGradient n))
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

    private static void Tk2d(tk2dBaseSprite tk, bool pooled)
    {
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
        if (dims.TryGetValue(id, out float dim))
        {
            // 动画会把颜色写回去：和上次写的不一样才重算，不会越压越暗
            if (!dimmed.TryGetValue(id, out Color was) || Mathf.Abs(was.r - c.r) + Mathf.Abs(was.g - c.g) + Mathf.Abs(was.b - c.b) > 0.004f)
            {
                Color d = Palette.Warm(c);
                d = new Color(d.r * dim, d.g * dim, d.b * dim, c.a);
                dimmed[id] = d;
                sr.color = d;
                counted++;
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