using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>
/// 出招间隙偶尔抽一下：0.15 到 0.3 秒，血越少越频繁。只动画面：抽的时候把要画的网格换成一份歪过的，
/// 抽完换回去。她的位置、碰撞体、动画、状态机和 tk2d 自己的网格都不碰。
/// </summary>
internal sealed class Twitch : MonoBehaviour
{
    /// <summary>只在这些状态里抽：待机、飘移、收招。发作、抓取、晕眩、潜水、护罩、瞬移都不在里面。</summary>
    private static readonly HashSet<string> calm = new()
    {
        "Idle", "Start Idle", "Upgrade Heatseekers?", "Will Drift?", "Drift F", "Drift F End", "Drift B", "Drift B End", "Recover", "Heal?",
    };

    internal static int Count;
    private PlayMakerFSM? control;
    private HealthManager? health;
    private MeshFilter filter = null!;
    private Renderer body = null!;
    private Pustules? skin;
    private Mesh? own, theirs;
    private float wait = 5f, left, step, side = 1f;
    private Vector2 jerk;

    private void Awake()
    {
        control = GetComponents<PlayMakerFSM>().FirstOrDefault(f => f.FsmName == "Control");
        health = GetComponent<HealthManager>();
        filter = GetComponent<MeshFilter>();
        body = GetComponent<Renderer>();
        skin = GetComponent<Pustules>();
    }

    private bool Calm() => Plugin.Twitches.Value && control != null && body.enabled && !Mechanics.Fitting && health is { isDead: false } && calm.Contains(control.ActiveStateName);

    private float Next()
    {
        float hp = health != null ? Mathf.Clamp01(health.hp / Mathf.Max(1f, Mechanics.MaxHp)) : 1f;
        return Mathf.Lerp(2.2f, 6f, hp) * Random.Range(0.75f, 1.45f);
    }

    // 先在 Update 里定好这一帧歪多少，脓包和身体在 LateUpdate 里用同一个数
    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || filter == null || control == null)
        {
            return;
        }
        if (left <= 0f)
        {
            wait -= dt;
            if (wait > 0f || !Calm())
            {
                return;
            }
            left = Random.Range(0.16f, 0.28f);
            step = 0f;
            Count++;
            Plugin.Log.Log(Count <= 5 ? BepInEx.Logging.LogLevel.Info : BepInEx.Logging.LogLevel.Debug, $"twitch in [{control.ActiveStateName}]");
            if (skin != null)
            {
                skin.Punch(0.7f);
            }
        }
        left -= dt;
        if (left <= 0f || !Calm())
        {
            Restore();
            wait = Next();
            return;
        }
        step -= dt;
        if (step <= 0f)
        {
            // 一顿一顿地左右甩，不是平滑的晃
            step = Random.Range(0.035f, 0.06f);
            side = -side;
            jerk = new Vector2(side * Random.Range(0.08f, 0.15f), Random.Range(-0.03f, 0.03f));
        }
        if (skin != null)
        {
            skin.Jerk = jerk;
        }
    }

    private void LateUpdate()
    {
        if (left <= 0f)
        {
            return;
        }
        if (Calm())
        {
            Draw();
        }
        else
        {
            Restore();
        }
    }

    private void Draw()
    {
        if (filter.sharedMesh != own || theirs == null)
        {
            theirs = filter.sharedMesh;
        }
        if (theirs == null || theirs.vertexCount == 0)
        {
            return;
        }
        if (own == null)
        {
            own = new Mesh { name = "Infected twitch", hideFlags = HideFlags.DontSave };
            own.MarkDynamic();
        }
        // tk2d 只管往自己的网格里写，这里每帧照抄一份再歪
        Vector3[] v = theirs.vertices;
        float low = v[0].y, high = low;
        foreach (Vector3 p in v)
        {
            low = Mathf.Min(low, p.y);
            high = Mathf.Max(high, p.y);
        }
        for (int i = 0; i < v.Length; i++)
        {
            v[i] += (Vector3)(jerk * Pustules.Lean(v[i].y, low, high));
        }
        own.Clear();
        own.vertices = v;
        own.normals = theirs.normals;
        own.tangents = theirs.tangents;
        own.uv = theirs.uv;
        own.colors32 = theirs.colors32;
        own.triangles = theirs.triangles;
        own.bounds = theirs.bounds;         // tk2d 用包围盒的 z 排前后，不能重算
        filter.sharedMesh = own;
    }

    private void Restore()
    {
        left = 0f;
        if (filter != null && own != null && filter.sharedMesh == own)
        {
            filter.sharedMesh = theirs;
        }
        theirs = null;
        if (skin != null)
        {
            skin.Jerk = Vector2.zero;
        }
    }

    private void OnDisable() => Restore();

    private void OnDestroy()
    {
        if (own != null)
        {
            Destroy(own);
        }
    }
}
