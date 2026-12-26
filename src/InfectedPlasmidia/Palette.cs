using UnityEngine;

namespace InfectedPlasmidia;

/// <summary>
/// 颜色换算：蓝、青 -> 前作感染的橙。这一战的全屏调色会把橙压红、把暗处抬成藏青，
/// 所以这里存的是反算过的颜色（tools/grade.py），经过调色后显示出来才是前作的橙。
/// </summary>
internal static class Palette
{
    /// <summary>受击闪光（前作 flashInfected，按调色补偿过，再往橙里收一点：原样是整个身子一片红）。</summary>
    internal static readonly Color Flash = new(0.893f, 0.622f, 0.390f);
    /// <summary>蓄力、裹着护罩时的闪光：柔一点的桃橙。那一大颗球整个闪成 Flash 就是一片红。</summary>
    internal static readonly Color SoftFlash = new(0.764f, 0.617f, 0.452f);
    /// <summary>感染液（前作 spatter_orange，按调色补偿过）。</summary>
    internal static readonly Color Blood = new(1f, 0.62f, 0.26f);

    /// <summary>爆开时的大片亮面：屏幕上是 #c06a38 左右的脓液橙，不到黄。</summary>
    internal static readonly Color Ember = new(0.70f, 0.49f, 0.26f);
    internal static readonly Color Cinder = new(0.45f, 0.25f, 0.08f);

    /// <summary>身体周围的大片柔光：要够饱和，淡色的光在暗处会被调色翻成蓝的。</summary>
    /// 前作被感染的虫子平时几乎不发光，所以只留四成。已经换过的（比例对得上）不再压，重复调用结果不变。
    internal static Color Glow(Color c)
    {
        float v = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        if (Mathf.Abs(c.g - c.r * 0.66f) < 0.004f && Mathf.Abs(c.b - c.r * 0.2f) < 0.004f)
        {
            return c;
        }
        v *= 0.4f;
        return new Color(v, v * 0.66f, v * 0.2f, c.a);
    }

    /// <summary>场景里的大片光：留着原版的冷色，只掺 warmth 那么一点橙，再整体压到 k 倍。</summary>
    internal static Color Cool(Color c, float warmth, float k)
    {
        Color t = Color.Lerp(c, Tint(c), warmth);
        return new Color(t.r * k, t.g * k, t.b * k, c.a);
    }

    /// <summary>招式自带的柔光（滤色叠加的 haze）：桃橙，压到 k 倍。绿和蓝给少了，经过调色就是一片红；给到这么多，暗的地方是灰褐，不抢眼。</summary>
    internal static Color Haze(Color c, float k)
    {
        float v = Mathf.Max(c.r, Mathf.Max(c.g, c.b)) * k;
        return new Color(v, v * 0.76f, v * 0.40f, c.a);
    }

    /// <summary>死亡时漏出来的射线、碎屑：白的压成更深的橙，淡下去以后才不会翻蓝。有颜色的同 Warm。</summary>
    internal static Color Deep(Color c)
    {
        float v = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        return v - Mathf.Min(c.r, Mathf.Min(c.g, c.b)) > 0.05f * v ? Tint(c) : new Color(v, v * 0.60f, v * 0.26f, c.a);
    }

    /// <summary>白的特效压成暖色；已经有颜色的不动，所以重复调用结果不变。</summary>
    internal static Color Warm(Color c)
    {
        float v = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        return v - Mathf.Min(c.r, Mathf.Min(c.g, c.b)) > 0.05f * v ? Tint(c) : new Color(v, v * 0.74f, v * 0.42f, c.a);
    }

    private static readonly (float l, Color c)[] ramp =
    {
        (0.00f, Hex(0x310903)), (0.06f, Hex(0x662307)), (0.13f, Hex(0x9d4913)), (0.22f, Hex(0xbf6a2e)), (0.40f, Hex(0xdd8142)),
        (0.54f, Hex(0xea9d4b)), (0.63f, Hex(0xeead53)), (0.74f, Hex(0xf1be62)), (0.84f, Hex(0xf7d78b)), (0.94f, Hex(0xfbebc4)),
        (1.00f, Hex(0xfdf7e2)),
    };

    private static Color Hex(int v) => new(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f);

