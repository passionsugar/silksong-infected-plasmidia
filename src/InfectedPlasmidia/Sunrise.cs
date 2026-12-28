using System;
using System.IO;
using System.Linq;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Video;

namespace InfectedPlasmidia;

/// <summary>
/// 投技演出换成辐光登场：黑暗里一个点，胀成太阳，展翅，光圈放大，全屏白，只剩大黄蜂的剪影；
/// 接着是原版的收尾：她被一根根针扎，最后重重一下，扣三滴血。
/// 画面是事先做好的一段影片（textures/sunrise.webm），盖在游戏自己的全屏渐变下面一层；声音是前作无上辐光登场的那几个。
/// 影片是 30 帧的：播放器每个游戏帧只解得出一两帧，60 帧的影片在游戏掉帧时会断。
/// 影片没准备好就整段用原版的演出，每次抓取时才决定。
/// </summary>
internal static class Sunrise
{
    // 影片 3.8 秒，3.45 秒全白。原版从抓住到放开是 1.5 + 2.65 + 0.67 + 0.5 秒，这里是 0.8 + 3.45 + 0.67 + 0.5 秒：
    // 后两段（针扎、重击）就是原版的，影片最后一帧里她的姿势、位置、大小和那里接得上。
    // 原版抓住后 0.8 秒起会把竞技场刷成全白：赶在那之前压黑，开头只有一个点。
    // 播放器从开始到出第一帧要 0.13 秒左右，早一点叫它（Early）；电脑忙的时候要更久，就在黑暗里多等一会儿，最多等到 Latest。
    private const float Caught = 0.80f, Latest = 1.80f, DarkFrom = 0.48f, Dark = 0.28f, Early = 0.12f, White = 3.45f, Wide = 16f / 9f;

    private const float Behind = 4f;       // 她和针在 z = 0，最靠前的一团光在 18.8

    private static GameObject? holder;
    private static Screen? screen;
    private static Action<bool>? arm;

    internal static int Shown;
    internal static VideoTimeUpdateMode Clock = VideoTimeUpdateMode.GameTime;       // 自测会换别的比较
    /// <summary>演出正盖着画面。</summary>
    internal static bool On => screen != null && screen.Showing;
    internal static float Seconds => On ? screen!.Seconds : 0f;
    internal static string State => screen == null ? "none" : screen.ToString();
    /// <summary>自测用：假装影片这时候解码失败。</summary>
    internal static void Break() => screen?.Fail("broken by the test");

    internal static void Reset()
    {
        if (holder != null)
        {
            UnityEngine.Object.Destroy(holder);
        }
        holder = null;
        screen = null;
        arm = null;
    }

