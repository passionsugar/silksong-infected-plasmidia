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
    private static int slot, hitch;     // hitch：投技影片的前 1.5 秒里每帧故意卡这么多毫秒；负数是放到 1 秒时只卡一下
    private static int crawl;           // IPT_HITCH=all250：演出全程每帧都卡 250 毫秒
    private static bool breakFilm;      // IPT_HITCH=fail：黑下来以后让影片出错
    private static string dir = "";
    private float shotEvery = 1.2f;
    private float nextShot = float.MaxValue;
    private int shots;
    private string stage = "boot";
    private float lastShot, closeUp;
    private Transform? target;          // 特写跟着谁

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
        string slow = Environment.GetEnvironmentVariable("IPT_HITCH") ?? "";
        int.TryParse(slow, out hitch);
        breakFilm = slow == "fail";
        if (slow.StartsWith("all", StringComparison.Ordinal))
        {
            int.TryParse(slow.Substring(3), out crawl);
        }
        if (int.TryParse(Environment.GetEnvironmentVariable("IPT_CLOCK") ?? "", out int clock))
        {
            Sunrise.Clock = (UnityEngine.Video.VideoTimeUpdateMode)clock;
        }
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
        h.Patch(AccessTools.Method(typeof(ForceCameraAspect), nameof(ForceCameraAspect.AutoScaleViewportShared)), new HarmonyMethod(typeof(DebugDrive), nameof(Wide)));
        h.Patch(AccessTools.Method(typeof(HeroBox), "TakeDamageFromDamager"), new HarmonyMethod(typeof(DebugDrive), nameof(Touched)));
        h.Patch(AccessTools.Method(typeof(HutongGames.PlayMaker.Actions.DisplayBossTitle), "OnEnter"), postfix: new HarmonyMethod(typeof(DebugDrive), nameof(TitleShown)));
        if (DebugRecord.Wanted)
        {
            DebugRecord.Patch(h);
        }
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

    /// <summary>截图一律按 16:9 算视口：远程桌面缩成竖条时，游戏会加黑边，截出来只剩中间一条。</summary>
    private static bool Wide(ref Rect newViewPortRect, ref float heightMult, ref float __result)
    {
        newViewPortRect = new Rect(0f, 0f, 1f, 1f);
        heightMult = 1f;
        __result = 16f / 9f;
        return false;
    }

    private static readonly System.Collections.Generic.Dictionary<string, int> touches = new();

    private static void Touched(DamageHero damageHero)
    {
        if (damageHero != null)
        {
            touches[damageHero.name] = touches.TryGetValue(damageHero.name, out int k) ? k + 1 : 1;
        }
    }

    private static void TitleShown()
    {
        if (FindAnyObjectByType<DebugDrive>() is { } me)
        {
            me.StartCoroutine(me.Title());
        }
    }

    /// <summary>出场标题：写了什么字、字体里有没有这些字，再把界面镜头单独画一张（平时的截图里没有界面）。</summary>
    private IEnumerator Title()
    {
        for (int i = 1; i <= 3; i++)
        {
            yield return new WaitForSeconds(1f);
            foreach (TMProOld.TMP_Text t in ManagerSingleton<AreaTitle>.Instance.GetComponentsInChildren<TMProOld.TMP_Text>())
            {
                if (!string.IsNullOrEmpty(t.text))
                {
                    string miss = string.Concat(System.Linq.Enumerable.Where(t.text, c => !t.font.HasCharacter(c, true)));
                    Plugin.Log.LogInfo($"TEST title +{i}s: {t.name} = [{t.text}] font {t.font.name}, missing [{miss}]");
                }
            }
            Hud(Path.Combine(dir, $"title{i}.jpg"));
        }
    }

    /// <summary>界面镜头单独画一张。投技的影片也在这一层。</summary>
    private static void Hud(string file)
    {
        Camera hud = GameCameras.instance.hudCamera;
        RenderTexture rt = RenderTexture.GetTemporary(1600, 900, 24), old = hud.targetTexture, was = RenderTexture.active;
        CameraClearFlags flags = hud.clearFlags;
        Color back = hud.backgroundColor;
        hud.targetTexture = rt;
        hud.clearFlags = CameraClearFlags.SolidColor;
        hud.backgroundColor = new Color(0.1f, 0.1f, 0.14f);
        hud.Render();
        RenderTexture.active = rt;
        Texture2D pic = new(1600, 900, TextureFormat.RGB24, false);
        pic.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0);
        hud.targetTexture = old;
        hud.clearFlags = flags;
        hud.backgroundColor = back;
        RenderTexture.active = was;
        RenderTexture.ReleaseTemporary(rt);
        File.WriteAllBytes(file, pic.EncodeToJPG(92));
        Destroy(pic);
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
        if (!DebugRecord.On)
        {
            AudioListener.volume = 0f;
        }
        if (crawl > 0 && Sunrise.On)
        {
            System.Threading.Thread.Sleep(crawl);
        }
        if (breakFilm && Sunrise.On && Cut?.ActiveStateName == "Catch Effect")
        {
            breakFilm = false;
            Sunrise.Break();
        }
        if (hitch > 0 && Sunrise.Seconds is > 0f and < 1.5f)
        {
            System.Threading.Thread.Sleep(hitch);
        }
        else if (hitch < 0 && Sunrise.Seconds > 1f)
        {
            System.Threading.Thread.Sleep(-hitch);
            hitch = 0;
        }
        if (nextShot < float.MaxValue && (Mechanics.Fitting || Time.time < closeUp))
        {
            nextShot = Mathf.Min(nextShot, lastShot + (!stage.StartsWith("grab", StringComparison.Ordinal) ? 0.3f : Cut?.ActiveStateName is "Damage Cutscene" or "Deal Damage" ? 0.05f : 0.15f));
        }
        if (Time.unscaledTime >= nextShot && !DebugRecord.Wanted)      // 录音时不截图：截图会拖慢游戏，声音的先后就不准了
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

    /// <summary>这张截图里插件管着的、正画着的东西：名字、贴图、颜色、离大黄蜂多远。画面哪里不对就来这里查是谁。</summary>
    private static void Glows(string shot)
    {
        System.Text.StringBuilder b = new();
        Vector3 hero = HeroController.SilentInstance != null ? HeroController.SilentInstance.transform.position : Vector3.zero;
        foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            ParticleSystem? ps = r is ParticleSystemRenderer ? r.GetComponent<ParticleSystem>() : null;
            if (!r.enabled || !r.isVisible || ps != null && ps.particleCount == 0 || r is SpriteRenderer { color: { a: < 0.03f } })
            {
                continue;
            }
            Component c = ps != null ? ps : r is SpriteRenderer ? r : r.GetComponent<tk2dBaseSprite>() is { } tk ? tk : r;
            if (!Infector.Knows(c) && !r.name.StartsWith("Infect", StringComparison.Ordinal))
            {
                continue;
            }
            string path = r.name;
            for (Transform t = r.transform.parent; t != null && t.name != Plugin.BossRoot; t = t.parent)
            {
                path = t.name + "/" + path;
            }
            Material m = r.sharedMaterial;
            string what = r is SpriteRenderer s ? (s.sprite != null ? s.sprite.name : "-") + " #" + ColorUtility.ToHtmlStringRGBA(s.color)
                : c is tk2dBaseSprite k ? k.CurrentSprite.name + " #" + ColorUtility.ToHtmlStringRGBA(k.color)
                : ps != null ? $"x{ps.particleCount} #{ColorUtility.ToHtmlStringRGBA(ps.main.startColor.color)}" : "";
            Vector3 p = r.bounds.center;
            b.AppendLine($"{path} | {what} | {(m != null ? m.name + " / " + m.shader.name : "-")} | ({p.x:F1},{p.y:F1}) size {r.bounds.size.x:F1}x{r.bounds.size.y:F1} hero {Vector2.Distance(p, hero):F1}");
        }
        string dir = Path.Combine(Path.GetDirectoryName(shot)!, "near");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, Path.GetFileNameWithoutExtension(shot) + ".txt"), b.ToString());
    }

    private static Camera? far;

    /// <summary>抓取演出的远景：虚化镜头单独存一份，记下巨大本体在不在、画没画。</summary>
    private static void Backdrop(string shot)
    {
        System.Text.StringBuilder b = new();
        foreach (Camera c in Camera.allCameras)
        {
            b.Append($"{c.name} at {c.transform.position} clip {c.nearClipPlane:F1}-{c.farClipPlane:F1} depth {c.depth} rt {(c.targetTexture != null ? c.targetTexture.width + "x" + c.targetTexture.height : "-")}; ");
            if (c.name == "BlurCamera" && c.targetTexture is { } rt)
            {
                c.Render();         // 桌面断开时它自己画出来是全黑的：手动画好，这一帧先关掉它，别被盖掉
                c.enabled = false;
                far = c;
                RenderTexture was = RenderTexture.active, flat = RenderTexture.GetTemporary(rt.width, rt.height, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(rt, flat);
                RenderTexture.active = flat;
                Texture2D t = new(rt.width, rt.height, TextureFormat.RGB24, false);
                t.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                RenderTexture.active = was;
                RenderTexture.ReleaseTemporary(flat);
                string dir = Path.Combine(Path.GetDirectoryName(shot)!, "near");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, Path.GetFileNameWithoutExtension(shot) + "-blur.jpg"), t.EncodeToJPG(90));
                Destroy(t);
            }
        }
        for (int i = 0; i < BlurPlane.BlurPlaneCount; i++)
        {
            Renderer q = BlurPlane.GetBlurPlane(i).GetComponent<Renderer>();
            b.Append($"PLANE {q.bounds.center} size {q.bounds.size} on {q.enabled} seen {q.isVisible} mat {q.sharedMaterial.name}/{q.sharedMaterial.shader.name}; ");
        }
        foreach (SpriteRenderer sr in FindObjectsByType<SpriteRenderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (sr.name.StartsWith("Main Body", StringComparison.Ordinal) || sr.name is "Eye_Flare" or "black_fader_moon" or "flare_back" or "Blanker_white")
            {
                b.Append($"{sr.transform.root.name}/{(sr.transform.parent != null && sr.transform.parent.parent != null ? sr.transform.parent.parent.name : "-")}/{sr.name} [{(sr.sprite != null ? sr.sprite.name : "-")}] {sr.bounds.center} size {sr.bounds.size} a {sr.color.a:F2} seen {sr.isVisible}; ");
            }
        }
        Plugin.Log.LogInfo($"TEST backdrop {Path.GetFileNameWithoutExtension(shot)}: {b}");
    }

    private Grabber? grabber;
    private PlayMakerFSM? cut;

    /// <summary>投技演出的状态机。</summary>
    private PlayMakerFSM? Cut => cut != null ? cut : cut = target != null ? Array.Find(target.parent.Find("Grab Cutscene Control").GetComponents<PlayMakerFSM>(), x => x.FsmName == "Control") : null;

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
        Glows(path);
        if (stage.StartsWith("grab", StringComparison.Ordinal))
        {
            Backdrop(path);
            Hud(Path.Combine(dir, "near", Path.GetFileNameWithoutExtension(path) + "-hud.jpg"));
            Color f = ScreenFaderUtils.GetColour();
            PlayMakerFSM? g = Cut;
            Plugin.Log.LogInfo($"TEST film shot {shots} t {Time.time:F2} [{(g != null ? g.ActiveStateName : "-")}] {Sunrise.State}; fader {f}; health {PlayerData.instance.health}; fps {1f / Mathf.Max(0.001f, Time.smoothDeltaTime):F0}");
        }
        grabber.Path = path;
        grabber.Near = target != null && target.gameObject.activeInHierarchy ? (Vector2)main.WorldToViewportPoint(target.position) : null;
        yield return new WaitForEndOfFrame();
        if (far != null)
        {
            far.enabled = true;
            far = null;
        }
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
        internal Vector2? Near;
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
            // 她的特写：原图里抠 420x420，另放一个文件夹
            const int side = 420;
            if (Near is { } n && n.x is > -0.05f and < 1.05f && n.y is > -0.05f and < 1.05f && t.width > side && t.height > side)
            {
                Texture2D c = new(side, side, TextureFormat.RGB24, false);
                c.SetPixels(t.GetPixels(Mathf.Clamp((int)(n.x * t.width) - side / 2, 0, t.width - side), Mathf.Clamp((int)(n.y * t.height) - side / 2, 0, t.height - side), side, side));
                string near = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "near");
                Directory.CreateDirectory(near);
                File.WriteAllBytes(System.IO.Path.Combine(near, System.IO.Path.GetFileName(path)), c.EncodeToJPG(92));
                Destroy(c);
            }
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
        target = hm.transform;
        Plugin.Log.LogInfo($"TEST: fight on after {Time.time - t0:F1}s, hp {max}");
        string plan = Environment.GetEnvironmentVariable("IPT_PLAN") ?? "100:22,72:18,48:18,28:18";
        foreach (string step in plan.Split(','))
        {
            string[] kv = step.Split(':');
            bool wantDeath = kv[0].EndsWith("x", StringComparison.Ordinal);      // 60x:20 = 只剩一格血时抓一次（被抓死）
            bool wantGrab = wantDeath || kv[0].EndsWith("g", StringComparison.Ordinal) || kv[0].EndsWith("p", StringComparison.Ordinal);       // 74g:20 = 这一段里强制抓一次
            // 88s:20 = 这一段里让她缩进脓囊一次，憋到炸；88b:20 = 缩进去以后把它打破
            bool wantSwell = kv[0].EndsWith("s", StringComparison.Ordinal), wantBreak = kv[0].EndsWith("b", StringComparison.Ordinal);
            bool wantPause = kv[0].EndsWith("p", StringComparison.Ordinal);     // 74p:20 = 抓一次，影片放到一半时暂停两秒半
            float pausedAt = 0f;
            bool sac = false;
            int sacHp = 0;
            float nextPoke = 0f;
            kv[0] = kv[0].TrimEnd('g', 'x', 's', 'b', 'p');
            stage = "hp" + kv[0];
            float grabAt = Time.time + 11f;
            if (hm == null || hm.isDead)
            {
                break;
            }
            hm.hp = Mathf.Max(1, max * int.Parse(kv[0]) / 100);
            Plugin.Log.LogInfo("TEST air: " + Air.State());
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
                    if (DebugRecord.Wanted)
                    {
                        DebugRecord.Begin(Path.Combine(dir, "sound.wav"), 9f, () => g.ActiveStateName);
                    }
                    g.SendEvent("HORNET CAUGHT");
                }
                if (wantPause && (pausedAt == 0f ? Sunrise.Seconds > 1.9f : Time.realtimeSinceStartup - pausedAt > 2.5f))
                {
                    wantPause = pausedAt == 0f;
                    pausedAt = Time.realtimeSinceStartup;
                    Plugin.Log.LogInfo($"TEST: {(wantPause ? "pausing" : "resuming")} in the film, {Sunrise.State}");
                    gm.StartCoroutine(gm.PauseGameToggle(false));
                }
                if (wantSwell || wantBreak)
                {
                    PlayMakerFSM c = Array.Find(hm.GetComponents<PlayMakerFSM>(), f => f.FsmName == "Control");
                    if (Sac.Inside || c.ActiveStateName.StartsWith("Bubble", StringComparison.Ordinal))
                    {
                        if (!sac)
                        {
                            sac = true;
                            sacHp = hm.hp;
                            nextPoke = Time.time + 1.6f;
                            stage = (wantBreak ? "break" : "swell") + kv[0];
                            closeUp = Time.time + 12f;
                            Plugin.Log.LogInfo($"TEST: sac up at hp {sacHp}");
                        }
                        else if (wantBreak && Sac.Inside && Time.time > nextPoke && hm.transform.parent.Find("Blue Angel Bubble") is { } bub && bub.gameObject.activeInHierarchy)
                        {
                            nextPoke = Time.time + 0.35f;
                            Hit(bub.GetComponent<HealthManager>(), 30);
                        }
                        nextHit = Time.time + 1f;       // 里面不打她，血量只能是它自己变的
                    }
                    else if (sac)
                    {
                        wantSwell = wantBreak = false;
                        Plugin.Log.LogInfo($"TEST: sac over in [{c.ActiveStateName}], hp {sacHp} -> {hm.hp}, swollen {Sac.Swollen} broken {Sac.Broken} blown {Sac.Blown}, leaked {Sac.Leaked}");
                    }
                    else
                    {
                        c.FsmVariables.FindFsmInt("Attacks Until Heal").Value = 0;
                    }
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
        Plugin.Log.LogInfo($"TEST: sacs swollen {Sac.Swollen} broken {Sac.Broken} blown {Sac.Blown}, leaked {Sac.Leaked}, rained {Sac.Rained}");
        Plugin.Log.LogInfo($"TEST: fits {Mechanics.Fits}, balloons {Balloon.Made} made {Balloon.Cut} cut, globs {Glob.Thrown} thrown {Glob.Landed} landed; touched: {string.Join(", ", System.Linq.Enumerable.Select(touches, kv => kv.Key + " x" + kv.Value))}");
        Camera cam = GameCameras.instance.mainCamera;
        Plugin.Log.LogInfo($"TEST: camera sorting {cam.transparencySortMode}");
        stage = "kill";
        hc.MaxHealth();
        float t1 = Time.time;
        int air = 0;
        while (hm != null && !hm.isDead && Time.time - t1 < 40f)
        {
            // 场景很暗，离大黄蜂远了尸体看不清：等她现身在附近再下手，等太久就算了
            Vector3 to = hm.transform.position - hc.transform.position;
            if (Time.time - t1 > 20f || Mathf.Abs(to.x) < 7f && Mathf.Abs(to.y) < 6f && hm.GetComponent<Renderer>().enabled)
            {
                for (int i = 0; i < 3; i++)
                {
                    Glob.Throw(hm.gameObject.scene, hm.transform.position + new Vector3(i - 1f, 2f, 0f), new Vector2(0f, 9f), 0.85f);     // 看她死的时候还在飞的会不会当场碎
                }
                Hit(hm, 400);
                air = Glob.Air.Count;
            }
            yield return new WaitForSeconds(0.25f);
        }
        Plugin.Log.LogInfo($"TEST: globs in the air when she died {air}, now {Glob.Air.Count}, balloons {Balloon.Alive.Count}");
        Plugin.Log.LogInfo($"TEST: dead={(hm == null || hm.isDead)} after {Time.time - t1:F1}s");
        stage = "death";
        shotEvery = 0.2f;
        yield return Death(Time.time);
        if (Environment.GetEnvironmentVariable("IPT_AGAIN") == "1")
        {
            // 打完离场：对象池里的特效要变回原色
            stage = "left";
            TransitionPoint exit = Array.Find(FindObjectsByType<TransitionPoint>(FindObjectsInactive.Include, FindObjectsSortMode.None), p => p.name == "right1");
            yield return Go(gm, exit.targetScene, exit.entryPoint);
            yield return new WaitForSeconds(2f);
        }
    }

    /// <summary>死亡的时间线：尸体换了哪些动画、什么时候消失、剧情标记什么时候写。和原版（-Off）对着看，确认只改了样子。</summary>
    private IEnumerator Death(float t0)
    {
        GameObject? corpse = null;
        string clip = "";
        bool flag = false, gone = false;
        System.Collections.Generic.HashSet<int> known = new();
        foreach (GameObject g in SceneManager.GetSceneByName(Plugin.BossScene).GetRootGameObjects())
        {
            known.Add(g.GetInstanceID());
        }
        float nextLook = 0f;
        while (Time.time - t0 < 11f)
        {
            float t = Time.time - t0;
            if (corpse == null && !gone && Time.time >= nextLook)
            {
                nextLook = Time.time + 0.1f;
                foreach (tk2dSpriteAnimator a in FindObjectsByType<tk2dSpriteAnimator>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    if (a.name.StartsWith("Corpse Blue Angel", StringComparison.Ordinal))
                    {
                        corpse = a.gameObject;
                        target = a.transform;
                        Plugin.Log.LogInfo($"TEST: +{t:F2}s corpse out at {a.transform.position}");
                    }
                }
            }
            if (corpse != null && corpse.activeInHierarchy && corpse.GetComponent<tk2dSpriteAnimator>() is { CurrentClip: { } c } && c.name != clip)
            {
                clip = c.name;
                Plugin.Log.LogInfo($"TEST: +{t:F2}s corpse plays {clip}");
            }
            if (!gone && clip.Length > 0 && (corpse == null || !corpse.activeInHierarchy || !corpse.GetComponent<Renderer>().enabled))
            {
                gone = true;
                Plugin.Log.LogInfo($"TEST: +{t:F2}s corpse gone");
            }
            if (!flag && PlayerData.instance.defeatedBlueAngel)
            {
                flag = true;
                Plugin.Log.LogInfo($"TEST: +{t:F2}s defeatedBlueAngel set");
            }
            foreach (GameObject g in SceneManager.GetSceneByName(Plugin.BossScene).GetRootGameObjects())
            {
                if (known.Add(g.GetInstanceID()) && !g.name.StartsWith("Infected", StringComparison.Ordinal) && told.Add("death " + g.name))
                {
                    Plugin.Log.LogInfo($"TEST: +{t:F2}s new object {g.name}");
                }
            }
            yield return null;
        }
        Plugin.Log.LogInfo($"TEST: death watched, corpse gone={gone}, flag={flag}, control={HeroController.instance.acceptingInput}");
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