using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace InfectedPlasmidia;

/// <summary>
/// 房间空气里飘的东西，照前作“被感染的十字路”（infected_crossroads_particles）：
/// 没感染时飘的是淡蓝光点，感染后换成橙光点（#ee9544，约 40 颗，飘得更勤），背后再加一层很大很暗的橙褐色烟（#672d18 ~ #a95824）。
/// 贴图是前作的 default_mote 和 wispy_smoke_particle_effect。这一战的调色会压掉暗处的红，淡淡的橙会发黄绿，
/// 所以颜色按“半暗时显示成前作那个橙”反算，比前作的数值红。
/// </summary>
internal static class Air
{
    private static readonly Color mote = new(0.93f, 0.62f, 0.24f);
    private static readonly Color smokeDark = new(0.62f, 0.23f, 0.045f), smokeLight = new(0.95f, 0.40f, 0.085f);
    /// <summary>烟的浓淡。叠加发光，前作是贴着暗背景的，这里只要隐约看得见。</summary>
    private const float SmokeAlpha = 0.80f;
    /// <summary>战斗的房间（场景上半截是另一个洞，不动）。</summary>
    private static readonly Rect arena = new(10f, 0f, 55f, 38f);

    private static readonly List<ParticleSystem> dots = new();
    private static ParticleSystem? smoke, guide;
    private static Texture2D? moteTex, smokeTex;
    private static Material? moteMat, smokeMat;

    internal static void Begin(Scene scene, GameObject root)
    {
        if (!Plugin.InfectedAir.Value)
        {
            return;
        }
        List<ParticleSystem> room = new(), lift = new();
        foreach (GameObject g in scene.GetRootGameObjects())
        {
            foreach (ParticleSystem ps in g.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (!ps.name.StartsWith("immediate_BG", StringComparison.Ordinal) || Infector.Knows(ps) || !arena.Contains((Vector2)ps.transform.position))
                {
                    continue;
                }
                bool plat = false;
                for (Transform t = ps.transform; t != null; t = t.parent)
                {
                    plat |= t.name.StartsWith("Drop Plat", StringComparison.Ordinal);
                }
                (plat ? lift : room).Add(ps);
            }
        }
        guide = room.Find(p => p.transform.parent != null && p.transform.parent.name == "Angel Room Fade-in");
        Material? src = guide != null ? guide.GetComponent<ParticleSystemRenderer>().sharedMaterial : null;
        if (src == null)
        {
            Plugin.Log.LogWarning($"air: NOT applied, the room's floating lights changed ({room.Count} found)");
            guide = null;
            return;
        }
        if (moteMat == null || smokeMat == null)
        {
            moteTex ??= InfectionFx.Load("air_mote.png");
            smokeTex ??= InfectionFx.Load("air_smoke.png");
            if (moteTex == null || smokeTex == null)
            {
                guide = null;
                return;
            }
            // 光点不用叠加发光：叠加的在暗处会被调色压没，直接画才是前作看到的那个橙
            moteMat = new Material(Shader.Find("Sprites/Default")) { name = "Infected Air Mote", mainTexture = moteTex, hideFlags = HideFlags.HideAndDontSave };
            smokeMat = new Material(src) { name = "Infected Air Smoke", mainTexture = smokeTex, hideFlags = HideFlags.HideAndDontSave };
        }
        foreach (ParticleSystem ps in room)
        {
            Dots(ps);
        }
        foreach (ParticleSystem ps in lift)
        {
            // 浮台升起时带出来的光点：快慢多少照旧，只换颜色
            Infector.Skip(ps);
            dots.Add(ps);
        }
        Smoke(root);
        Keep();
        Plugin.Log.LogInfo($"air: {room.Count} floating-light emitters and {lift.Count} platform ones are infected, smoke added ({src.shader.name})");
    }

