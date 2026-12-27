using System;
using System.Linq;
using System.Reflection;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>
/// 改她的状态机：吼叫换成辐光的尖叫；每隔一群追踪弹，有一颗换成寄生气球；
/// 血量每过一个阶段（75%、50%、30%），下一次现身时先发作一次，再接着原来的流程走。
/// </summary>
internal static class Mechanics
{
    private const string FitState = "Infection Fit";
    private static readonly bool[] fitted = new bool[3];
    private static bool control, seekers, grab, pending;
    private static int groups, step;
    private static PlayMakerFSM? brain;
    private static HealthManager? health;
    private static Twitch? twitch;
    private static float behind;
    private static GameObject? cutscene;
    internal static int Fits;
    internal static bool Fitting { get; private set; }
    /// <summary>她自己的状态机开场时记下的满血（神居改过血量也对）。</summary>
    internal static float MaxHp => Threshold("Max HP");

    internal static void Reset()
    {
        control = seekers = grab = pending = Fitting = false;
        Array.Clear(fitted, 0, 3);
        groups = 0;
        cutscene = null;
        brain = null;
        health = null;
        twitch = null;
        behind = 0f;
        Pustules.Reset();
        Sac.Reset();
        Sunrise.Reset();
    }

    /// <summary>状态机要等物体第一次激活才初始化，之前改了会被它自己重新读一遍盖掉，所以每帧看一眼，改完为止。</summary>
    internal static void Tick(GameObject boss)
    {
        if (!(control && seekers && grab))
        {
            Try(ref control, boss, "Control", Control);
            Try(ref seekers, boss, "Ambient Heatseekers", Seekers);
            Transform g = boss.transform.parent.Find("Grab Cutscene Control");
            if (g != null)
            {
                Try(ref grab, g.gameObject, "Control", Grab);
                cutscene = g.Find("Lens Cutscene Grab") is { } c ? c.gameObject : null;
            }
        }
        Worsen(boss);
        Sac.Tick(boss, brain, health);
        // 抓取演出时大黄蜂动不了，场上的气球先破掉；她死了也一样
        if (Balloon.Alive.Count > 0 && (Sunrise.On || cutscene != null && cutscene.activeInHierarchy || boss.GetComponent<HealthManager>() is { isDead: true }))
        {
            Balloon.PopAll();
        }
    }

    private static int Threshold(string name) => brain != null ? brain.FsmVariables.FindFsmInt(name)?.Value ?? 0 : 0;

