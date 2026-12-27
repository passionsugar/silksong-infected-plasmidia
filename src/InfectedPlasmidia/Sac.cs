using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>
/// 护罩改成脓囊：原版缩进护罩是回血（生命血的特点），被感染以后一滴不回，改成憋着。
/// 越憋越鼓，边鼓边漏脓液弹；五秒内打破只溅一小圈，她还会晕一下；没打破就整个炸开，接着掉一阵脓液雨。
/// </summary>
internal static class Sac
{
    internal const float Hold = 5f;
    private const float Dazed = 1.5f, Bigger = 0.20f, Radius = 3.7f, Last = 1.1f;
    private const float RainAfter = 0.75f, RainFor = 2.6f, Left = 24.5f, Right = 47f, Top = 21.5f;
    private const int Drops = 15, Volleys = 3, PerVolley = 12;
    private static readonly HashSet<string> inside = new()
    {
        "Bubble Form 2", "Bubble Idle", "Bubble Hit", "Idle Anim", "HP High", "HP Mid", "HP Low", "Bubble Damage", "Bubble Bonk",
    };

    private static bool edited, warned;
    private static string was = "";
    private static float leak, loop, big = 1f, volleyAt, rainAt;
    private static int volleys, drops;
    private static readonly List<float> lanes = new();
    private static Vector3 centre;
    private static Transform? bubble, bonker;
    private static tk2dBaseSprite? skin;

    internal static int Swollen, Broken, Blown, Leaked, Rained;
    /// <summary>她正缩在脓囊里。</summary>
    internal static bool Inside { get; private set; }

    internal static void Reset()
    {
        Size(1f);
        edited = warned = Inside = false;
        was = "";
        volleys = drops = 0;
        lanes.Clear();
        bubble = bonker = null;
        skin = null;
    }

