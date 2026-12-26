using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>
/// 只在开发自测时用（环境变量 IPT_SAVES）：把游戏的存档目录换成一份独立的副本，完全不碰用户的存档，可以和别的会话同时跑。
/// 换不成就立刻结束进程，绝不带着用户真正的存档往下走。平时没有这个变量，什么都不做。
/// </summary>
internal static class SaveRedirect
{
    private static string root = "";

    internal static bool On => root.Length > 0;

    internal static void Setup()
    {
        root = Environment.GetEnvironmentVariable("IPT_SAVES") ?? "";
        if (!On)
        {
            return;
        }
        try
        {
            Harmony h = new(Plugin.Id + ".saves");
            h.Patch(AccessTools.Method(typeof(DesktopPlatform), "Awake"),
                postfix: new HarmonyMethod(typeof(SaveRedirect), nameof(Check)),
                transpiler: new HarmonyMethod(typeof(SaveRedirect), nameof(Swap)));
            h.Patch(AccessTools.PropertyGetter(typeof(Platform), "UserDataDirectory"), prefix: new HarmonyMethod(typeof(SaveRedirect), nameof(UserDir)));
            if (Platform.Current is DesktopPlatform p && p != null)
            {
                // 平台对象比插件先建好：把它已经记下的目录改过来
                string dir = Path.Combine(root, Path.GetFileName((string)AccessTools.Field(typeof(DesktopPlatform), "saveDirPath").GetValue(p)));
                AccessTools.Field(typeof(DesktopPlatform), "saveDirPath").SetValue(p, dir);
                AccessTools.Field(typeof(DesktopPlatform), "roamingSharedData").SetValue(p, new JsonSharedData(dir, "shared.dat", true));
                AccessTools.Field(typeof(DesktopPlatform), "desktopSaveRestoreHandler").SetValue(p, new DesktopSaveRestoreHandler(dir));
                Check(p);
            }
        }
        catch (Exception e)
        {
            Die(e.ToString());
        }
    }

    private static string Root() => root;

    private static bool UserDir(ref string __result)
    {
        __result = root;
        return false;
    }

    private static IEnumerable<CodeInstruction> Swap(IEnumerable<CodeInstruction> code)
        => code.MethodReplacer(AccessTools.PropertyGetter(typeof(Application), nameof(Application.persistentDataPath)), AccessTools.Method(typeof(SaveRedirect), nameof(Root)));

    private static void Check(DesktopPlatform __instance)
    {
        string dir = (string)AccessTools.Field(typeof(DesktopPlatform), "saveDirPath").GetValue(__instance);
        if (!dir.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(dir, "user3.dat")))
        {
            Die("the game still uses " + dir);
        }
        Plugin.Log.LogInfo("TEST: separate saves in " + dir);
    }

    private static void Die(string why)
    {
        Plugin.Log.LogError("TEST: saves were not redirected, stopping the game: " + why);
        System.Diagnostics.Process.GetCurrentProcess().Kill();
    }
}