    private static void Dots(ParticleSystem ps)
    {
        Infector.Skip(ps);
        dots.Add(ps);
        ps.GetComponent<ParticleSystemRenderer>().sharedMaterial = moteMat;
        ParticleSystem.MainModule m = ps.main;
        bool flat = ps.transform.parent == null;                       // (5) 是平着放的，另外两组转了 90 度，上下是它们自己的 z
        m.maxParticles = flat ? 16 : ps.transform.position.z < -8f ? 14 : 40;
        m.startLifetime = new ParticleSystem.MinMaxCurve(2f, 4f);
        m.startSize = new ParticleSystem.MinMaxCurve(0.20f, 0.48f);
        ParticleSystem.VelocityOverLifetimeModule v = ps.velocityOverLifetime;
        v.enabled = true;
        ParticleSystem.MinMaxCurve side = new(-1f, 1f), up = new(-0.6f, 1f), none = new(0f, 0f);
        v.x = side;
        v.y = flat ? up : none;
        v.z = flat ? none : up;
        ParticleSystem.ColorOverLifetimeModule c = ps.colorOverLifetime;
        c.enabled = true;
        c.color = new ParticleSystem.MinMaxGradient(InOut(0.28f, 0.70f));
        if (ps.isPlaying)
        {
            ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);        // 已经飘在空中的那些还是蓝的
            Tone(ps);
            ps.Play(false);
        }
    }

    private static void Smoke(GameObject root)
    {
        GameObject g = new("Infected Air Smoke") { layer = guide!.gameObject.layer };
        SceneManager.MoveGameObjectToScene(g, root.scene);
        g.transform.position = new Vector3(34f, 16f, 3.2f);            // 在她和浮台后面
        smoke = g.AddComponent<ParticleSystem>();
        smoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        Infector.Skip(smoke);
        ParticleSystem.MainModule m = smoke.main;
        m.duration = 5f;
        m.loop = true;
        m.maxParticles = 9;
        m.simulationSpace = ParticleSystemSimulationSpace.World;
        m.startLifetime = new ParticleSystem.MinMaxCurve(4f, 7f);
        m.startSpeed = 0f;
        m.startSize = new ParticleSystem.MinMaxCurve(12f, 26f);
        m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        ParticleSystem.EmissionModule e = smoke.emission;
        e.rateOverTime = 2.4f;
        ParticleSystem.ShapeModule s = smoke.shape;
        s.shapeType = ParticleSystemShapeType.Box;
        s.scale = new Vector3(40f, 16f, 0.1f);
        ParticleSystem.VelocityOverLifetimeModule v = smoke.velocityOverLifetime;
        v.enabled = true;
        v.x = new ParticleSystem.MinMaxCurve(-1.2f, -0.1f);
        v.y = new ParticleSystem.MinMaxCurve(0.2f, 0.8f);
        v.z = new ParticleSystem.MinMaxCurve(0f, 0f);
        ParticleSystem.RotationOverLifetimeModule r = smoke.rotationOverLifetime;
        r.enabled = true;
        r.z = new ParticleSystem.MinMaxCurve(-0.14f, 0.28f);
        ParticleSystem.ColorOverLifetimeModule c = smoke.colorOverLifetime;
        c.enabled = true;
        c.color = new ParticleSystem.MinMaxGradient(InOut(0.3f, 0.65f));
        // 图里竖着五团不同的烟，每颗随机挑一团
        ParticleSystem.TextureSheetAnimationModule t = smoke.textureSheetAnimation;
        t.enabled = true;
        t.numTilesX = 1;
        t.numTilesY = 5;
        t.animation = ParticleSystemAnimationType.SingleRow;
        t.rowMode = ParticleSystemAnimationRowMode.Random;
        ParticleSystemRenderer pr = g.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = smokeMat;
        pr.maxParticleSize = 3f;                // 默认最大半个屏幕，会把大团的烟缩小
        smoke.Play();
    }

    private static Gradient InOut(float full, float until)
    {
        Gradient g = new();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, full), new GradientAlphaKey(1f, until), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    private static float Alpha(ParticleSystem ps) => ps.main.startColor.color.a;

    private static void Tone(ParticleSystem ps)
    {
        ParticleSystem.MainModule m = ps.main;
        Color c = m.startColor.color;
        if (c.r != mote.r || c.g != mote.g || c.b != mote.b)
        {
            m.startColor = new Color(mote.r, mote.g, mote.b, c.a);
        }
    }

    /// <summary>房间有自己的淡入组，会改写光点的颜色和透明度：颜色每帧认一次，透明度跟着它走，烟也跟着一起淡入。</summary>
    internal static void Keep()
    {
        for (int i = dots.Count - 1; i >= 0; i--)
        {
            if (dots[i] == null)
            {
                dots.RemoveAt(i);
            }
            else
            {
                Tone(dots[i]);
            }
        }
        if (smoke != null && guide != null)
        {
            float a = guide.gameObject.activeInHierarchy ? Alpha(guide) * SmokeAlpha : 0f;
            ParticleSystem.MainModule m = smoke.main;
            m.startColor = new ParticleSystem.MinMaxGradient(new Color(smokeDark.r, smokeDark.g, smokeDark.b, a), new Color(smokeLight.r, smokeLight.g, smokeLight.b, a));
            ParticleSystem.EmissionModule e = smoke.emission;
            e.enabled = a > 0.01f && !Infector.Blown;           // 她爆开以后，烟自己散掉
        }
    }

    internal static string State() => $"{string.Join(", ", dots.ConvertAll(d => d == null ? "gone" : $"{d.name} x{d.particleCount} a{Alpha(d):F2}"))}; smoke {(smoke != null ? smoke.particleCount : -1)}";

    internal static void Clear()
    {
        dots.Clear();
        smoke = guide = null;           // 物体跟着场景销毁
    }
}