    internal static void Edit(Fsm fsm)
    {
        string film = Path.Combine(Plugin.Dir, "textures", "sunrise.webm");
        if (!Plugin.RadianceGrab.Value)
        {
            return;
        }
        FsmState caught = fsm.GetState("Catch Effect"), grab = fsm.GetState("Grab"), damage = fsm.GetState("Damage Cutscene"),
            deal = fsm.GetState("Deal Damage"), release = fsm.GetState("Release Hero"), kill = fsm.GetState("Kill Hero");
        if (!File.Exists(film) || new[] { caught, grab, damage, deal, release, kill }.Any(s => s == null))
        {
            Plugin.Log.LogError($"the Radiance cutscene is off: {(File.Exists(film) ? "the grab states changed" : "no " + film)}");
            return;
        }
        PlayAudioEvent? s0 = One<PlayAudioEvent>(caught), s1 = One<PlayAudioEvent>(grab), s2 = One<PlayAudioEvent>(damage), s3 = One<PlayAudioEvent>(deal);
        Wait? w0 = One<Wait>(caught), w1 = One<Wait>(grab);
        ScreenFader? flash = One<ScreenFader>(grab);
        FsmStateAction? a1 = One<ActivateGameObject>(grab);
        Transform? needles = fsm.GameObject.transform.Find("Lens Cutscene Damage");
        AudioClip? c0 = Sounds.Get("sun_catch"), c1 = Sounds.Get("sun_film"), c2 = Sounds.Get("sun_needles"), c3 = Sounds.Get("sun_hit");
        if (s0 == null || s1 == null || s2 == null || s3 == null || w0 == null || w1 == null || flash == null
            || a1 == null || needles == null || c0 == null || c1 == null || c2 == null || c3 == null)
        {
            Plugin.Log.LogError("the Radiance cutscene is off: the grab actions changed or a sound is missing");
            return;
        }
        UnityEngine.Object was0 = s0.audioClip.Value, was1 = s1.audioClip.Value, was2 = s2.audioClip.Value, was3 = s3.audioClip.Value;
        float t0 = w0.time.Value, t1 = w1.time.Value;
        Action<bool> light = Light(needles);
        arm = on =>
        {
            s0.audioClip.Value = on ? c0 : was0;
            s1.audioClip.Value = on ? c1 : was1;
            s2.audioClip.Value = on ? c2 : was2;
            s3.audioClip.Value = on ? c3 : was3;
            w0.time.Value = on ? Caught : t0;
            w1.time.Value = on ? White : t1;
            flash.Enabled = a1.Enabled = !on;       // flash 是原版开头的闪白
            light(on);
        };
        holder = new GameObject("Infected Sunrise");
        SceneManager.MoveGameObjectToScene(holder, fsm.GameObject.scene);       // 中途退回主菜单时跟着场景一起清掉
        screen = holder.AddComponent<Screen>();
        screen.Load(film);
        screen.Wait = s => w0.time.Value = s;
        First(caught, () =>
        {
            bool ok = screen != null && screen.Ready;
            arm?.Invoke(ok);
            Plugin.Log.LogInfo($"grab: {(ok ? "the Radiance unfolds" : "the film is not ready, original cutscene")} ({State})");
            if (ok)
            {
                screen!.Darken(DarkFrom, Dark);
            }
        });
        First(grab, () =>
        {
            if (screen != null && !screen.Play())
            {
                arm?.Invoke(false);         // 黑下来以后影片才出错：这一段还没开始，来得及换回原版演出
                Plugin.Log.LogWarning("the film broke before it began, original cutscene");
            }
        });
        First(damage, () => screen?.Fade(0.07f));       // 影片这时是白底加她的剪影，底下原版的针扎也是，换过去看不出来
        First(release, () => screen?.Fade(0.05f));
        First(kill, () => screen?.Fade(0.35f));
        Plugin.Log.LogInfo("the grab cutscene is the Radiance's entrance now");
    }

    /// <summary>
    /// 原版的针扎一段是暗底加一团光：在大黄蜂和针的后面、那些光的前面垫一块白，和影片的全屏白连上。
    /// 游戏的暗角会盖在白上（四角发灰发蓝），所以白和针都提到它前面，紧跟在原版最后那块白的后面，彼此的先后不变。
    /// </summary>
    private static Action<bool> Light(Transform needles)
    {
        GameObject g = new("Infected Sunrise Light") { layer = needles.gameObject.layer };
        g.transform.SetParent(needles, false);
        g.transform.position = new Vector3(needles.position.x, needles.position.y, Behind);
        g.transform.localScale = new Vector3(60f, 34f, 1f);
        SpriteRenderer r = g.AddComponent<SpriteRenderer>();
        Texture2D t = Texture2D.whiteTexture;
        r.sprite = Sprite.Create(t, new Rect(0f, 0f, t.width, t.height), new Vector2(0.5f, 0.5f), t.width);
        g.SetActive(false);
        Transform? last = needles.Find("Blanker_white (1)");
        if (last == null || last.GetComponent<SpriteRenderer>() is not { } white || white == null)
        {
            Plugin.Log.LogWarning("the white of the needle scene is not where it was: its corners stay dark");
            return g.SetActive;
        }
        int layer = white.sortingLayerID, order = white.sortingOrder;
        r.sortingLayerID = layer;
        r.sortingOrder = order - 10;
        (Renderer it, int layer, int order)[] front = needles.GetComponentsInChildren<Renderer>(true)
            .Where(x => x != r && x.transform.position.z < Behind && (x.sortingLayerID != layer || x.sortingOrder < order))
            .Select(x => (x, x.sortingLayerID, x.sortingOrder)).ToArray();
        Plugin.Log.LogInfo($"needle scene: {front.Length} parts in front of the white");
        return on =>
        {
            g.SetActive(on);
            foreach ((Renderer it, int oldLayer, int oldOrder) in front)
            {
                if (it != null)
                {
                    it.sortingLayerID = on ? layer : oldLayer;
                    it.sortingOrder = on ? order - 5 : oldOrder;
                }
            }
        };
    }

    private static T? One<T>(FsmState s) where T : FsmStateAction => s.Actions.OfType<T>().FirstOrDefault();

    private static void First(FsmState s, Action run)
    {
        Call c = new() { Run = run };
        c.Init(s);
        s.Actions = new FsmStateAction[] { c }.Concat(s.Actions).ToArray();
    }

    private sealed class Call : FsmStateAction
    {
        internal Action Run = null!;

