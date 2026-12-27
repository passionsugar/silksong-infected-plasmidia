using System.IO;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>身上滴的感染液、挨打时溅出的感染液和橙色闪光（贴图是前作的 spatter_orange、hit_orange）。</summary>
internal sealed class InfectionFx : MonoBehaviour
{
    private static Texture2D? spatterTex, flashTex;
    private static InfectionFx? current;
    private ParticleSystem? drip, burst, flash;
    private HealthManager? health;
    private Renderer? body;

    /// <summary>滴得多快的倍数（尸体上先多后少）。</summary>
    internal float Flow { get; set; } = 1f;

    internal static Texture2D? Load(string file)
    {
        string p = Path.Combine(Plugin.Dir, "textures", file);
        if (!File.Exists(p))
        {
            Plugin.Log.LogWarning("missing " + p);
            return null;
        }
        Texture2D t = new(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, name = file };
        t.LoadImage(File.ReadAllBytes(p));
        return t;
    }

    /// <summary>在任意位置溅一把感染液（气球破、脓液弹落地、发作）。</summary>
    internal static void Splash(Vector3 at, int count, float force = 1f)
    {
        if (current == null || current.burst == null)
        {
            return;
        }
        for (int i = 0; i < count; i++)
        {
            float a = Random.Range(0f, Mathf.PI * 2f);
            current.burst.Emit(new ParticleSystem.EmitParams { position = at, velocity = new Vector3(Mathf.Cos(a), Mathf.Sin(a) + 0.5f, 0f) * (Random.Range(3f, 11f) * force), applyShapeToPosition = false }, 1);
        }
    }

    private void Start()
    {
        current = this;
        if (spatterTex == null)
        {
            spatterTex = Load("spatter_orange.png");
        }
        if (flashTex == null)
        {
            flashTex = Load("hit_orange.png");
        }
        body = GetComponent<Renderer>();
        health = GetComponent<HealthManager>();
        Shader sh = Shader.Find("Sprites/Default");
        if (sh == null || spatterTex == null || flashTex == null)
        {
            return;
        }
        if (Plugin.Drips.Value)
        {
            drip = Make("Infection Drip", sh, spatterTex);
            ParticleSystem.MainModule m = drip.main;
            m.loop = true;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.9f, 1.6f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(0f, 0.4f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.26f);
            m.gravityModifier = 1.1f;
            ParticleSystem.EmissionModule e = drip.emission;
            e.rateOverTime = 7f;
            ParticleSystem.ShapeModule s = drip.shape;
            s.shapeType = ParticleSystemShapeType.Circle;
            s.radius = 1.1f;
            drip.Play();
        }
        if (Plugin.Spatter.Value)
        {
            burst = Make("Infection Spatter", sh, spatterTex);
            ParticleSystem.MainModule m = burst.main;
            m.loop = false;
            m.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.0f);
            m.startSpeed = new ParticleSystem.MinMaxCurve(7f, 17f);
            m.startSize = new ParticleSystem.MinMaxCurve(0.22f, 0.62f);
            m.gravityModifier = 2.2f;
            ParticleSystem.EmissionModule e = burst.emission;
            e.rateOverTime = 0f;
            ParticleSystem.ShapeModule s = burst.shape;
            s.shapeType = ParticleSystemShapeType.Cone;
            s.angle = 38f;
            s.radius = 0.35f;
            if (health == null)
            {
                return;         // 尸体：不会再挨打
            }

            flash = Make("Infection Hit Flash", sh, flashTex);
            m = flash.main;
            m.loop = false;
            m.simulationSpace = ParticleSystemSimulationSpace.Local;
            m.startLifetime = 0.12f;
            m.startSpeed = 0f;
            m.startSize = new ParticleSystem.MinMaxCurve(4.2f, 5.4f);
            m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            m.gravityModifier = 0f;
            e = flash.emission;
            e.rateOverTime = 0f;
            s = flash.shape;
            s.enabled = false;
            health.TookDamage += OnHit;
        }
    }

    private ParticleSystem Make(string name, Shader sh, Texture2D tex)
    {
        GameObject g = new(name) { layer = gameObject.layer };
        g.transform.SetParent(transform, false);
        g.transform.localPosition = new Vector3(0f, 0f, -0.02f);
        ParticleSystem p = g.AddComponent<ParticleSystem>();
        p.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ParticleSystem.MainModule m = p.main;
        m.playOnAwake = false;
        m.simulationSpace = ParticleSystemSimulationSpace.World;
        m.scalingMode = ParticleSystemScalingMode.Shape;
        m.maxParticles = 200;
        m.startColor = new Color(0.92f, 0.82f, 0.86f);        // 大黄蜂身边亮，原样会发黄
        ParticleSystem.SizeOverLifetimeModule z = p.sizeOverLifetime;
        z.enabled = true;
        z.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.6f, 0.85f), new Keyframe(1f, 0f)));
        ParticleSystemRenderer r = g.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = new Material(sh) { mainTexture = tex, name = name };
        if (body != null)
        {
            r.sortingLayerID = body.sortingLayerID;
            r.sortingOrder = body.sortingOrder + 1;
        }
        return p;
    }

    private void OnHit()
    {
        if (burst == null || flash == null || !isActiveAndEnabled)
        {
            return;
        }
        HeroController hero = HeroController.SilentInstance;
        float away = hero != null && hero.transform.position.x > transform.position.x ? 180f : 0f;
        // Cone 沿自己的 z 轴喷：转到“背离大黄蜂、略朝上”的方向
        float a = (away + (away > 0f ? -18f : 18f)) * Mathf.Deg2Rad;
        burst.transform.rotation = Quaternion.LookRotation(new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f), Vector3.back);
        burst.Emit(Random.Range(9, 15));
        Pustules p = GetComponent<Pustules>();
        if (p != null)
        {
            p.Punch();
        }
        flash.Emit(1);
    }

    private void Update()
    {
        if (drip != null)
        {
            // 瞬移消失、潜下去时身体不显示，这时不滴
            ParticleSystem.EmissionModule e = drip.emission;
            e.enabled = body == null || body.enabled;
            e.rateOverTime = 7f * Flow * (0.4f + 0.2f * Pustules.Level);        // 感染越重滴得越多
        }
    }

    private void OnDestroy()
    {
        if (health != null)
        {
            health.TookDamage -= OnHit;
        }
    }
}