    /// <summary>
    /// 按血量兜底：正常是发作时恶化一级。原版会跳过第三阶段，要等她俯冲过才换阶段，发作也能在配置里关掉，
    /// 这些时候血量早就低了却没发作，等一阵子就让脓包自己长出来。
    /// </summary>
    private static void Worsen(GameObject boss)
    {
        if (brain == null)
        {
            brain = boss.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f.FsmName == "Control");
            health = boss.GetComponent<HealthManager>();
            return;
        }
        if (twitch == null && Plugin.Twitches.Value && control)
        {
            twitch = boss.GetComponent<Twitch>();
            if (twitch == null)
            {
                twitch = boss.AddComponent<Twitch>();
            }
        }
        int p2 = Threshold("P2 HP"), hp = health != null ? health.hp : 0;
        if (p2 <= 0 || hp <= 0 || Fitting || pending)
        {
            return;
        }
        int want = hp < Threshold("P4 HP") ? 3 : hp < Threshold("P3 HP") ? 2 : hp < p2 ? 1 : 0;
        int late = want - Pustules.Stage;
        if (late <= 0)
        {
            behind = 0f;
            return;
        }
        behind += Time.deltaTime;
        if (!Plugin.Fits.Value || !FxAtlas.Ready)
        {
            Pustules.Spread(want, "health");
        }
        else if (late > 1 && behind > 5f)
        {
            Pustules.Spread(want - 1, "health");        // 最后一级还留给发作
            behind = 0f;
        }
        else if (behind > 14f)
        {
            Pustules.Spread(want, "health");
        }
    }

    private static void Try(ref bool done, GameObject go, string name, Action<Fsm> edit)
    {
        if (done || !go.activeInHierarchy)
        {
            return;
        }
        PlayMakerFSM? pm = go.GetComponents<PlayMakerFSM>().FirstOrDefault(f => f.FsmName == name);
        if (pm == null || !pm.Fsm.Initialized)
        {
            return;
        }
        done = true;
        try
        {
            edit(pm.Fsm);
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"state machine {name}: {e}");
        }
    }

    private static void Swap(Fsm fsm, string state, string sound)
    {
        AudioClip? c = Plugin.Roars.Value ? Sounds.Get(sound) : null;
        PlayAudioEvent? a = fsm.GetState(state)?.Actions.OfType<PlayAudioEvent>().FirstOrDefault();
        if (a == null || c == null)
        {
            if (Plugin.Roars.Value)
            {
                Plugin.Log.LogWarning($"roar in [{state}] not replaced");
            }
            return;
        }
        Plugin.Log.LogInfo($"roar in [{state}]: {(a.audioClip.Value != null ? a.audioClip.Value.name : "-")} -> {c.name}");
        a.audioClip.Value = c;
    }

    private static void Prepend(FsmState s, FsmStateAction a, FsmEvent e, FsmState to)
    {
        a.Init(s);
        s.Actions = new[] { a }.Concat(s.Actions).ToArray();
        s.Transitions = s.Transitions.Append(new FsmTransition { FsmEvent = e, ToState = to.Name, ToFsmState = to }).ToArray();
    }

    private static void Control(Fsm fsm)
    {
        Swap(fsm, "Roar", "roar");
        Swap(fsm, "P3 Roar", "roar_far");
        Sac.Edit(fsm);
        if (!Plugin.Fits.Value || !FxAtlas.Ready)
        {
            return;
        }
        FsmState idle = fsm.GetState("Idle"), setIdle = fsm.GetState("Set Idle"), teleOut = fsm.GetState("Tele Out");
        FsmState[] steps = { fsm.GetState("Set P2"), fsm.GetState("P3 Pause"), fsm.GetState("Set P4") };
        if (idle == null || setIdle == null || teleOut == null || steps.Any(s => s == null))
        {
            Plugin.Log.LogError("her state machine changed, no infection fits");
            return;
        }
        FsmState fit = new(fsm) { Name = FitState };
        FitAction act = new();
        fit.Actions = new FsmStateAction[] { act };
        act.Init(fit);
        fit.Transitions = new[] { new FsmTransition { FsmEvent = FsmEvent.Finished, ToState = teleOut.Name, ToFsmState = teleOut } };
        fsm.States = fsm.States.Append(fit).ToArray();
        FsmEvent go = FsmEvent.GetFsmEvent("INFECTION FIT");
        for (int i = 0; i < 3; i++)
        {
            Prepend(steps[i], new Gate { Step = i, Go = go }, go, setIdle);
        }
        Prepend(idle, new Begin { Go = go }, go, fit);
        Plugin.Log.LogInfo("infection fits added at 75%, 50% and 30%");
    }

    private static void Seekers(Fsm fsm)
    {
        if (!Plugin.Balloons.Value || !FxAtlas.Ready)
        {
            return;
        }
        int n = 0;
        foreach (string name in new[] { "Spawn", "Spawn 2", "Spawn 3" })
        {
            FsmState? s = fsm.GetState(name);
            FsmStateAction[]? acts = s?.Actions;
            int i = acts == null ? -1 : Array.FindLastIndex(acts, a => a is SpawnObjectFromGlobalPool);
            if (i < 0)
            {
                continue;
            }
            BalloonSpawn b = new();
            foreach (FieldInfo f in typeof(SpawnObjectFromGlobalPool).GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                f.SetValue(b, f.GetValue(acts![i]));
            }
            b.Init(s);
            acts![i] = b;
            s!.Actions = acts;
            n++;
        }
        Plugin.Log.LogInfo($"parasite balloons mixed into {n} homing-shot states");
    }

    private static void Grab(Fsm fsm)
    {
        Swap(fsm, "Grab", "grab");
        Sunrise.Edit(fsm);
    }

    /// <summary>隔一群换一颗，场上最多三只。</summary>
    private static bool BalloonTurn() => ++groups % 2 == 0 && Balloon.Alive.Count < Balloon.Most && !pending;

    private sealed class BalloonSpawn : SpawnObjectFromGlobalPool
    {
        public override void OnEnter()
        {
            if (BalloonTurn())
            {
                storeObject.Value = Balloon.Spawn(Owner.scene);
                Finish();
                return;
            }
            base.OnEnter();
        }
    }

    /// <summary>换阶段的状态最前面：这一阶段还没发作过，就先走“现身待机”，发作完会再回到这里。</summary>
    private sealed class Gate : FsmStateAction
    {
        internal int Step;
        internal FsmEvent Go = null!;

        public override void OnEnter()
        {
            HealthManager? hm = Owner.GetComponent<HealthManager>();
            bool first = !fitted[Step] && hm != null && hm.hp > 0;        // 血已经打空了就不再发作
            for (int i = 0; i <= Step; i++)
            {
                fitted[i] = true;
            }
            if (first)
            {
                pending = true;
                step = Step + 1;
                Plugin.Log.LogInfo($"infection fit {Step + 1} of 3 at hp {hm!.hp}");
                Fsm.Event(Go);
                return;
            }
            Finish();
        }
    }

    private sealed class Begin : FsmStateAction
    {
        internal FsmEvent Go = null!;

        public override void OnEnter()
        {
            if (pending)
            {
                pending = false;
                Fsm.Event(Go);
                return;
            }
            Finish();
        }
    }

    /// <summary>发作：抽搐、脓包鼓起来（0.9 秒的预兆），然后向四周甩三轮脓液弹。</summary>
    private sealed class FitAction : FsmStateAction
    {
        private const float Warn = 0.9f, Gap = 0.38f, End = 2.25f;
        private float t, nextLoop, side;
        private int volleys;
        private Vector3 home;
        private Pustules? skin;

        public override void OnEnter()
        {
            Fits++;
            Fitting = true;
            Pustules.Spread(step, "fit");           // 新的脓包就在这次鼓起时长出来
            t = nextLoop = 0f;
            volleys = 0;
            side = UnityEngine.Random.value * 360f;
            home = Owner.transform.position;
            skin = Owner.GetComponent<Pustules>();
            if (Owner.GetComponent<Rigidbody2D>() is { } rb && rb != null)
            {
                rb.linearVelocity = Vector2.zero;
            }
            if (Owner.GetComponent<tk2dSpriteAnimator>() is { } an && an != null)
            {
                an.Play("Roar");
            }
            foreach (PlayMakerFSM f in Owner.GetComponents<PlayMakerFSM>())
            {
                if (f.FsmName == "Ambient Heatseekers")
                {
                    f.SendEvent("STOP HEATSEEKERS");        // 发作完回到 Phase Check 会重新开始
                }
            }
            if (skin != null)
            {
                skin.Swell = 1f;
            }
            Sounds.Play("fit", home, 0.9f);
            Plugin.Log.LogDebug("infection fit");
        }

        public override void OnUpdate()
        {
            t += Time.deltaTime;
            if (t >= nextLoop && t < Warn + Gap * 2f)
            {
                nextLoop = t + 0.6f;
                Sounds.Play("shake", home, 0.7f);
            }
            float amp = t < Warn ? 0.05f + 0.07f * t / Warn : t < End - 0.5f ? 0.10f : 0f;
            Owner.transform.position = home + new Vector3(Mathf.Sin(t * 61f) * amp, Mathf.Sin(t * 47f + 1f) * amp * 0.6f, 0f);
            if (volleys < 3 && t >= Warn + volleys * Gap)
            {
                const int n = 8;
                for (int i = 0; i < n; i++)
                {
                    float a = (side + volleys * 24f + i * 360f / n + UnityEngine.Random.Range(-7f, 7f)) * Mathf.Deg2Rad;
                    Vector2 d = new(Mathf.Cos(a), Mathf.Sin(a));
                    Glob.Throw(Owner.scene, home + (Vector3)(d * 0.9f), d * UnityEngine.Random.Range(8.5f, 12.5f) + Vector2.up * 4.5f, UnityEngine.Random.Range(0.72f, 0.98f));
                }
                InfectionFx.Splash(home, 16);
                Sounds.Play("burst", home, 0.75f, 0.92f, 1.08f);
                volleys++;
            }
            if (skin != null && volleys == 3)
            {
                skin.Swell = 0f;
            }
            if (t >= End)
            {
                Finish();
            }
        }

        public override void OnExit()
        {
            Fitting = false;
            Owner.transform.position = home;
            if (skin != null)
            {
                skin.Swell = 0f;        // 被打晕也会从这里出去
            }
        }
    }
}