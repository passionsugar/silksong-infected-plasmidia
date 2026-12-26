"""针雨光柱的贴图：针换成感染的橙，后面垫一条半透明的脓液，脓液里缠着前作脓柱那种黑丝。针画在最上面，看得清。
256x1024，上下要接得上（着色器让它往下流）。游戏里同一条光柱叠六层，所以每一层都画得很淡、丝很少。
用法: python -I beam.py <原版 blue_angel_rapid_shot_tiled.png> <输出 beam.png> [预览.jpg]
"""
import os
import sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import grade

SS = 3                      # 先画大再缩，边缘才平滑
INK = np.array([0x2a, 0x12, 0x0a]) / 255
# 屏幕上想要的橙：暗 -> 亮。亮的收在桃色，不到白，一条柱子才不刺眼
RAMP = [(0.0, "#6b2a16"), (0.35, "#b85f34"), (0.65, "#e48a4c"), (0.88, "#f6b06e"), (1.0, "#fbd09a")]
# (中心, 摆幅, 每张图摆几下, 相位, 半宽)，单位都是贴图宽度的比例
STRANDS = [(0.40, 0.10, 2, 0.0, 0.016), (0.55, 0.13, 1, 2.6, 0.020)]
GOO, GOO_ALPHA, INK_ALPHA = "#c06a38", 0.17, 0.62        # 脓液的颜色、每层的浓度；黑丝的浓度


def column(w, h):
    """脓液：中间实、两边软，边缘一鼓一鼓的。宽度不超过原来针占的范围。"""
    t = 2 * np.pi * np.arange(h) / h
    x = (np.arange(w) + 0.5) / w
    cx = 0.475 + 0.02 * np.sin(2 * t + 0.7)
    rr = 0.185 + 0.03 * np.sin(3 * t) + 0.018 * np.sin(7 * t + 1.9)
    return np.clip((rr[:, None] - np.abs(x[None, :] - cx[:, None])) / 0.09, 0, 1) ** 1.3


def ramp(l):
    x = [p for p, _ in RAMP]
    c = np.array([[int(h[i:i + 2], 16) / 255 for i in (1, 3, 5)] for _, h in RAMP])
    return np.stack([np.interp(l, x, c[:, i]) for i in range(3)], -1)


def ink(w, h):
    """黑丝的浓度。每根粗细不匀，有两处几乎断开。"""
    y = np.arange(h * SS) / (h * SS)
    x = (np.arange(w * SS) + 0.5) / (w * SS)
    out = np.zeros((h * SS, w * SS))
    for i, (c, a, n, p, r) in enumerate(STRANDS):
        t = 2 * np.pi * y
        cx = c + a * np.sin(n * t + p) + a * 0.22 * np.sin((n + 3) * t + 1.7 * p + i)
        rr = r * (1 + 0.55 * np.sin((n + 1) * t + p * 2.3) + 0.35 * np.sin((n + 4) * t + i))
        d = np.abs(x[None, :] - cx[:, None])
        out = np.maximum(out, np.clip((np.maximum(rr, 0)[:, None] - d) / 0.006 + 0.5, 0, 1))
    return np.asarray(Image.fromarray((out * 255).astype("uint8")).resize((w, h), Image.LANCZOS), float) / 255


def main(src, dst, prev=None):
    a = np.asarray(Image.open(src).convert("RGBA"), float) / 255
    h, w = a.shape[:2]
    l = a[..., :3] @ np.array([.299, .587, .114])
    needle = a[..., 3:4]
    goo = column(w, h)[..., None] * GOO_ALPHA
    k = ink(w, h)[..., None] * INK_ALPHA
    g = grade.inverse(np.array([int(GOO[i:i + 2], 16) / 255 for i in (1, 3, 5)]))
    # 从下往上叠：脓液、黑丝、针
    al = goo
    c = np.broadcast_to(g, a[..., :3].shape)
    for top, ta in ((INK, k), (grade.inverse(ramp(l)), needle)):
        na = ta + al * (1 - ta)
        c = (top * ta + c * al * (1 - ta)) / np.maximum(na, 1e-6)
        al = na
    al = al[..., 0]
    Image.fromarray((np.clip(np.dstack([c, al]), 0, 1) * 255 + .5).astype("uint8"), "RGBA").save(dst, optimize=True)
    if prev:
        bg = np.full((h, w, 3), (.01, .03, .09))
        def stack(rgb, al):
            o = bg
            for dy, dx, f in ((0, 0, 1), (310, 14, -1), (640, -12, 1), (120, -18, -1), (470, 8, 1), (820, 20, -1)):       # 像游戏里那样叠六层
                r, q = (np.roll(np.roll(v, dy, 0), dx, 1)[:, ::f] for v in (rgb, al))
                o = o * (1 - q[..., None]) + r * q[..., None]
            return (np.clip(grade.forward(o), 0, 1) * 255).astype("uint8")
        one = (np.clip(grade.forward(bg * (1 - al[..., None]) + c * al[..., None]), 0, 1) * 255).astype("uint8")
        Image.fromarray(np.hstack([stack(a[..., :3], a[..., 3]), one, stack(c, al)])).save(prev, quality=90)
    print("alpha", al.min().round(2), al.max().round(2), "mean", al.mean().round(2), "| light", l.min().round(2), np.median(l).round(2), l.max().round(2), "|", os.path.getsize(dst), "bytes")


if __name__ == "__main__":
    main(*sys.argv[1:])