        public override void OnEnter()
        {
            try
            {
                Run();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Radiance cutscene: {e}");
            }
            Finish();
        }
    }

    /// <summary>一块铺满画面的板子，放在游戏的全屏渐变后面一层：盖住的范围和它一样，也不吃战斗场景的调色和辉光。</summary>
    private sealed class Screen : MonoBehaviour
    {
        private VideoPlayer player = null!;
        private RenderTexture rt = null!;
        private MeshRenderer board = null!;
        private Material mat = null!;
        private Mesh mesh = null!;
        private float alpha, from, to, at, span, left, clock, start, seeking, asked, lead, still;
        private bool playing, called, failed, held;
        private int pulls, stills;
        private long shown;

        /// <summary>改“抓住”那一段的长度。</summary>
        internal Action<float>? Wait;

        internal bool Showing => board != null && board.enabled;
        internal float Seconds => playing ? clock : 0f;
        internal bool Ready => !failed && player.isPrepared && !Showing;

        public override string ToString() => $"film {(failed ? "failed" : player.isPrepared ? "ready" : "loading")} frame {player.frame} of {player.frameCount} at {player.time:F2}s, alpha {alpha:F2}, clock {clock:F2}, pulled {pulls}, black {start:F2}{(held ? ", held" : "")}";

        internal void Load(string path)
        {
            rt = new RenderTexture(1600, 900, 0, RenderTextureFormat.ARGB32) { name = "infected sunrise" };
            Blacken();
            player = gameObject.AddComponent<VideoPlayer>();
            player.playOnAwake = false;
            player.isLooping = false;
            player.skipOnDrop = true;
            player.waitForFirstFrame = true;
            player.audioOutputMode = VideoAudioOutputMode.None;
            player.timeUpdateMode = Clock;
            player.renderMode = VideoRenderMode.RenderTexture;
            player.targetTexture = rt;
            player.source = VideoSource.Url;
            player.url = path;
            player.errorReceived += (_, e) => Fail(e);
            player.seekCompleted += _ =>
            {
                if (seeking > 0f)
                {
                    lead = Mathf.Clamp(Time.unscaledTime - asked, 0.05f, 0.6f);
                }
                seeking = 0f;
            };
            player.Prepare();

            mesh = new Mesh
            {
                vertices = new Vector3[] { new(-0.5f, -0.5f), new(0.5f, -0.5f), new(-0.5f, 0.5f), new(0.5f, 0.5f) },
                uv = new Vector2[] { new(0f, 0f), new(1f, 0f), new(0f, 1f), new(1f, 1f) },
                colors = new[] { Color.white, Color.white, Color.white, Color.white },
                triangles = new[] { 0, 2, 1, 1, 2, 3 },
            };
            GameObject q = new("Infected Sunrise Board");
            q.transform.SetParent(transform, false);
            q.AddComponent<MeshFilter>().sharedMesh = mesh;
            board = q.AddComponent<MeshRenderer>();
            mat = new Material(Shader.Find("Sprites/Default")) { mainTexture = rt };
            board.sharedMaterial = mat;
            board.enabled = false;
        }

        internal void Fail(string why)
        {
            failed = true;
            Plugin.Log.LogError($"sunrise.webm: {why}");
        }

        /// <summary>上一次的最后一帧是全白的，不清掉，下次开头就会闪一下。</summary>
        private void Blacken()
        {
            RenderTexture was = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(true, true, Color.black);
            RenderTexture.active = was;
        }

        internal void Darken(float wait, float time)
        {
            Blacken();
            mat.mainTexture = rt;
            playing = called = false;
            clock = still = seeking = 0f;
            pulls = stills = 0;
            shown = -1;
            lead = 0.1f;
            asked = Time.unscaledTime - 1f;
            start = Caught;
            Go(0f, 1f, wait, time);
            left = 9f;
        }

        /// <summary>快到点时叫播放器开始；第一帧还没出来就让“抓住”那一段长一点，先别往下走。</summary>
        private void Prime()
        {
            float since = at + DarkFrom, margin = Mathf.Max(0.05f, 2f * Time.deltaTime);
            if (since >= start - Early - Time.deltaTime * 0.5f)
            {
                Call();
            }
            if (called && !failed && player.frame < 0 && since > start - margin && start < Latest)      // 还没叫它就先别延长，不然越推越晚
            {
                start = Mathf.Min(since + margin, Latest);
                Wait?.Invoke(start);
            }
        }

        private void Call()
        {
            if (!called)
            {
                called = true;
                player.Play();
            }
        }

