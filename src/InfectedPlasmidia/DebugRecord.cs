using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>
/// 开发自测用（IPT_REC=1）：录下游戏最后混出来的声音，存成 wav；同时记下这段时间里每条声音什么时候放的、多大声。
/// 录完就把送去声卡的数据清零，测试机上听不到。普通玩家不会碰到。
/// </summary>
internal sealed class DebugRecord : MonoBehaviour
{
    private static DebugRecord? me;
    private static Func<string> where = () => "-";
    private readonly List<float> got = new();
    private volatile bool on;
    private int rate, chans;
    private float since, until;
    private string path = "";

    internal static bool Wanted => Environment.GetEnvironmentVariable("IPT_REC") == "1";
    internal static bool On => me != null && me.on;

    internal static void Patch(Harmony h)
    {
        HarmonyMethod note = new(typeof(DebugRecord), nameof(Note)), shot = new(typeof(DebugRecord), nameof(NoteShot));
        h.Patch(AccessTools.Method(typeof(AudioSource), nameof(AudioSource.Play), Type.EmptyTypes), note);
        h.Patch(AccessTools.Method(typeof(AudioSource), nameof(AudioSource.PlayOneShot), new[] { typeof(AudioClip), typeof(float) }), shot);
    }

    internal static void Begin(string file, float seconds, Func<string> state)
    {
        AudioListener ear = FindAnyObjectByType<AudioListener>();
        me = ear.gameObject.AddComponent<DebugRecord>();
        me.path = file;
        me.rate = AudioSettings.outputSampleRate;
        me.since = Time.realtimeSinceStartup;
        me.until = me.since + seconds;
        where = state;
        AudioListener.volume = 1f;
        me.on = true;
        Plugin.Log.LogInfo($"TEST sound: recording from {ear.name}, {me.rate} Hz, {AudioSettings.speakerMode}, master {(GameManager.instance != null ? GameManager.instance.gameSettings.masterVolume : -1f)}, sound {(GameManager.instance != null ? GameManager.instance.gameSettings.soundVolume : -1f)}");
    }

    private static void Note(AudioSource __instance) => Tell(__instance, __instance.clip, __instance.volume);

    private static void NoteShot(AudioSource __instance, AudioClip clip, float volumeScale) => Tell(__instance, clip, __instance.volume * volumeScale);

    private static void Tell(AudioSource s, AudioClip c, float volume)
    {
        if (On && c != null)
        {
            Plugin.Log.LogInfo($"TEST sound +{Time.realtimeSinceStartup - me!.since:F2}s [{where()}] {c.name} volume {volume:F2} pitch {s.pitch:F2} on {s.name}, group {(s.outputAudioMixerGroup != null ? s.outputAudioMixerGroup.name : "-")}, muted {s.mute}, active {s.isActiveAndEnabled}");
        }
    }

    private void OnAudioFilterRead(float[] data, int channels)
    {
        if (on)
        {
            lock (got)
            {
                chans = channels;
                got.AddRange(data);
            }
        }
        Array.Clear(data, 0, data.Length);
    }

    private void Update()
    {
        if (!on || Time.realtimeSinceStartup < until)
        {
            return;
        }
        on = false;
        AudioListener.volume = 0f;
        lock (got)
        {
            using BinaryWriter w = new(File.Create(path));
            int bytes = got.Count * 2;
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36 + bytes);
            w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
            w.Write(16);
            w.Write((short)1);
            w.Write((short)chans);
            w.Write(rate);
            w.Write(rate * chans * 2);
            w.Write((short)(chans * 2));
            w.Write((short)16);
            w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            w.Write(bytes);
            foreach (float f in got)
            {
                w.Write((short)(Mathf.Clamp(f, -1f, 1f) * 32767f));
            }
            Plugin.Log.LogInfo($"TEST sound: {got.Count / Mathf.Max(1, chans) / (float)rate:F2}s recorded, {chans} channels, {path}");
            got.Clear();
        }
    }
}
