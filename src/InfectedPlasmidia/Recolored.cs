using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>图里自带蓝色的素材（闪电粒子、追踪弹粒子、生命血碎块……）：读回像素、换色、生成一份新的。结果按原素材缓存。</summary>
internal static class Recolored
{
    private const int MaxSide = 2048;
    private static readonly Dictionary<int, Material?> mats = new();
    private static readonly Dictionary<int, Sprite?> sprites = new();
    private static readonly Dictionary<int, Texture2D?> textures = new();
    private static readonly HashSet<int> ours = new();
    private static readonly List<UnityEngine.Object> made = new();

    internal static void Clear()
    {
        foreach (UnityEngine.Object o in made)
        {
            if (o != null)
            {
                UnityEngine.Object.Destroy(o);
            }
        }
        made.Clear();
        mats.Clear();
        sprites.Clear();
        textures.Clear();
        ours.Clear();
    }

    internal static Material? Of(Material m)
    {
        int id = m.GetInstanceID();
        if (ours.Contains(id))
        {
            return null;
        }
        if (mats.TryGetValue(id, out Material? r))
        {
            return r;
        }
        r = null;
        Texture t = m.HasProperty("_MainTex") ? m.mainTexture : null!;
        if (t != null && Whole(t) is { } n)
        {
            r = new Material(m) { mainTexture = n };
            made.Add(r);
            ours.Add(r.GetInstanceID());
        }
        mats[id] = r;
        return r;
    }

    /// <summary>同一份材质，只把染色压暗（浮台落下时那根直边的光柱）。</summary>
    internal static Material Cooled(Material m, float warmth, float k)
    {
        int id = m.GetInstanceID();
        if (!mats.TryGetValue(id, out Material? r) || r == null)
        {
            r = new Material(m) { color = Palette.Cool(m.color, warmth, k) };
            made.Add(r);
            ours.Add(r.GetInstanceID());
            mats[id] = r;
        }
        return r;
    }

    /// <summary>针雨光柱的贴图。画好的一份（tools/beam.py）在针后面垫了夹黑丝的脓液；没有那个文件或者尺寸对不上就照常换色。</summary>
    private const string Beam = "blue_angel_rapid_shot_tiled";

    private static Texture2D? Drawn(Texture like, string file)
    {
        string p = Path.Combine(Plugin.Dir, "textures", file);
        if (!File.Exists(p))
        {
            Plugin.Log.LogWarning("missing " + p);
            return null;
        }
        Texture2D n = new(2, 2, TextureFormat.RGBA32, false) { name = like.name + " goo", wrapMode = like.wrapMode, filterMode = like.filterMode };
        if (!n.LoadImage(File.ReadAllBytes(p), true) || n.width != like.width || n.height != like.height)
        {
            Plugin.Log.LogWarning($"{file} does not fit {like.name} ({like.width}x{like.height}), only recoloured");
            UnityEngine.Object.Destroy(n);
            return null;
        }
        made.Add(n);
        return n;
    }

    internal static Texture2D? Whole(Texture t)
    {
        int id = t.GetInstanceID();
        if (textures.TryGetValue(id, out Texture2D? r))
        {
            return r;
        }
        r = null;
        // 迪娅自己的针雨贴图大半是白的，按比例判断会漏掉
        if (t.width <= MaxSide && t.height <= MaxSide && (t.name.StartsWith("blue_angel", StringComparison.Ordinal) || LooksBlue(t, Vector2.one, Vector2.zero)))
        {
            r = t.name == Beam && Plugin.GooShots.Value ? Drawn(t, "beam.png") : null;
            r ??= Paint(t, 0, 0, t.width, t.height);
            Plugin.Log.LogInfo($"recoloured texture '{t.name}' {t.width}x{t.height}{(r.name == t.name + " goo" ? ", goo with black strands" : "")}");
        }
        textures[id] = r;
        return r;
    }

