using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>前作的脓包、寄生气球、脓液弹（textures/fx.png）和它们的数据（fx.txt，由 tools/overlay.py 生成）。</summary>
internal static class FxAtlas
{
    /// <summary>身体的一帧：胸、腹、头在哪（从左上角算的像素），朝哪边。</summary>
    internal sealed class Frame
    {
        internal float W, H;
        internal readonly Vector2[] At = new Vector2[3];
        internal readonly float[] Angle = new float[3];
    }

    internal readonly struct Blob
    {
        internal readonly bool Back;
        internal readonly int Part, Kind;
        internal readonly float Along, Side, Size, Turn;

        internal Blob(bool back, int part, float along, float side, float size, int kind, float turn)
        {
            Back = back;
            Part = part;
            Along = along;
            Side = side;
            Size = size;
            Kind = kind;
            Turn = turn;
        }
    }

    internal sealed class Clip
    {
        internal float Fps;
        internal Sprite[] Frames = Array.Empty<Sprite>();
        internal float Length => Frames.Length / Fps;
        internal Sprite At(float t, bool loop)
        {
            int i = Mathf.Max(0, (int)(t * Fps));
            return Frames[loop ? i % Frames.Length : Mathf.Min(i, Frames.Length - 1)];
        }
    }

    internal static readonly Dictionary<int, Frame> Frames = new();
    internal static readonly List<Blob> Blobs = new();
    /// <summary>抓取演出里前景的她：每张图胸口的位置（从左下角算的像素），脓包相对胸口摆。</summary>
    internal static readonly Dictionary<string, Vector2> Stills = new();
    internal static readonly List<Blob> StillBlobs = new();
    private static readonly Dictionary<string, Sprite> sprites = new();
    private static readonly Dictionary<string, Clip> clips = new();
    private static Material? material;

    internal static bool Ready { get; private set; }
    internal static Sprite Sprite(string n) => sprites[n];
    internal static Clip Get(string n) => clips[n];
    internal static bool Has(string n) => sprites.ContainsKey(n) || clips.ContainsKey(n);
    internal static Material Mat => material != null ? material : material = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave, name = "Infection Fx" };

    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    internal static void Load(string dir)
    {
        string png = Path.Combine(dir, "fx.png"), txt = Path.Combine(dir, "fx.txt");
        if (!File.Exists(png) || !File.Exists(txt))
        {
            Plugin.Log.LogError("fx.png / fx.txt missing: no pustules, balloons or globs");
            return;
        }
        Texture2D t = new(2, 2, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, name = "infection fx", wrapMode = TextureWrapMode.Clamp };
        t.LoadImage(File.ReadAllBytes(png));
        foreach (string line in File.ReadAllLines(txt))
        {
            string[] p = line.Split(' ');
            switch (p[0])
            {
                case "rect":
                    Sprite s = UnityEngine.Sprite.Create(t, new Rect(F(p[2]), F(p[3]), F(p[4]), F(p[5])), new Vector2(F(p[6]), F(p[7])), F(p[8]), 0, SpriteMeshType.FullRect);
                    s.name = p[1];
                    s.hideFlags = HideFlags.HideAndDontSave;
                    sprites[p[1]] = s;
                    break;
                case "clip":
                    clips[p[1]] = new Clip { Fps = F(p[2]), Frames = Array.ConvertAll(p[3..], n => sprites[n]) };
                    break;
                case "blob":
                    Blobs.Add(new Blob(p[1] == "b", "tah".IndexOf(p[2], StringComparison.Ordinal), F(p[3]), F(p[4]), F(p[5]), int.Parse(p[6]), F(p[7])));
                    break;
                case "stillblob":
                    StillBlobs.Add(new Blob(p[1] == "b", 0, F(p[2]), F(p[3]), F(p[4]), int.Parse(p[5]), F(p[6])));
                    break;
                case "still":
                    Stills[p[1]] = new Vector2(F(p[2]), F(p[3]));
                    break;
                case "frame":
                    Frame f = new() { W = F(p[2]), H = F(p[3]) };
                    for (int i = 0; i < 3; i++)
                    {
                        f.At[i] = new Vector2(F(p[4 + i * 3]), F(p[5 + i * 3]));
                        f.Angle[i] = F(p[6 + i * 3]);
                    }
                    Frames[int.Parse(p[1])] = f;
                    break;
            }
        }
        Ready = true;
        Plugin.Log.LogInfo($"fx atlas: {sprites.Count} pictures, {clips.Count} clips, {Blobs.Count} pustules on {Frames.Count} body frames");
    }

    internal static SpriteRenderer Renderer(string name, Transform? parent, int layer)
    {
        GameObject g = new(name) { layer = layer };
        if (parent != null)
        {
            g.transform.SetParent(parent, false);
        }
        SpriteRenderer r = g.AddComponent<SpriteRenderer>();
        r.sharedMaterial = Mat;
        Infector.Skip(r);
        return r;
    }
}