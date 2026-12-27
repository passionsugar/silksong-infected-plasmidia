using System;
using System.Reflection;
using HarmonyLib;
using TeamCherry.Localization;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>受击闪光：前作被感染的虫子挨打闪橙光（flashInfected），不是白光。</summary>
[HarmonyPatch(typeof(SpriteFlash), nameof(SpriteFlash.FlashEnemyHit), typeof(Color))]
internal static class HitFlashPatch
{
    private static void Prefix(SpriteFlash __instance, ref Color color)
    {
        if (Infector.Owns(__instance))
        {
            color = Infector.Shielded ? Palette.SoftFlash : Palette.Flash;
        }
    }
}

/// <summary>回血时的蓝闪光。</summary>
[HarmonyPatch(typeof(SpriteFlash), nameof(SpriteFlash.flashHealBlue))]
internal static class HealFlashPatch
{
    private static bool Prefix(SpriteFlash __instance)
    {
        if (!Infector.Owns(__instance))
        {
            return true;
        }
        __instance.Flash(Infector.Shielded ? Palette.SoftFlash : Palette.Flash, Infector.Shielded ? 0.55f : 0.85f, 0.01f, 0.01f, 0.5f);
        return false;
    }
}

/// <summary>蓄力时反复闪的蓝光。</summary>
[HarmonyPatch(typeof(SpriteFlash), nameof(SpriteFlash.FlashingBluebloodExtract))]
internal static class ExtractFlashPatch
{
    private static bool Prefix(SpriteFlash __instance)
    {
        if (!Infector.Owns(__instance))
        {
            return true;
        }
        __instance.Flash(Palette.SoftFlash, 0.45f, 0.2f, 0.01f, 0.2f, 0f, repeating: true);
        return false;
    }
}

/// <summary>咆哮时的青色闪屏。只认这一战状态机里写的那个颜色，大黄蜂自己喝生命血的闪屏不动；尸体爆开的闪屏换成暗橙，只留一半。</summary>
[HarmonyPatch(typeof(CameraController), nameof(CameraController.ScreenFlash))]
internal static class ScreenFlashPatch
{
    private static void Prefix(ref Color colour)
    {
        if (Infector.Active && Mathf.Abs(colour.r - 0.3066f) < 0.01f && Mathf.Abs(colour.g - 0.9435f) < 0.01f && colour.b > 0.99f)
        {
            colour = Infector.Dying ? new Color(Palette.Ember.r, Palette.Ember.g, Palette.Ember.b, colour.a * 0.5f) : new Color(1f, 0.62f, 0.26f, colour.a);
        }
    }
}

/// <summary>LifebloodState 开始时把溅血颜色定成生命血的蓝。</summary>
[HarmonyPatch(typeof(LifebloodState), "Start")]
internal static class LifebloodStartPatch
{
    private static void Postfix(LifebloodState __instance)
    {
        if (!Infector.Active || __instance.gameObject != Infector.Boss)
        {
            return;
        }
        EnemyHitEffectsRegular hit = __instance.GetComponent<EnemyHitEffectsRegular>();
        if (hit != null)
        {
            hit.BloodColorOverride = Palette.Blood;
        }
        Infector.Infect(__instance.gameObject, false);
    }
}

/// <summary>追踪弹、尸体、受击特效从对象池里出来时换色。</summary>
[HarmonyPatch(typeof(ObjectPool), nameof(ObjectPool.Spawn), typeof(GameObject), typeof(Transform), typeof(Vector3), typeof(Quaternion), typeof(bool))]
internal static class SpawnPatch
{
    private static void Postfix(GameObject prefab, GameObject __result)
    {
        if (Infector.Active && prefab != null && __result != null)
        {
            Infector.Spawned(prefab, __result);
        }
    }
}

/// <summary>出场标题的名字。只在她的场地里换，别处（图鉴、神居大厅）还是原名；中文以外的语言不动。</summary>
[HarmonyPatch(typeof(Language), nameof(Language.Get), typeof(string), typeof(string))]
internal static class TitlePatch
{
    internal const string Key = "BAY_BLUE_ANGEL_MAIN";

    private static void Postfix(string key, ref string __result)
    {
        if (key != Key || !Infector.Active)
        {
            return;
        }
        switch (Language.CurrentLanguage())
        {
            case LanguageCode.ZH:
                __result = "瘟疫迪娅";
                break;
            case LanguageCode.ZH_TW:
                __result = "瘟疫黛雅";
                break;
        }
    }
}

internal static class PatchLoader
{
    /// <summary>一个一个打：游戏更新改了其中一个方法时，只丢那一个效果，其余照常。</summary>
    internal static void Apply(Harmony h)
    {
        foreach (Type t in Assembly.GetExecutingAssembly().GetTypes())
        {
            if (t.GetCustomAttribute<HarmonyPatch>() == null)
            {
                continue;
            }
            try
            {
                h.CreateClassProcessor(t).Patch();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"patch {t.Name} failed: {e.Message}");
            }
        }
    }
}