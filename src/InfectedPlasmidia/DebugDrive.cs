using System;
using System.Collections;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace InfectedPlasmidia;

/// <summary>
/// 开发自测用，只有启动进程带环境变量 IPT_SLOT 才会存在：读档、传送进场、开打、定时截图、退出。
/// 整个过程禁止写存档。普通玩家不会碰到。
/// </summary>
internal sealed class DebugDrive : MonoBehaviour
{
    private static int slot;
    private static string dir = "";
    private float shotEvery = 1.2f;
    private float nextShot = float.MaxValue;
    private int shots;
    private string stage = "boot";
    private float lastShot, closeUp;

    internal static bool Wanted()
    {
        if (Environment.GetEnvironmentVariable("IPT_NOSAVE") == "1")
        {
            if (!SaveRedirect.On)
            {
                BlockSaves();       // 神居自检时用：只拦写档，不接管流程。存档是独立副本时照常写
            }
            return false;
        }
        if (!int.TryParse(Environment.GetEnvironmentVariable("IPT_SLOT") ?? "", out slot) || slot <= 0)
        {
            return false;
        }
        dir = Environment.GetEnvironmentVariable("IPT_SHOTS") ?? "";
        if (dir.Length == 0)
        {
            return false;
        }
        Directory.CreateDirectory(dir);
        return BlockSaves();
    }

    private static bool BlockSaves()
    {
        Harmony h = new(Plugin.Id + ".test");
        HarmonyMethod no = new(typeof(DebugDrive), nameof(NoWrite)), noV = new(typeof(DebugDrive), nameof(NoWriteVoid));
        int n = 0;
        foreach (Type t in new[] { typeof(DesktopPlatform), typeof(Platform) })
        {
            foreach (System.Reflection.MethodInfo m in AccessTools.GetDeclaredMethods(t))
            {
                if (m.IsAbstract || m.Name is not ("WriteSaveSlot" or "ClearSaveSlot" or "CreateSaveRestorePoint" or "WriteSaveBackup" or "DeleteRestorePointsForSlot" or "DeleteVersionBackupsForSlot"))
                {
                    continue;
                }
                h.Patch(m, Array.Exists(m.GetParameters(), p => p.Name == "callback") ? no : noV);
                n++;
            }
        }
        h.Patch(AccessTools.Method(typeof(HeroBox), "TakeDamageFromDamager"), new HarmonyMethod(typeof(DebugDrive), nameof(Touched)));
        if (n < 6)
        {
            Plugin.Log.LogError($"TEST: only {n} save writers blocked, the test will not run");
            return false;
        }
        Plugin.Log.LogInfo($"TEST: {n} save writers blocked");
        return true;
    }

    private static bool NoWrite(Action<bool> callback)
    {
        Plugin.Log.LogInfo("TEST: a save write was blocked");
        callback?.Invoke(true);
        return false;
    }

    private static bool NoWriteVoid() => false;

    private static readonly System.Collections.Generic.Dictionary<string, int> touches = new();

    private static void Touched(DamageHero damageHero)
    {
        if (damageHero != null)
        {
            touches[damageHero.name] = touches.TryGetValue(damageHero.name, out int k) ? k + 1 : 1;
        }
    }

    private void Start() => StartCoroutine(Guard(Run()));

    private IEnumerator Guard(IEnumerator r)
    {
        float t0 = Time.realtimeSinceStartup;
        while (true)
        {
            object? cur;
            try
            {
                if (!r.MoveNext())
                {
                    break;
                }
                cur = r.Current;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("TEST failed at " + stage + ": " + e);
                break;
            }
            if (Time.realtimeSinceStartup - t0 > 260f)
            {
                Plugin.Log.LogError("TEST timeout at " + stage);
                break;
            }
            yield return cur;
        }
        nextShot = float.MaxValue;
        Plugin.Log.LogInfo($"TEST END, {shots} shots");
        yield return new WaitForSecondsRealtime(1f);
        Application.Quit();
    }

    private void Update()
    {
        AudioListener.volume = 0f;
        if (nextShot < float.MaxValue && (Mechanics.Fitting || Time.time < closeUp))
        {
            nextShot = Mathf.Min(nextShot, lastShot + 0.3f);
        }
        if (Time.unscaledTime >= nextShot)
        {
            lastShot = Time.unscaledTime;
            nextShot = Time.unscaledTime + shotEvery;
            StartCoroutine(Shoot());
        }
        if (PlayerData.instance != null && stage != "boot")
        {
            PlayerData.instance.isInvincible = true;
        }
    }

