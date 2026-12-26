"""战斗调色（GradeMarker Battle：三条曲线 + 饱和度 1.22）的模拟和反算。
用法: python -I grade.py            打印色阶在屏幕上的样子和补偿后的色阶
"""
import numpy as np

SAT = 1.22
LUM = np.array([0.2126, 0.7152, 0.0722])
# (时间, 值, 入切线, 出切线)，来自 Bay_Cave_10 的 GradeMarker Battle
KEYS = {
    "r": [(0, 0, .437671, .437671), (.244871, .144454, 1.00002, 1.00002), (.802895, .811218, 1.00017, 1.00017), (1, 1, 1, 1)],
    "g": [(0, 0, .888243, .888243), (.610842, .542576, 1.03183, 1.03183), (1, 1, 1.17542, 1.17542)],
    "b": [(0, 0, 2.24447, 2.24447), (.460233, .382917, .999868, .999868), (1, 1, 1.25581, 1.25581)],
}


def curve(keys, x):
    y = np.zeros_like(x)
    for (t0, v0, _, m0), (t1, v1, m1, _) in zip(keys, keys[1:]):
        k = (x >= t0) & (x <= t1)
        d = t1 - t0
        s = (x[k] - t0) / d
        y[k] = (2*s**3 - 3*s**2 + 1)*v0 + (s**3 - 2*s**2 + s)*d*m0 + (-2*s**3 + 3*s**2)*v1 + (s**3 - s**2)*d*m1
    return y


GRID = np.linspace(0, 1, 1025)
LUT = np.stack([curve(KEYS[c], GRID) for c in "rgb"], -1)


def forward(c):
    c = np.clip(np.asarray(c, float), 0, 1)
    o = np.stack([np.interp(c[..., i], GRID, LUT[:, i]) for i in range(3)], -1)
    l = (o @ LUM)[..., None]
    return np.clip(l + (o - l) * SAT, 0, 1)


def inverse(c):
    """屏幕上想要 c，贴图该是什么。超出范围的截断。"""
    c = np.asarray(c, float)
    l = (c @ LUM)[..., None]          # 饱和度变换不改亮度
    o = np.clip(l + (c - l) / SAT, 0, 1)
    out = []
    for i in range(3):
        y = np.maximum.accumulate(LUT[:, i])
        out.append(np.interp(o[..., i], y + np.arange(len(y)) * 1e-9, GRID))
    return np.stack(out, -1)


def texture(c):
    """贴图用的颜色：反算之后再压蓝。补偿满的桃色一变暗（淡出、半透明）就发粉发灰，压掉一截蓝就一直是橙的。"""
    o = inverse(c)
    l = np.asarray(c, float) @ LUM
    o[..., 2] *= np.interp(l, [0.05, 0.12, 0.68, 0.80, 0.92], [1.0, 0.65, 0.65, 0.80, 0.97])
    return o


def solid(c):
    """不透明的东西（翅膀、眼睛、脓包）：不会淡出，几乎全反算，屏幕上就是前作的桃橙。"""
    o = inverse(c)
    o[..., 2] *= 0.94
    return o


def hexs(c):
    return "#%02x%02x%02x" % tuple(int(round(v * 255)) for v in np.clip(c, 0, 1))


if __name__ == "__main__":
    import re, os
    src = open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "paint.py"), encoding="utf-8").read()
    for l, h in re.findall(r'\((\d\.\d\d), "(#[0-9a-f]{6})"\)', src):
        c = np.array([int(h[i:i+2], 16) / 255 for i in (1, 3, 5)])
        inv = inverse(c)
        print(l, "want", h, "| shown now", hexs(forward(c)), "| compensated", hexs(inv), "-> shown", hexs(forward(inv)))
    for g in (.05, .1, .2, .3, .5, .7, .9):
        print("grey", g, "->", hexs(forward([g]*3)))