    internal static Sprite? Of(Sprite s)
    {
        int id = s.GetInstanceID();
        if (ours.Contains(id))
        {
            return null;
        }
        if (sprites.TryGetValue(id, out Sprite? r))
        {
            return r;
        }
        r = null;
        try
        {
            r = Build(s);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"sprite '{s.name}' left as it is: {e.Message}");
        }
        sprites[id] = r;
        return r;
    }

    private static Sprite? Build(Sprite s)
    {
        Texture2D t = s.texture;
        if (t == null || t.name.Contains("Bay_Angel"))
        {
            return null;    // 整张图集已经换过
        }
        Vector2[] uv = s.uv, vx = s.vertices;
        if (uv.Length < 3)
        {
            return null;
        }
        Vector2 u0 = uv[0], u1 = uv[0], v0 = vx[0], v1 = vx[0];
        for (int i = 1; i < uv.Length; i++)
        {
            u0 = Vector2.Min(u0, uv[i]);
            u1 = Vector2.Max(u1, uv[i]);
            v0 = Vector2.Min(v0, vx[i]);
            v1 = Vector2.Max(v1, vx[i]);
        }
        if (!LooksBlue(t, u1 - u0, u0))
        {
            return null;
        }
        int x0 = Mathf.Max(0, Mathf.FloorToInt(u0.x * t.width)), y0 = Mathf.Max(0, Mathf.FloorToInt(u0.y * t.height));
        int w = Mathf.Min(t.width, Mathf.CeilToInt(u1.x * t.width)) - x0, h = Mathf.Min(t.height, Mathf.CeilToInt(u1.y * t.height)) - y0;
        if (w < 2 || h < 2 || w > MaxSide || h > MaxSide)
        {
            return null;
        }
        // 每像素多少单位：图集里可能转过 90 度，转过的不碰
        float sx = (v1.x - v0.x) / Mathf.Max(1e-5f, (u1.x - u0.x) * t.width), sy = (v1.y - v0.y) / Mathf.Max(1e-5f, (u1.y - u0.y) * t.height);
        if (Mathf.Abs(sx - sy) > 0.03f * Mathf.Max(sx, sy))
        {
            return null;
        }
        Vector2[] px = new Vector2[uv.Length];
        for (int i = 0; i < uv.Length; i++)
        {
            px[i] = new Vector2(Mathf.Clamp(uv[i].x * t.width - x0, 0, w), Mathf.Clamp(uv[i].y * t.height - y0, 0, h));
        }
        Vector2 origin = new((u0.x * t.width - x0) - v0.x / sx, (u0.y * t.height - y0) - v0.y / sy);
        Texture2D n = Paint(t, x0, y0, w, h);
        Sprite o = Sprite.Create(n, new Rect(0, 0, w, h), new Vector2(origin.x / w, origin.y / h), 1f / sx, 0, SpriteMeshType.FullRect);
        o.OverrideGeometry(px, s.triangles);
        o.name = s.name + " infected";
        made.Add(o);
        ours.Add(o.GetInstanceID());
        return o;
    }

    private static Color32[] Grab(Texture t, int w, int h, Vector2 scale, Vector2 offset)
    {
        RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
        RenderTexture old = RenderTexture.active;
        Graphics.Blit(t, rt, scale, offset);
        RenderTexture.active = rt;
        Texture2D o = new(w, h, TextureFormat.RGBA32, false);
        o.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
        RenderTexture.active = old;
        RenderTexture.ReleaseTemporary(rt);
        Color32[] p = o.GetPixels32();
        UnityEngine.Object.Destroy(o);
        return p;
    }

    private static bool LooksBlue(Texture t, Vector2 scale, Vector2 offset)
    {
        float all = 0f, blue = 0f;
        foreach (Color32 p in Grab(t, 32, 32, scale, offset))
        {
            float a = p.a / 255f;
            all += a;
            if (p.b - p.r > 34 && p.b > p.g * 0.8f && p.g >= p.r)
            {
                blue += a;
            }
        }
        return all > 4f && blue / all > 0.22f;
    }

    private static Texture2D Paint(Texture t, int x, int y, int w, int h)
    {
        Color32[] p = Grab(t, w, h, new Vector2((float)w / t.width, (float)h / t.height), new Vector2((float)x / t.width, (float)y / t.height));
        for (int i = 0; i < p.Length; i++)
        {
            if (p[i].a > 0)
            {
                p[i] = Palette.Pixel(p[i]);
            }
        }
        Texture2D n = new(w, h, TextureFormat.RGBA32, false) { name = t.name + " infected", wrapMode = t.wrapMode, filterMode = t.filterMode };
        n.SetPixels32(p);
        n.Apply(false, true);
        made.Add(n);
        return n;
    }
}