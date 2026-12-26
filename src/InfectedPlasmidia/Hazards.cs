using System.Collections.Generic;
using GlobalEnums;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;

namespace InfectedPlasmidia;

/// <summary>前作残破容器放的寄生气球：慢慢追着大黄蜂飘，碰到掉一格血，一刀就破。</summary>
internal sealed class Balloon : MonoBehaviour, IHitResponder
{
    internal const int Most = 3;
    private const float Speed = 4.3f, Pull = 7.5f, Life = 9f;
    internal static readonly List<Balloon> Alive = new();
    internal static int Made, Cut;

    private enum Phase { Grow, Chase, Gone }

    private SpriteRenderer pic = null!;
    private Collider2D touch = null!;
    private Phase phase;
    private FxAtlas.Clip clip = null!;
    private Vector2 vel;
    private float t, age;

    internal static GameObject Spawn(Scene scene)
    {
        SpriteRenderer r = FxAtlas.Renderer("Infected Balloon", null, (int)PhysLayers.ENEMIES);
        GameObject g = r.gameObject;
        g.SetActive(false);
        SceneManager.MoveGameObjectToScene(g, scene);
        DamageHero d = Hurt.Arm(g, 0.62f);
        Balloon b = g.AddComponent<Balloon>();
        d.HeroDamaged += () => b.End("balloon_Death");      // 撞上大黄蜂自己也破
        b.pic = r;
        b.touch = g.GetComponent<Collider2D>();
        b.touch.enabled = false;
        b.clip = FxAtlas.Get("balloon_Spawn");
        r.sprite = b.clip.Frames[0];
        g.SetActive(true);
        Alive.Add(b);
        Made++;
        return g;
    }

    internal static void PopAll()
    {
        foreach (Balloon b in Alive.ToArray())
        {
            if (b != null)
            {
                b.End("balloon_Death");
            }
        }
    }

    private void End(string how)
    {
        if (phase == Phase.Gone)
        {
            return;
        }
        phase = Phase.Gone;
        touch.enabled = false;
        clip = FxAtlas.Get(how);
        t = 0f;
        Alive.Remove(this);
        if (how == "balloon_Death")
        {
            Sounds.Play("pop", transform.position, 0.8f, 0.95f, 1.15f);
        }
    }

    public IHitResponder.HitResponse Hit(HitInstance damageInstance)
    {
        if (phase != Phase.Chase)
        {
            return IHitResponder.Response.None;
        }
        Cut++;
        InfectionFx.Splash(transform.position, 9);
        if (Goo.On && Random.value < 0.4f && Goo.Ground(transform.position, 4f, out RaycastHit2D floor) && floor.normal.y > 0.7f)
        {
            Goo.Puddle(gameObject.scene, floor.point, floor.normal, Random.Range(1.0f, 1.6f), Random.Range(4f, 6f));
        }
        End("balloon_Death");
        return IHitResponder.Response.GenericHit;
    }

    private void OnDestroy() => Alive.Remove(this);

    private void Update()
    {
        float dt = Time.deltaTime;
        t += dt;
        age += dt;
        pic.sprite = clip.At(t, phase == Phase.Chase);
        pic.color = Goo.Near(transform.position);
        if (phase == Phase.Gone)
        {
            if (t >= clip.Length)
            {
                Destroy(gameObject);
            }
            return;
        }
        Transform me = transform;
        Vector3 p = me.position;
        p.z = 0.003f;
        if (phase == Phase.Grow)
        {
            me.position = p;
            if (t >= clip.Length)
            {
                phase = Phase.Chase;
                clip = FxAtlas.Get("balloon_Chase");
                t = 0f;
                touch.enabled = true;
            }
            return;
        }
        HeroController hero = HeroController.SilentInstance;
        if (hero != null)
        {
            Vector2 want = (Vector2)(hero.transform.position - p);
            Vector2 push = want.normalized * Pull;
            foreach (Balloon o in Alive)            // 几只不叠在一起
            {
                Vector2 d = (Vector2)(p - o.transform.position);
                if (o != this && d.sqrMagnitude is > 0.0001f and < 6f)
                {
                    push += d.normalized * 5f;
                }
            }
            vel = Vector2.ClampMagnitude(vel + push * dt, Speed);
            me.localScale = new Vector3(want.x > 0f ? -1f : 1f, 1f, 1f);
        }
        me.position = p + (Vector3)(vel * dt) + new Vector3(0f, Mathf.Sin(age * 3f) * 0.35f * dt, 0f);
        if (age > Life)
        {
            End("balloon_Leave");
        }
    }
}