    private static FsmStateAction Copy(FsmStateAction from, FsmState to)
    {
        FsmStateAction a = (FsmStateAction)Activator.CreateInstance(from.GetType());
        foreach (FieldInfo f in from.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
        {
            f.SetValue(a, f.GetValue(from));
        }
        a.Init(to);
        return a;
    }

    internal static void Edit(Fsm fsm)
    {
        if (!Plugin.Sacs.Value || !FxAtlas.Ready)
        {
            return;
        }
        FsmState form1 = fsm.GetState("Bubble Form 1"), form2 = fsm.GetState("Bubble Form 2"), break1 = fsm.GetState("Bubble Break 1"),
            break2 = fsm.GetState("Bubble Break 2"), end1 = fsm.GetState("Bubble End 1"), start = fsm.GetState("Start Idle");
        CallMethodProper? heal = form2?.Actions.OfType<CallMethodProper>().FirstOrDefault(a => a.behaviour.Value == nameof(LifebloodState));
        SetFloatValue? time = form1?.Actions.OfType<SetFloatValue>().FirstOrDefault(a => a.floatVariable.Name == "Bubble Time");
        Tk2dPlayAnimationWithEvents? shrink = end1?.Actions.OfType<Tk2dPlayAnimationWithEvents>().FirstOrDefault();
        FsmTransition? next = break2?.Transitions.FirstOrDefault(t => t.EventName == FsmEvent.Finished.Name);
        if (heal == null || time == null || shrink == null || next == null || start == null || break1 == null)
        {
            Plugin.Log.LogError("her shield states changed, she keeps the original healing shield");
            return;
        }
        heal.Enabled = false;                       // 不回血
        time.floatValue.Value = Hold;
        shrink.clipName.Value = "Bubble Break";     // 时间到了是炸开，不是收回去
        foreach (PlayAudioEvent a in end1!.Actions.OfType<PlayAudioEvent>())
        {
            a.Enabled = false;                      // 回血完成的声音
        }
        FsmStateAction? quake = break1.Actions.FirstOrDefault(a => a.GetType().Name.StartsWith("DoCameraShake", StringComparison.Ordinal));
        if (quake != null)
        {
            end1.Actions = end1.Actions.Append(Copy(quake, end1)).ToArray();
        }
        FsmState daze = new(fsm) { Name = "Sac Daze" };
        DazeAction act = new();
        daze.Actions = new FsmStateAction[] { act };
        act.Init(daze);
        daze.Transitions = new[] { new FsmTransition { FsmEvent = FsmEvent.Finished, ToState = start.Name, ToFsmState = start } };
        fsm.States = fsm.States.Append(daze).ToArray();
        next.ToState = daze.Name;
        next.ToFsmState = daze;
        edited = true;
        Plugin.Log.LogInfo($"her healing shield is a swelling sac now: no healing, bursts after {Hold} seconds");
    }

    internal static void Tick(GameObject boss, PlayMakerFSM? brain, HealthManager? health)
    {
        if (!edited || brain == null)
        {
            return;
        }
        if (health == null || health.isDead)
        {
            volleys = drops = 0;
            Inside = false;
            Size(1f);
            return;
        }
        string now = brain.ActiveStateName;
        bool inNow = inside.Contains(now);
        if (inNow && !Inside)
        {
            Swollen++;
            leak = 0.7f;
            loop = 0f;
            warned = false;
            skin = boss.GetComponent<tk2dBaseSprite>();
            bubble = boss.transform.parent.Find("Blue Angel Bubble");
            bonker = boss.transform.Find("Bubble Bonker");
        }
        Inside = inNow;
        if (now != was)
        {
            // 状态有可能一帧里连过两个，第一、第二段都认
            if (now.StartsWith("Bubble Break", StringComparison.Ordinal) && !was.StartsWith("Bubble Break", StringComparison.Ordinal))
            {
                Broken++;
                Pop(boss.transform.position);
            }
            else if (now.StartsWith("Bubble End", StringComparison.Ordinal) && !was.StartsWith("Bubble End", StringComparison.Ordinal))
            {
                Blown++;
                Blow(boss.transform.position, brain);
            }
            was = now;
        }
        if (inNow)
        {
            Fill(boss, Mathf.Clamp01(1f - (brain.FsmVariables.FindFsmFloat("Bubble Time")?.Value ?? Hold) / Hold));
        }
        else if (big != 1f)
        {
            Size(1f);
        }
        if (volleys > 0 && Time.time >= volleyAt)
        {
            Volley(boss);
        }
        if (drops > 0 && Time.time >= rainAt)
        {
            Drop(boss);
        }
    }

    /// <summary>贴图、挨打的范围、弹开大黄蜂的范围一起变大。</summary>
    private static void Size(float k)
    {
        big = k;
        Vector3 v = new(k, k, 1f);
        if (skin != null)
        {
            skin.scale = v;
        }
        if (bubble != null)
        {
            bubble.localScale = v;
        }
        if (bonker != null)
        {
            bonker.localScale = v;
        }
    }

    private static void Fill(GameObject boss, float p)
    {
        float left = Hold * (1f - p), t = Time.time;
        float wobble = left < Last ? 0.022f * Mathf.Sin(t * 52f) : 0.008f * Mathf.Sin(t * (6f + 10f * p));
        Size(1f + Bigger * p * p * (3f - 2f * p) + wobble);
        centre = boss.transform.position;
        if (left < Last && t >= loop)
        {
            loop = t + 0.55f;
            Sounds.Play(warned ? "shake" : "fit", centre, 0.85f);
            warned = true;
        }
        leak -= Time.deltaTime;
        if (leak > 0f)
        {
            return;
        }
        leak = Mathf.Lerp(0.95f, 0.42f, p) * UnityEngine.Random.Range(0.85f, 1.15f);
        float a = UnityEngine.Random.Range(-165f, -15f) * Mathf.Deg2Rad;
        Vector2 d = new(Mathf.Cos(a), Mathf.Sin(a));
        Vector3 at = centre + (Vector3)(d * (Radius * big));
        Glob.Throw(boss.scene, at, new Vector2(d.x * UnityEngine.Random.Range(4f, 8f), d.y * 3f + 3f), UnityEngine.Random.Range(0.62f, 0.85f));
        InfectionFx.Splash(at, 4, 0.6f);
        Leaked++;
    }

    /// <summary>及时打破：只溅一小圈，不高，站在下面躲得开。</summary>
    private static void Pop(Vector3 at)
    {
        Size(1f);
        Sounds.Play("burst", at, 0.8f, 0.95f, 1.08f);
        InfectionFx.Splash(at, 20);
        GameObject? b = Infector.Boss;
        for (int i = 0; b != null && i < 6; i++)
        {
            float a = (i * 60f + UnityEngine.Random.Range(-12f, 12f)) * Mathf.Deg2Rad;
            Vector2 d = new(Mathf.Cos(a), Mathf.Sin(a));
            Glob.Throw(b.scene, at + (Vector3)(d * 1.6f), d * UnityEngine.Random.Range(4.5f, 7f) + Vector2.up * 3f, UnityEngine.Random.Range(0.62f, 0.8f));
        }
        Plugin.Log.LogDebug("the sac was broken in time");
    }

    /// <summary>没打破：炸三圈，再下一阵脓液雨。雨点的位置先分好格子再打乱，不会挤成一堵墙。</summary>
    private static void Blow(Vector3 at, PlayMakerFSM brain)
    {
        Size(1f);
        centre = at;
        if (brain.FsmVariables.FindFsmGameObject("Bubble Effect Burst")?.Value is { } fx && fx != null)
        {
            fx.SetActive(false);
            fx.SetActive(true);
        }
        volleys = Volleys;
        volleyAt = Time.time;
        lanes.Clear();
        for (int i = 0; i < Drops; i++)
        {
            lanes.Insert(UnityEngine.Random.Range(0, lanes.Count + 1), Left + (Right - Left) * (i + UnityEngine.Random.Range(0.25f, 0.75f)) / Drops);
        }
        drops = Drops;
        rainAt = Time.time + RainAfter;
        Plugin.Log.LogDebug("the sac blew up");
    }

    private static void Volley(GameObject boss)
    {
        int n = Volleys - volleys--;
        volleyAt = Time.time + 0.17f;
        for (int i = 0; i < PerVolley; i++)
        {
            float a = (n * 13f + i * 360f / PerVolley + UnityEngine.Random.Range(-6f, 6f)) * Mathf.Deg2Rad;
            Vector2 d = new(Mathf.Cos(a), Mathf.Sin(a));
            Glob.Throw(boss.scene, centre + (Vector3)(d * 2.2f), d * UnityEngine.Random.Range(9f, 14.5f) + Vector2.up * 4f, UnityEngine.Random.Range(0.75f, 1.05f));
        }
        InfectionFx.Splash(centre, 26, 1.5f);
        Sounds.Play("burst", centre, 1f - 0.15f * n, 0.85f, 0.98f);
    }

    private static void Drop(GameObject boss)
    {
        drops--;
        rainAt = Time.time + RainFor / Drops;
        float x = lanes[drops], y = Top;
        RaycastHit2D roof = Physics2D.Raycast(new Vector2(x, 15f), Vector2.up, Top - 15f, 1 << (int)GlobalEnums.PhysLayers.TERRAIN);
        if (roof.collider != null && !roof.collider.isTrigger)
        {
            y = roof.point.y - 0.5f;
        }
        Glob.Throw(boss.scene, new Vector3(x, y, 0f), new Vector2(0f, -1.5f), UnityEngine.Random.Range(0.7f, 0.95f));
        Rained++;
    }

    /// <summary>脓囊被打破：愣在原地抽一会儿，可以多砍几刀。</summary>
    private sealed class DazeAction : FsmStateAction
    {
        private float t;
        private Vector3 home;

        public override void OnEnter()
        {
            t = 0f;
            home = Owner.transform.position;
            if (Owner.GetComponent<Rigidbody2D>() is { } rb && rb != null)
            {
                rb.linearVelocity = Vector2.zero;
            }
            if (Owner.GetComponent<tk2dSpriteAnimator>() is { } an && an != null)
            {
                an.Play("Stun Stagger");
            }
        }

        public override void OnUpdate()
        {
            t += Time.deltaTime;
            float amp = 0.09f * (1f - 0.6f * t / Dazed);
            Owner.transform.position = home + new Vector3(Mathf.Sin(t * 58f) * amp, Mathf.Sin(t * 43f + 1f) * amp * 0.6f, 0f);
            if (t >= Dazed)
            {
                Finish();
            }
        }

        public override void OnExit() => Owner.transform.position = home;
    }
}