    private readonly System.Collections.Generic.HashSet<int> seen = new();
    private readonly System.Collections.Generic.HashSet<string> told = new();

    /// <summary>找漏网的：开打以后才出现、插件又没管过的特效，记下是谁。</summary>
    private void Strangers(bool baseline)
    {
        foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            ParticleSystem? ps = r is ParticleSystemRenderer ? r.GetComponent<ParticleSystem>() : null;
            if (!r.enabled || !r.isVisible || ps != null && ps.particleCount == 0 || r is SpriteRenderer { color: { a: < 0.03f } })
            {
                continue;
            }
            Component c = ps != null ? ps : r is SpriteRenderer ? r : r.GetComponent<tk2dBaseSprite>() is { } tk ? tk : r;
            if (!seen.Add(c.GetInstanceID()) || baseline || Infector.Knows(c))
            {
                continue;
            }
            string path = r.name;
            for (Transform t = r.transform.parent; t != null; t = t.parent)
            {
                path = t.name + "/" + path;
            }
            Material m = r.sharedMaterial;
            string tex = r is SpriteRenderer s ? (s.sprite != null ? s.sprite.name : "-") + " #" + ColorUtility.ToHtmlStringRGBA(s.color) : m != null && m.HasProperty("_MainTex") && m.mainTexture != null ? m.mainTexture.name : "-";
            if (told.Add(path + tex))
            {
                Plugin.Log.LogInfo($"TEST stranger@{shots}: {c.GetType().Name} {path} [{tex}]");
            }
        }
    }

    private Grabber? grabber;

    // 桌面会话断开时 Unity 不渲染直接画到屏幕上的镜头：截屏是全黑的，黑暗镜头也没画过，单独重画主镜头会错误地发暗。
    // 所以用游戏自己的“内部渲染分辨率”（CameraRenderScaled）把主镜头接到 1600x900 的贴图上，手动带动一次，之后每帧就照常画；
    // 再在主镜头后处理的最后一步抄一份：抄到的就是游戏真正画出来的（没有界面）。
    private IEnumerator Shoot()
    {
        Strangers(shots < 1);
        Camera? main = GameCameras.SilentInstance != null ? GameCameras.SilentInstance.mainCamera : null;
        if (main == null)
        {
            yield break;
        }
        if (grabber == null)
        {
            System.Reflection.FieldInfo res = typeof(CameraRenderScaled).GetField("Resolution");
            res.SetValue(null, Activator.CreateInstance(res.FieldType, 1600, 900));
            grabber = main.gameObject.AddComponent<Grabber>();
        }
        string path = Path.Combine(dir, $"{++shots:000}-{stage}.jpg");
        grabber.Path = path;
        yield return new WaitForEndOfFrame();
        if (grabber.Path == null)
        {
            yield break;            // 这一帧游戏自己画了
        }
        grabber.Path = null;
        Camera? hud = GameCameras.SilentInstance != null ? GameCameras.SilentInstance.hudCamera : null;
        Camera[] cams = Array.FindAll(Camera.allCameras, c => c != hud);
        Array.Sort(cams, (a, b) => a.depth.CompareTo(b.depth));
        for (int pass = 0; pass < 3; pass++)
        {
            grabber.Path = pass == 2 ? path : null;         // 前两遍让黑暗镜头和主镜头建好贴图、对上尺寸
            foreach (Camera c in cams)
            {
                c.Render();
            }
        }
        if (++kicks <= 3)
        {
            Plugin.Log.LogInfo($"TEST: cameras started by hand, shot {shots} {(grabber.Path == null ? "taken" : "NOT taken")}: " + string.Join(", ", Array.ConvertAll(cams, c => $"{c.name} {c.pixelWidth}x{c.pixelHeight} rt {(c.targetTexture != null ? c.targetTexture.name : "-")}")));
        }
        grabber.Path = null;
    }

    private int kicks;

    private sealed class Grabber : MonoBehaviour
    {
        internal string? Path;
        private string size = "";

        // 平时由 ClearCamera 清屏；主镜头画进贴图时没人清，上一帧会从半透明的地方透出来（灰色残影）
        private void OnPreRender() => GL.Clear(true, true, Color.black);

        private void OnRenderImage(RenderTexture src, RenderTexture dst)
        {
            Graphics.Blit(src, dst);
            if (Path == null)
            {
                return;
            }
            string path = Path;
            Path = null;
            if (size != $"{src.width}x{src.height}")
            {
                size = $"{src.width}x{src.height}";
                Plugin.Log.LogInfo($"TEST: screen {Screen.width}x{Screen.height}, the game draws {size}");
            }
            RenderTexture was = RenderTexture.active, rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            Texture2D t = new(src.width, src.height, TextureFormat.RGB24, false);
            t.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0);
            RenderTexture.active = was;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(path, t.EncodeToJPG(90));
            Destroy(t);
        }
    }

    private static bool Playing(GameManager gm) => gm != null && !gm.IsMenuScene() && HeroController.SilentInstance != null && gm.GameState == GlobalEnums.GameState.PLAYING;

    private IEnumerator Run()
    {
        while (GameManager.UnsafeInstance == null || !GameManager.UnsafeInstance.IsMenuScene() || UIManager.instance == null)
        {
            yield return null;
        }
        GameManager gm = GameManager.UnsafeInstance;
        yield return new WaitForSecondsRealtime(6f);
        Plugin.Log.LogInfo($"TEST: loading slot {slot}");
        stage = "load";
        gm.LoadGameFromUI(slot);
        while (!Playing(gm))
        {
            yield return null;
        }
        yield return new WaitForSecondsRealtime(1.5f);
        PlayerData pd = PlayerData.instance;
        pd.encounteredBlueAngel = true;
        pd.defeatedBlueAngel = false;
        Plugin.Log.LogInfo($"TEST: in {gm.GetSceneNameString()}, going to {Plugin.BossScene}");
        stage = "travel";
        yield return Go(gm, Plugin.BossScene, "right1");
        if (Environment.GetEnvironmentVariable("IPT_AGAIN") == "1")
        {
            // 打一半离开再回来：颜色要放回去，再进场要重新换上
            yield return new WaitForSecondsRealtime(4f);
            TransitionPoint exit = Array.Find(FindObjectsByType<TransitionPoint>(FindObjectsInactive.Include, FindObjectsSortMode.None), p => p.name == "right1");
            if (exit == null)
            {
                Plugin.Log.LogError("TEST: no exit right1");
                yield break;
            }
            Plugin.Log.LogInfo($"TEST: leaving to {exit.targetScene}/{exit.entryPoint} and coming back");
            yield return Go(gm, exit.targetScene, exit.entryPoint);
            yield return new WaitForSecondsRealtime(2f);
            yield return Go(gm, Plugin.BossScene, "right1");
        }
        stage = "intro";
        HeroController hc = HeroController.instance;
        hc.transform.position = new Vector3(43.5f, 12.5f, hc.transform.position.z);
        hc.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
        nextShot = 0f;
        float t0 = Time.time;
        HealthManager hm = null!;
        while (Time.time - t0 < 40f)
        {
            if (hm == null)
            {
                GameObject? root = Array.Find(SceneManager.GetSceneByName(Plugin.BossScene).GetRootGameObjects(), g => g.name == Plugin.BossRoot);
                Transform? b = root != null ? root.transform.Find(Plugin.BossName) : null;
                hm = b != null ? b.GetComponent<HealthManager>() : null!;
            }
            if (hm != null && hm.gameObject.activeInHierarchy && hm.GetComponent<Renderer>().enabled && !hm.IsInvincible && Time.time - t0 > 8f)
            {
                break;
            }
            yield return null;
        }
        if (hm == null)
        {
            Plugin.Log.LogError("TEST: no boss in the scene");
            yield break;
        }
        int max = hm.hp;
        Plugin.Log.LogInfo($"TEST: fight on after {Time.time - t0:F1}s, hp {max}");
        string plan = Environment.GetEnvironmentVariable("IPT_PLAN") ?? "100:22,72:18,48:18,28:18";
        foreach (string step in plan.Split(','))
        {
            string[] kv = step.Split(':');
            bool wantDeath = kv[0].EndsWith("x", StringComparison.Ordinal);      // 60x:20 = 只剩一格血时抓一次（被抓死）
            bool wantGrab = wantDeath || kv[0].EndsWith("g", StringComparison.Ordinal);       // 74g:20 = 这一段里强制抓一次
            kv[0] = kv[0].TrimEnd('g', 'x');
            stage = "hp" + kv[0];
            float grabAt = Time.time + 11f;
            if (hm == null || hm.isDead)
            {
                break;
            }
            hm.hp = Mathf.Max(1, max * int.Parse(kv[0]) / 100);
            hc.MaxHealth();         // 大黄蜂站着不动，不回血撑不到最后
            Plugin.Log.LogInfo($"TEST: stage {stage}, hp {hm.hp}");
            float end = Time.time + float.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture), nextHit = Time.time + 1f;
            while (Time.time < end && hm != null && !hm.isDead)
            {
                if (wantGrab && Time.time > grabAt)
                {
                    wantGrab = false;
                    closeUp = Time.time + (wantDeath ? 12f : 6f);
                    if (wantDeath)
                    {
                        PlayerData.instance.health = 1;
                        PlayerData.instance.healthBlue = 0;
                    }
                    stage = "grab" + kv[0];
                    PlayMakerFSM g = Array.Find(hm.transform.parent.Find("Grab Cutscene Control").GetComponents<PlayMakerFSM>(), f => f.FsmName == "Control");
                    Plugin.Log.LogInfo($"TEST: forcing the grab cutscene from [{g.ActiveStateName}]");
                    g.SendEvent("HORNET CAUGHT");
                }
                if (Time.time > nextHit)
                {
                    nextHit = Time.time + 2.3f;
                    Hit(hm, 3);
                    // 气球也砍一只：走游戏自己的受击入口，隔一次砍一次，留一些去碰大黄蜂
                    // 第一段不砍，让气球追上来；顺便在大黄蜂头顶丢一颗脓液弹
                    if (stage == "hp100" && ++swings % 3 == 0)
                    {
                        Glob.Throw(hm.gameObject.scene, hc.transform.position + new Vector3(0f, 4f, 0f), Vector2.zero, 0.85f);
                    }
                    else if (stage != "hp100" && ++swings % 3 == 0 && Balloon.Alive.Count > 0)
                    {
                        Strike(Balloon.Alive[0].gameObject);
                    }
                }
                yield return null;
            }
        }
        Plugin.Log.LogInfo($"TEST: fits {Mechanics.Fits}, balloons {Balloon.Made} made {Balloon.Cut} cut, globs {Glob.Thrown} thrown {Glob.Landed} landed; touched: {string.Join(", ", System.Linq.Enumerable.Select(touches, kv => kv.Key + " x" + kv.Value))}");
        Camera cam = GameCameras.instance.mainCamera;
        Plugin.Log.LogInfo($"TEST: camera sorting {cam.transparencySortMode}");
        stage = "kill";
        hc.MaxHealth();
        float t1 = Time.time;
        while (hm != null && !hm.isDead && Time.time - t1 < 40f)
        {
            Hit(hm, 400);
            yield return new WaitForSeconds(0.5f);
        }
        Plugin.Log.LogInfo($"TEST: dead={(hm == null || hm.isDead)} after {Time.time - t1:F1}s");
        stage = "death";
        shotEvery = 0.45f;
        yield return new WaitForSeconds(8f);
        if (Environment.GetEnvironmentVariable("IPT_AGAIN") == "1")
        {
            // 打完离场：对象池里的特效要变回原色
            stage = "left";
            TransitionPoint exit = Array.Find(FindObjectsByType<TransitionPoint>(FindObjectsInactive.Include, FindObjectsSortMode.None), p => p.name == "right1");
            yield return Go(gm, exit.targetScene, exit.entryPoint);
            yield return new WaitForSeconds(2f);
        }
    }

    private static IEnumerator Go(GameManager gm, string scene, string gate)
    {
        gm.BeginSceneTransition(new GameManager.SceneLoadInfo
        {
            SceneName = scene,
            EntryGateName = gate,
            PreventCameraFadeOut = false,
            WaitForSceneTransitionCameraFade = true,
            Visualization = GameManager.SceneLoadVisualizations.Default,
            AlwaysUnloadUnusedAssets = true,
        });
        yield return new WaitForSecondsRealtime(2f);
        while (gm.GetSceneNameString() != scene || !Playing(gm))
        {
            yield return null;
        }
        yield return new WaitForSecondsRealtime(1f);
    }

    private int swings;

    private static void Strike(GameObject g) => HitTaker.Hit(g, Swing(5));

    private static void Hit(HealthManager hm, int damage) => hm.Hit(Swing(damage));

    private static HitInstance Swing(int damage) => new()
        {
            Source = HeroController.instance.gameObject,
            AttackType = AttackTypes.Nail,
            DamageDealt = damage,
            Direction = 0f,
            MagnitudeMultiplier = 1f,
            Multiplier = 1f,
            IsHeroDamage = true,
            NailElement = NailElements.None,
        };
}