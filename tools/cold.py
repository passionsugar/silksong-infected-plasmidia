"""尸体“感染退掉”之后的样子：翅膀和眼睛熄灭，身体还是原来的冷色。用法: python -I cold.py <work>

尸体从头到尾只播 Roar 这一段（精灵 5、6、7、8），所以只画这四帧，拼成 textures/cold.png，
位置写进 cold.txt（精灵号 x y 宽 高，左下角起算的像素）。插件把它盖在尸体上慢慢显出来。
"""
import json
import os
import sys

import cv2
import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import grade  # noqa: E402
import paint as P  # noqa: E402

W = sys.argv[1]
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "textures")
FRAMES = (5, 6, 7, 8)
SW, SIZE = 1088, 1000

# 原图亮度 -> 屏幕上想要的颜色：灭掉的翅膀是暗的灰蓝膜，浅色环带还隐约看得出
X = np.array([0.0, 0.13, 0.22, 0.45, 0.62, 0.80, 0.92, 1.0])
C = np.array([P.hexc(h) for h in ("#0a0e15", "#111824", "#1b2634", "#2e3c4b", "#3a4a5a", "#526372", "#5f707e", "#687986")])
CS = grade.solid(C)
ES = grade.solid(np.array([P.hexc(h) for h in ("#04060a", "#05070c", "#06090e", "#080c12", "#0a0f16", "#0e141c", "#121a23", "#16202a")]))      # 空掉的眼睛


def cold(px, idx):
    """px: 原图（非预乘 0..1）。发光的地方换成熄灭的颜色，光晕去掉，其余一个像素都不动。"""
    _, w = P.recolor(px, warm=True)
    l, al = px[..., :3] @ P.LUM, px[..., 3]

    def ramp(c):
        return np.stack([np.interp(l, X, c[:, k]) for k in range(3)], -1)
    # 头上发光的只有眼睛：熄灭以后是空的，黑的
    (tx, ty), _, (hx, hy) = P.FIX.get(idx) or P.landmarks(px)
    d = np.hypot(hx - tx, hy - ty)
    ux, uy = (hx - tx) / d, (hy - ty) / d
    yy, xx = np.mgrid[:px.shape[0], :px.shape[1]]
    t, s = (xx - tx) * ux + (yy - ty) * uy, np.abs(-(xx - tx) * uy + (yy - ty) * ux)
    head = P.sstep(34, 44, t) * (1 - P.sstep(104, 116, s))
    tgt = ramp(CS) * (1 - head[..., None]) + ramp(ES) * head[..., None]
    w = np.maximum(w, head * P.sstep(.45, .6, l) * P.sstep(.02, .06, px[..., 1:3].max(-1) - px[..., 0]))      # 眼睛中间发白的部分
    out = px.copy()
    out[..., :3] = px[..., :3] * (1 - w[..., None]) + tgt * w[..., None]
    # 半透明的蓝光：熄灭了就没有了
    lit = P.sstep(0.45, 0.9, al) * (1 - head) + P.sstep(0.86, 0.99, al) * head
    out[..., 3] = al * (1 - w * (1 - lit))
    return out, int((w * head > .5).sum())

def main():
    a = np.load(os.path.join(P.S, "body.npy"), mmap_mode="r")
    now = np.load(os.path.join(W, "body_infected.npy"), mmap_mode="r")
    hg, wd = a.shape[:2]
    info = {s[0]: s for s in json.load(open(os.path.join(W, "prev", "BlueAngelCln.json"), encoding="utf-8"))["sprites"]}
    sheet = np.zeros((SIZE, SW, 4), np.float32)
    lines, rows = [], []
    x = y = 2
    row = 0
    for i in FRAMES:
        _, name, _, x0, y0, x1, y1, fl = info[i]
        assert not fl, "flipped frame"
        box = (slice(round((1 - y1) * hg), round((1 - y0) * hg)), slice(round(x0 * wd), round(x1 * wd)))
        px = np.asarray(a[box]).astype(np.float32) / 255
        q, n = cold(px, i)
        h, w = q.shape[:2]
        if x + w + 2 > SW:
            x, y, row = 2, y + row + 3, 0
        assert y + h + 2 <= SIZE, "cold atlas is full"
        # 透明处填上邻近的颜色，缩小时边上不发黑
        k = cv2.GaussianBlur(q[..., :3] * q[..., 3:], (0, 0), 3)
        m = cv2.GaussianBlur(q[..., 3], (0, 0), 3)[..., None]
        q[..., :3] = np.where(q[..., 3:] > .02, q[..., :3], np.clip(k / np.maximum(m, 1e-4), 0, 1))
        sheet[y:y + h, x:x + w] = q
        lines.append(f"{i} {x} {SIZE - y - h} {w} {h}")
        x, row = x + w + 3, max(row, h)
        print(name, f"{w}x{h}", "eye pixels", n)

        def shown(p):
            return grade.forward(p[..., :3]) * p[..., 3:] + np.array([.05, .06, .10]) * (1 - p[..., 3:])
        rows.append(np.vstack([shown(np.asarray(now[box]).astype(np.float32) / 255), shown(q)]))
    Image.fromarray((sheet.clip(0, 1) * 255 + .5).astype(np.uint8)).save(os.path.join(OUT, "cold.png"), optimize=True)
    open(os.path.join(OUT, "cold.txt"), "w", encoding="ascii", newline="\n").write("\n".join(lines) + "\n")
    hh = max(r.shape[0] for r in rows)
    rows = [np.pad(r, ((0, hh - r.shape[0]), (0, 8), (0, 0))) for r in rows]
    Image.fromarray((np.hstack(rows).clip(0, 1) * 255).astype(np.uint8)).save(os.path.join(W, "cold_prev.jpg"), quality=90)
    print("cold.png", os.path.getsize(os.path.join(OUT, "cold.png")))


main()