        /// <summary>这次本来要放，却放不了，就返回 false。</summary>
        internal bool Play()
        {
            if (left <= 0f)
            {
                return true;        // 这次一开始就定了用原版演出
            }
            if (failed)
            {
                left = 0f;
                board.enabled = playing = called = held = false;
                return false;
            }
            Go(1f, 1f, 0f, 0f);
            playing = true;
            Call();
            Shown++;
            return true;
        }

        /// <summary>
        /// 游戏一卡（一帧零点几秒），Unity 的播放器有时会停在原地再也不走。自己记着该放到哪，落后了就拉过去。
        /// </summary>
        private void Chase()
        {
            clock += Time.deltaTime;
            if (seeking > 0f)
            {
                seeking -= Time.unscaledDeltaTime;      // 等它跳完：没跳完又跳，忙的时候就永远到不了
                return;
            }
            if (player.frame != shown)
            {
                shown = player.frame;
                still = 0f;
                stills = 0;
            }
            else
            {
                still += Time.unscaledDeltaTime;
                stills++;
            }
            // 真停住了才拉：帧率很低时，两三帧就是零点几秒，拉得太急会一次次打断它，反而永远出不来
            double behind = clock - player.time;
            bool stuck = still >= 0.25f && stills >= 6 && behind >= 0.15, far = behind >= 0.5 && Time.unscaledTime - asked > 1.5f;
            if (!stuck && !far || clock > White)
            {
                return;
            }
            still = 0f;
            stills = 0;
            seeking = 1.5f;
            asked = Time.unscaledTime;
            pulls++;
            player.Pause();             // 光跳转叫不醒它，要先停再放
            player.Play();
            player.time = Mathf.Min(clock + lead, White + 0.2f);       // 跳转本身要的时间也算进去
        }

        internal void Fade(float time)
        {
            if (!Showing)
            {
                return;
            }
            playing = false;
            Plugin.Log.LogInfo($"the Radiance cutscene ends ({this})");
            Go(1f, 0f, 0f, time);
            left = time + 0.05f;
        }

        private void Go(float a, float b, float wait, float time)
        {
            from = a;
            to = b;
            at = -wait;
            span = time;
            alpha = a;
            board.enabled = alpha > 0f || time > 0f;
            Place();
        }

        private void Update()
        {
            if (!Showing)
            {
                return;
            }
            bool stop = Time.timeScale <= 0f;           // 暂停菜单
            if (playing && stop != held)
            {
                held = stop;
                if (stop)
                {
                    player.Pause();
                }
                else
                {
                    player.Play();
                }
            }
            if (playing && !held)
            {
                Chase();
            }
            at += Time.deltaTime;
            if (to > from && !stop)
            {
                Prime();
            }
            alpha = span <= 0f ? to : Mathf.Lerp(from, to, at / span);
            left -= Time.deltaTime;
            if (left <= 0f)
            {
                Off();
                return;
            }
            Place();
        }

        private void Off()
        {
            left = 0f;
            board.enabled = playing = called = held = false;
            player.Stop();
            Blacken();
            player.Prepare();           // 下一次抓取用
        }

        private void Place()
        {
            mat.color = new Color(1f, 1f, 1f, alpha);
            GameCameras cams = GameCameras.SilentInstance;
            GameManager gm = GameManager.UnsafeInstance;
            if (cams == null || gm == null || gm.screenFader_fsm == null || gm.screenFader_fsm.FsmVariables.GetFsmGameObject("Screen Fader").Value is not { } fader || fader == null)
            {
                return;
            }
            Camera cam = (cams.hudCamera.cullingMask & 1 << fader.layer) != 0 ? cams.hudCamera : cams.mainCamera;
            SpriteRenderer like = fader.GetComponent<SpriteRenderer>();
            board.gameObject.layer = fader.layer;
            board.sortingLayerID = like.sortingLayerID;
            board.sortingOrder = like.sortingOrder - 1;
            Vector3 c = cam.transform.position;
            float far = fader.transform.position.z - c.z;
            float h = cam.orthographic ? cam.orthographicSize * 2f : 2f * Mathf.Abs(far) * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            h = Mathf.Max(h, h * cam.aspect / Wide) * 1.002f;       // 比 16:9 更宽的屏幕：铺满宽度，上下裁掉一点
            board.transform.position = new Vector3(c.x, c.y, fader.transform.position.z + 0.01f);
            board.transform.localScale = new Vector3(h * Wide, h, 1f);
        }

        private void OnDestroy()
        {
            Destroy(mat);
            Destroy(mesh);
            if (rt != null)
            {
                rt.Release();
                Destroy(rt);
            }
        }
    }
}
