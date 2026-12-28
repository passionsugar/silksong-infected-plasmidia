using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace InfectedPlasmidia;

/// <summary>
/// 感染迪娅：把生质迪娅（Bay_Cave_10 的 Blue Angel）换成前作被辐光感染的样子。
/// 外观（贴图、脓包、粒子和光、受击、溅血）、吼叫，以及三个感染机制：寄生气球、换阶段时发作、护罩不回血改成憋爆。
/// 她的血量和存档不动；机制和吼叫都能在配置里单独关掉。
/// </summary>
[BepInPlugin(Id, "Infected Plasmidia", "0.5.1")]
public sealed class Plugin : BaseUnityPlugin
{
    public const string Id = "local.silksong.infectedplasmidia";
    internal const string BossScene = "Bay_Cave_10";
    internal const string BossRoot = "Boss Scene";
    internal const string BossName = "Blue Angel";

    internal static ManualLogSource Log = null!;
    internal static string Dir = "";
    internal static ConfigEntry<bool> On = null!;
    internal static ConfigEntry<bool> Drips = null!;
    internal static ConfigEntry<bool> Spatter = null!;
    internal static ConfigEntry<bool> Roars = null!;
    internal static ConfigEntry<bool> Balloons = null!;
    internal static ConfigEntry<bool> Fits = null!;
    internal static ConfigEntry<bool> Sacs = null!;
    internal static ConfigEntry<bool> GooShots = null!;
    internal static ConfigEntry<bool> Spreads = null!;
    internal static ConfigEntry<bool> Twitches = null!;
    internal static ConfigEntry<bool> InfectedAir = null!;
    internal static ConfigEntry<bool> RadianceGrab = null!;

    /// <summary>开发自测的原版对照：和正常运行一样，只是不换外观。</summary>
    private static readonly bool vanilla = Environment.GetEnvironmentVariable("IPT_OFF") == "1";

    private int sceneHandle;
    private float again;
    private int passes;

    private void Awake()
    {
        Log = Logger;
        Dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? "";
        On = Config.Bind("General", "Enabled", true, "生质迪娅显示成被感染的样子（改完重进场景生效）。/ Show Plasmidia as an infected bug (applies when the arena loads again).");
        Drips = Config.Bind("General", "Drips", true, "身上往下滴感染液。/ Infection drips from her body.");
        Spatter = Config.Bind("General", "Spatter", true, "挨打时溅出前作那种橙色感染液。/ Hits throw the orange infection spatter of Hollow Knight.");
        Roars = Config.Bind("General", "RadianceRoar", true, "她的吼叫（开场、第三阶段、抓住大黄蜂）换成前作辐光的尖叫。/ Her roars become the Radiance's scream.");
        Balloons = Config.Bind("Mechanics", "ParasiteBalloons", true, "一部分追踪弹换成前作的寄生气球：慢慢追人，一刀就破。/ Some homing shots become parasite balloons: slow, one hit pops them.");
        Fits = Config.Bind("Mechanics", "InfectionFits", true, "血量到 75%、50%、30% 时发作一次：抽搐、脓包鼓起，向四周甩脓液。/ At 75%, 50% and 30% health she convulses and sprays infection.");
        Sacs = Config.Bind("Mechanics", "BurstingSac", true, "护罩不再回血：越憋越鼓，五秒内打破她会晕一下，没打破就炸开再下一阵脓液雨。/ Her shield no longer heals: it swells for five seconds. Break it to daze her, or it bursts and rains infection.");
        GooShots = Config.Bind("General", "GooShots", true, "招式命中、落地时溅脓液，光柱换成脓柱。只改样子，判定不变。/ Her attacks splash infection (looks only, same hitboxes).");
        Spreads = Config.Bind("General", "InfectionSpreads", true, "脓包开场很少，每次发作后变多。关掉就一直是最多的样子。/ Few pustules at first, more after every fit.");
        Twitches = Config.Bind("General", "Twitches", true, "出招间隙偶尔抽一下，只是动作。/ She twitches now and then between attacks (looks only).");
        InfectedAir = Config.Bind("General", "InfectedAir", true, "房间里飘的蓝光点换成前作感染区的橙光点和暗橙的烟。/ The blue lights floating in the arena become the orange motes and dim smoke of the Infected Crossroads.");
        RadianceGrab = Config.Bind("General", "RadianceGrab", true, "投技演出换成前作无上辐光登场：一个点胀成太阳、展翅、全屏白，声音也是辐光的。伤害不变。/ Her grab cutscene becomes the entrance of the Absolute Radiance, with its sounds. Same damage.");
        SaveRedirect.Setup();
        TexturePack.BeginLoad(Path.Combine(Dir, "textures"));
        FxAtlas.Load(Path.Combine(Dir, "textures"));
        PatchLoader.Apply(new Harmony(Id));
        // 开发自测：只有启动进程带着测试用的环境变量才加这个组件。
        if (DebugDrive.Wanted())
        {
            gameObject.AddComponent<DebugDrive>();
        }
        Log.LogInfo($"Infected Plasmidia 0.5.1 loaded, enabled={On.Value}");
    }

    private void Update()
    {
        // 直接看场景列表，不订阅 sceneLoaded：别的 mod 在那个事件里抛异常时，排在后面的都收不到通知。
        Scene s = default;
        bool found = false;
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene t = SceneManager.GetSceneAt(i);
            if (t.handle == sceneHandle && sceneHandle != 0)
            {
                s = t;
                found = true;
                break;
            }
            if (t.isLoaded && t.handle != lastOther && t.name == BossScene)
            {
                s = t;
                found = true;
                break;
            }
            if (t.isLoaded && SceneManager.sceneCount == 1)
            {
                lastOther = t.handle;
            }
        }
        if (!found)
        {
            if (sceneHandle != 0)
            {
                sceneHandle = 0;
                Infector.Leave();
            }
            return;
        }
        if ((!On.Value || vanilla) && sceneHandle == 0)
        {
            return;
        }
        if (s.handle != sceneHandle)
        {
            if (sceneHandle != 0)
            {
                Infector.Leave();
            }
            sceneHandle = s.handle;
            passes = 0;
            again = 0f;
        }
        if (Infector.Active && Infector.Boss != null)
        {
            Mechanics.Tick(Infector.Boss);
        }
        // 进场时做一遍；尸体、回血特效这些是稍后才生成在 Boss 身上的，头几秒再补几遍（做过的会跳过）。
        if (passes < 6 && Time.unscaledTime >= again)
        {
            passes++;
            again = Time.unscaledTime + (passes < 3 ? 0.5f : 2f);
            try
            {
                Infector.Enter(s, passes == 1);
            }
            catch (Exception e)
            {
                Log.LogError($"recolour pass {passes} failed: {e}");
            }
        }
    }

    private int lastOther;

    private void LateUpdate()
    {
        if (sceneHandle != 0)
        {
            Infector.Keep();
        }
    }
}