    internal static bool IsBlue(Color c)
    {
        float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        // 青绿到蓝紫，红是三个分量里最小的。
        return max > 0.02f && c.r <= c.g + 0.001f && c.r < c.b && (Mathf.Max(c.g, c.b) - c.r) / max > 0.045f && c.b > c.g * 0.72f;
    }

    /// <summary>给白图上色用的颜色：保留明暗和透明度，色相换成橙。</summary>
    internal static Color Tint(Color c)
    {
        if (!IsBlue(c))
        {
            return c;
        }
        float v = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
        float s = (v - Mathf.Min(c.r, Mathf.Min(c.g, c.b))) / v;
        float ns = Mathf.Clamp(s * 1.1f + 0.26f, 0f, 0.9f);
        // 深的偏红橙，亮的偏黄橙
        float hue = Mathf.Lerp(20f, 29f, Mathf.Clamp01(v * (1.15f - 0.5f * s))) / 360f;
        Color o = Color.HSVToRGB(hue, ns, Mathf.Min(1f, v));
        if (v > 1f)
        {
            o.r *= v;
            o.g *= v;
            o.b *= v;
        }
        o.a = c.a;
        return o;
    }

    private static float Step(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / (b - a));
        return t * t * (3f - 2f * t);
    }

    /// <summary>贴图像素：蓝的换成感染色阶。</summary>
    internal static Color32 Pixel(Color32 p)
    {
        float r = p.r / 255f, g = p.g / 255f, b = p.b / 255f;
        float v = Mathf.Max(r, Mathf.Max(g, b));
        float ch = Mathf.Max(g, b) - r;
        float w = Mathf.Max(Step(0.10f, 0.25f, v > 0.001f ? ch / v : 0f) * Step(0.02f, 0.08f, ch), Step(0.8f, 0.95f, v) * Step(0.02f, 0.07f, ch));
        if (w <= 0f)
        {
            return p;
        }
        float l = r * 0.299f + g * 0.587f + b * 0.114f;
        Color t = ramp[^1].c;
        for (int i = 1; i < ramp.Length; i++)
        {
            if (l <= ramp[i].l)
            {
                t = Color.Lerp(ramp[i - 1].c, ramp[i].c, (l - ramp[i - 1].l) / (ramp[i].l - ramp[i - 1].l));
                break;
            }
        }
        return new Color32((byte)(255f * Mathf.Lerp(r, t.r, w)), (byte)(255f * Mathf.Lerp(g, t.g, w)), (byte)(255f * Mathf.Lerp(b, t.b, w)), p.a);
    }

    internal static Gradient Tint(Gradient g, ref bool changed)
    {
        GradientColorKey[] k = g.colorKeys;
        bool any = false;
        for (int i = 0; i < k.Length; i++)
        {
            Color n = Tint(k[i].color);
            if (n != k[i].color)
            {
                k[i].color = n;
                any = true;
            }
        }
        if (!any)
        {
            return g;
        }
        changed = true;
        Gradient o = new() { mode = g.mode };
        o.SetKeys(k, g.alphaKeys);
        return o;
    }

    internal static bool Tint(ParticleSystem.MinMaxGradient g, out ParticleSystem.MinMaxGradient o)
    {
        bool changed = false;
        o = g;
        switch (g.mode)
        {
            case ParticleSystemGradientMode.Color:
                if (IsBlue(g.color))
                {
                    o = new ParticleSystem.MinMaxGradient(Tint(g.color));
                    changed = true;
                }
                break;
            case ParticleSystemGradientMode.TwoColors:
                if (IsBlue(g.colorMin) || IsBlue(g.colorMax))
                {
                    o = new ParticleSystem.MinMaxGradient(Tint(g.colorMin), Tint(g.colorMax));
                    changed = true;
                }
                break;
            case ParticleSystemGradientMode.Gradient:
            case ParticleSystemGradientMode.RandomColor:
                if (g.gradient != null)
                {
                    Gradient a = Tint(g.gradient, ref changed);
                    if (changed)
                    {
                        o = new ParticleSystem.MinMaxGradient(a) { mode = g.mode };
                    }
                }
                break;
            case ParticleSystemGradientMode.TwoGradients:
                if (g.gradientMin != null && g.gradientMax != null)
                {
                    Gradient a = Tint(g.gradientMin, ref changed), b = Tint(g.gradientMax, ref changed);
                    if (changed)
                    {
                        o = new ParticleSystem.MinMaxGradient(a, b);
                    }
                }
                break;
        }
        return changed;
    }
}