/// <summary>发作时甩出来的脓液弹：抛物线落下，碰到大黄蜂掉一格血，落地拍扁碎掉。</summary>
internal sealed class Glob : MonoBehaviour
{
    private const float Gravity = 21f, Life = 4.5f;
    internal static int Thrown, Landed;
    /// <summary>还在飞、还能伤人的。</summary>
    internal static readonly System.Collections.Generic.List<Glob> Air = new();
    private SpriteRenderer pic = null!;
    private Collider2D touch = null!;
    private FxAtlas.Clip clip = null!;
    private Vector2 vel;
    private float t, age, size;
    private int stage;

    internal static void Throw(Scene scene, Vector3 from, Vector2 v, float size)
    {
        SpriteRenderer r = FxAtlas.Renderer("Infected Glob", null, (int)PhysLayers.ENEMY_ATTACK);
        GameObject g = r.gameObject;
        g.SetActive(false);
        SceneManager.MoveGameObjectToScene(g, scene);
        DamageHero d = Hurt.Arm(g, 0.30f);
        Glob b = g.AddComponent<Glob>();
        d.HeroDamaged += () => b.Burst();
        b.pic = r;
        b.touch = g.GetComponent<Collider2D>();
        b.clip = FxAtlas.Get("glob_fly");
        b.vel = v;
        b.size = size;
        b.t = Random.value;
        r.sprite = b.clip.Frames[0];
        from.z = 0.002f;
        g.transform.position = from;
        g.transform.localScale = new Vector3(size, size, 1f);
        g.SetActive(true);
        Air.Add(b);
        Thrown++;
    }

    /// <summary>她一死，还在飞的当场碎掉，不再伤人。</summary>
    internal static void PopAll()
    {
        foreach (Glob b in Air.ToArray())
        {
            if (b != null)
            {
                b.Burst();
            }
        }
        Air.Clear();
    }

    private void OnDestroy() => Air.Remove(this);

    private void Burst()
    {
        if (stage > 0)
        {
            return;
        }
        stage = 2;
        Air.Remove(this);
        touch.enabled = false;
        clip = FxAtlas.Get("glob_pop");
        t = 0f;
        InfectionFx.Splash(transform.position, 5);
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        t += dt;
        age += dt;
        pic.sprite = clip.At(t, stage == 0);
        pic.color = Goo.Near(transform.position);
        if (stage > 0)
        {
            if (t >= clip.Length)
            {
                if (stage++ == 1)
                {
                    clip = FxAtlas.Get("glob_pop");
                    t = 0f;
                }
                else
                {
                    Destroy(gameObject);
                }
            }
            return;
        }
        vel.y = Mathf.Max(vel.y - Gravity * dt, -24f);
        Vector3 p = transform.position;
        Vector2 step = vel * dt;
        RaycastHit2D hit = Physics2D.Raycast(p, step.normalized, step.magnitude + 0.1f, 1 << (int)PhysLayers.TERRAIN);
        if (hit.collider != null && !hit.collider.isTrigger && age > 0.08f)
        {
            Landed++;
            stage = 1;
            Air.Remove(this);
            touch.enabled = false;
            clip = FxAtlas.Get("glob_land");
            t = 0f;
            transform.SetPositionAndRotation(new Vector3(hit.point.x, hit.point.y, p.z), Quaternion.FromToRotation(Vector3.up, hit.normal));
            InfectionFx.Splash(transform.position, 3);
            if (Goo.On && hit.normal.y > 0.6f && Random.value < 0.3f)
            {
                Goo.Puddle(gameObject.scene, hit.point, hit.normal, Random.Range(0.8f, 1.4f), Random.Range(4f, 6f));
            }
            return;
        }
        transform.position = p + (Vector3)step;
        transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(vel.y, vel.x) * Mathf.Rad2Deg);
        transform.localScale = new Vector3(size * (1f + vel.magnitude * 0.012f), size, 1f);
        if (age > Life)
        {
            Destroy(gameObject);
        }
    }
}

internal static class Hurt
{
    /// <summary>碰到大黄蜂掉一格血的圆形判定。物体要先是关着的。</summary>
    internal static DamageHero Arm(GameObject g, float radius)
    {
        Rigidbody2D rb = g.AddComponent<Rigidbody2D>();
        rb.bodyType = RigidbodyType2D.Kinematic;
        rb.useFullKinematicContacts = false;
        CircleCollider2D c = g.AddComponent<CircleCollider2D>();
        c.isTrigger = true;
        c.radius = radius;
        DamageHero d = g.AddComponent<DamageHero>();
        d.damageDealt = 1;
        d.hazardType = HazardType.ENEMY;
        d.OnDamagedHero = new UnityEvent();
        d.ClashEvents = new DamageHero.ClashEventsWrapper { OnClashUp = new UnityEvent(), OnClashDown = new UnityEvent(), OnClashLeft = new UnityEvent(), OnClashRight = new UnityEvent() };
        return d;
    }
}