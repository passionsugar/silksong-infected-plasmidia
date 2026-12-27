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
/// 投技演出换成辐光登场：黑暗里一个点，胀成太阳，展翅，光圈放大，全屏白，然后照原版扣三滴血。
/// 画面是事先做好的一段影片（textures/sunrise.webm），盖在游戏自己的全屏渐变下面一层；声音是前作无上辐光登场的那几个。
/// 影片是 30 帧的：播放器每个游戏帧只解得出一两帧，60 帧的影片在游戏掉帧时会断。
/// 影片没准备好就整段用原版的演出，每次抓取时才决定。
/// </summary>
internal static class Sunrise
{
    // 影片 3.8 秒，3.45 秒全白。原版从抓住到放开是 1.5 + 2.65 + 0.67 + 0.5 秒，这里是 0.8 + 3.45 + 0.10 + 0.20 秒。
    // 原版抓住后 0.8 秒起会把竞技场刷成全白：赶在那之前压黑，开头只有一个点。
    // 播放器从开始到画面动起来要 0.13 秒左右，早一点叫它（Early）。
    private const float Caught = 0.80f, DarkFrom = 0.48f, Dark = 0.28f, Early = 0.12f, White = 3.45f, Hold = 0.10f, After = 0.20f, Wide = 16f / 9f;

    private static GameObject? holder;
    private static Screen? screen;
    private static Action<bool>? arm;

    internal static int Shown;
    internal static VideoTimeUpdateMode Clock = VideoTimeUpdateMode.GameTime;       // 自测会换别的比较
    /// <summary>演出正盖着画面。</summary>
    internal static bool On => screen != null && screen.Showing;
    internal static float Seconds => On ? screen!.Seconds : 0f;
    internal static string State => screen == null ? "none" : screen.ToString();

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
        Wait? w0 = One<Wait>(caught), w1 = One<Wait>(grab), w2 = One<Wait>(damage), w3 = One<Wait>(deal);
        ScreenFader? flash = One<ScreenFader>(grab);
        FsmStateAction? a1 = One<ActivateGameObject>(grab), a2 = One<ActivateGameObject>(damage), a3 = One<ActivateGameObject>(deal);
        AudioClip? c0 = Sounds.Get("sun_catch"), c1 = Sounds.Get("sun_film"), c3 = Sounds.Get("sun_hit");
        if (s0 == null || s1 == null || s2 == null || s3 == null || w0 == null || w1 == null || w2 == null || w3 == null || flash == null
            || a1 == null || a2 == null || a3 == null || c0 == null || c1 == null || c3 == null)
        {
            Plugin.Log.LogError("the Radiance cutscene is off: the grab actions changed or a sound is missing");
            return;
        }
        UnityEngine.Object was0 = s0.audioClip.Value, was1 = s1.audioClip.Value, was3 = s3.audioClip.Value;
        float t0 = w0.time.Value, t1 = w1.time.Value, t2 = w2.time.Value, t3 = w3.time.Value;
        arm = on =>
        {
            s0.audioClip.Value = on ? c0 : was0;
            s1.audioClip.Value = on ? c1 : was1;
            s3.audioClip.Value = on ? c3 : was3;
            w0.time.Value = on ? Caught : t0;
            w1.time.Value = on ? White : t1;
            w2.time.Value = on ? Hold : t2;
            w3.time.Value = on ? After : t3;
            s2.Enabled = flash.Enabled = a1.Enabled = a2.Enabled = a3.Enabled = !on;        // flash 是原版开头的闪白
        };
        holder = new GameObject("Infected Sunrise");
        SceneManager.MoveGameObjectToScene(holder, fsm.GameObject.scene);       // 中途退回主菜单时跟着场景一起清掉
        screen = holder.AddComponent<Screen>();
        screen.Load(film);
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
        First(grab, () => screen?.Play());
        First(damage, () => screen?.Whiten());
        First(release, () => screen?.Fade(0.05f));      // 这一刻游戏自己的渐变也是全白，接得上
        First(kill, () => screen?.Fade(0.35f));
        Plugin.Log.LogInfo("the grab cutscene is the Radiance's entrance now");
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
        private float alpha, from, to, at, span, left, clock, late;
        private bool playing, called, failed, held;
        private int pulls, seeking;

        internal bool Showing => board != null && board.enabled;
        internal float Seconds => playing ? clock : 0f;
        internal bool Ready => !failed && player.isPrepared && !Showing;

        public override string ToString() => $"film {(failed ? "failed" : player.isPrepared ? "ready" : "loading")} frame {player.frame} of {player.frameCount} at {player.time:F2}s, alpha {alpha:F2}, clock {clock:F2}, pulled {pulls}{(held ? ", held" : "")}";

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
            player.errorReceived += (_, e) =>
            {
                failed = true;
                Plugin.Log.LogError($"sunrise.webm: {e}");
            };
            player.seekCompleted += _ => seeking = 0;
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
            clock = late = 0f;
            pulls = seeking = 0;
            Go(0f, 1f, wait, time);
            left = 9f;
        }

        private void Call()
        {
            if (!called)
            {
                called = true;
                player.Play();
            }
        }

        internal void Play()
        {
            if (failed || left <= 0f)
            {
                return;             // 这次用的是原版演出
            }
            Go(1f, 1f, 0f, 0f);
            playing = true;
            Call();
            Shown++;
        }

        /// <summary>到点一定是全白：影片这时已经全白，万一卡住没放到这里也看不出来。</summary>
        internal void Whiten()
        {
            if (Showing)
            {
                playing = false;
                mat.mainTexture = Texture2D.whiteTexture;
            }
        }

        /// <summary>
        /// 游戏一卡（一帧零点几秒），Unity 的播放器有时会停在原地再也不走。自己记着该放到哪，落后了就拉过去。
        /// </summary>
        private void Chase()
        {
            clock += Time.deltaTime;
            if (seeking > 0)
            {
                seeking--;          // 跳转要好几帧才完成，没跳完又跳就永远到不了
                return;
            }
            if (clock - player.time < 0.15 || clock > White)
            {
                late = 0f;
                return;
            }
            late += Time.unscaledDeltaTime;
            if (late < 0.1f)
            {
                return;
            }
            late = 0f;
            seeking = 12;
            pulls++;
            player.Pause();             // 光跳转叫不醒它，要先停再放
            player.Play();
            player.time = Mathf.Min(clock + 0.05f, White + 0.2f);
        }

        internal void Fade(float time)
        {
            if (!Showing)
            {
                return;
            }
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
            if (to > from && at >= Caught - DarkFrom - Early)
            {
                Call();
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
