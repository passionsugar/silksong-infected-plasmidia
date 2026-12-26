using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>前作的声音（sounds/*.wav，16 位 PCM）。用游戏自己的播放器放，跟着游戏的音量设置走。</summary>
internal static class Sounds
{
    private static readonly Dictionary<string, AudioClip?> clips = new();

    internal static AudioClip? Get(string name)
    {
        if (clips.TryGetValue(name, out AudioClip? c))
        {
            return c;
        }
        try
        {
            c = Read(Path.Combine(Plugin.Dir, "sounds", name + ".wav"), name);
        }
        catch (Exception e)
        {
            Plugin.Log.LogError($"sound {name}: {e.Message}");
            c = null;
        }
        clips[name] = c;
        return c;
    }

    internal static void Play(string name, Vector3 at, float volume = 1f, float pitchMin = 1f, float pitchMax = 1f)
    {
        AudioClip? c = Get(name);
        if (c != null)
        {
            new AudioEvent { Clip = c, PitchMin = pitchMin, PitchMax = pitchMax, Volume = volume }.SpawnAndPlayOneShot(at);
        }
    }

    private static AudioClip Read(string path, string name)
    {
        byte[] b = File.ReadAllBytes(path);
        int ch = 0, rate = 0, p = 12;
        while (p + 8 <= b.Length)
        {
            string id = System.Text.Encoding.ASCII.GetString(b, p, 4);
            int n = BitConverter.ToInt32(b, p + 4);
            p += 8;
            if (id == "fmt ")
            {
                ch = BitConverter.ToInt16(b, p + 2);
                rate = BitConverter.ToInt32(b, p + 4);
                if (BitConverter.ToInt16(b, p) != 1 || BitConverter.ToInt16(b, p + 14) != 16)
                {
                    throw new InvalidDataException("not 16-bit PCM");
                }
            }
            else if (id == "data")
            {
                n = Math.Min(n, b.Length - p);
                float[] s = new float[n / 2];
                for (int i = 0; i < s.Length; i++)
                {
                    s[i] = BitConverter.ToInt16(b, p + i * 2) / 32768f;
                }
                AudioClip c = AudioClip.Create("infected_" + name, s.Length / ch, ch, rate, false);
                c.hideFlags = HideFlags.HideAndDontSave;
                c.SetData(s, 0);
                return c;
            }
            p += n + (n & 1);
        }
        throw new InvalidDataException("no sound data");
    }
}