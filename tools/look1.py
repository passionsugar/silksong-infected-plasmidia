"""本机：拼回迪娅主图集，截几帧放大看，并统计两边的色阶。用法: python -I look1.py <work>"""
import json
import os
import sys

import numpy as np
from PIL import Image

Image.MAX_IMAGE_PIXELS = None
W = sys.argv[1]
S = os.path.join(W, "src")
body = os.path.join(S, "body.npy")
if not os.path.exists(body):
    a = np.concatenate([np.asarray(Image.open(os.path.join(S, f"body_{k}.webp")).convert("RGBA")) for k in range(8)], 0)
    np.save(body, a)
a = np.load(body)
info = json.load(open(os.path.join(W, "prev", "BlueAngelCln.json"), encoding="utf-8"))
hg, wd = a.shape[:2]
sp = info["sprites"]
print("atlas", a.shape)
print(" ".join(f"{s[0]}:{s[1]}" for s in sp))


def crop(i):
    _, n, _, x0, y0, x1, y1, fl = sp[i]
    b = (round(x0 * wd), round((1 - y1) * hg), round(x1 * wd), round((1 - y0) * hg))
    return Image.fromarray(a[b[1]:b[3], b[0]:b[2]]), n, b, fl


pick = [int(v) for v in sys.argv[2].split(",")] if len(sys.argv) > 2 else [18, 0, 10, 25, 40, 55, 70, 85, 95, 100, 105, 110]
sheet = Image.new("RGBA", (4 * 480, 3 * 480), (60, 64, 74, 255))
for k, i in enumerate(pick[:12]):
    c, n, b, fl = crop(i)
    print(i, n, b, c.size, "flip", fl)
    c.thumbnail((470, 470))
    sheet.alpha_composite(c, ((k % 4) * 480 + 5, (k // 4) * 480 + 5))
sheet.convert("RGB").save(os.path.join(W, "look1.jpg"), quality=90)


def ramp(p):
    l = p @ [0.299, 0.587, 0.114]
    q = np.percentile(l, [0, 3, 10, 25, 50, 75, 90, 97, 100])
    return " ".join("#%02x%02x%02x" % tuple(int(v) for v in p[(l >= u) & (l <= v)].mean(0)) for u, v in zip(q[:-1], q[1:]))


for f in ("h343__sp_large_blob_030000", "h343__sp_large_blob_010000", "h343__tk_Orange_Glob", "h343__sp_vine_01", "hres__sp_spatter_orange", "hres__sp_hit_orange", "h40__tk_Bursting_Zombie"):
    b = np.asarray(Image.open(os.path.join(S, "hk1", f + ".png")).convert("RGBA")).astype(float)
    p = b[b[..., 3] > 250][:, :3]
    if "Bursting" in f:
        p = p[(p[:, 0] > 200) & (p[:, 2] < 150)]
    if len(p) > 20:
        print(f, b.shape, ramp(p))
s = a[::2, ::2].astype(float)
p = s[(s[..., 3] > 250) & (s[..., 2] - s[..., 0] > 60)][:, :3]
print("angel blues", len(p), ramp(p))
m = (s[..., 3] > 20) & (s[..., 3] < 200)
print("semi alpha, rgb>alpha share", round(float(((s[..., :3].max(-1) > s[..., 3] + 3) & m).sum() / max(1, m.sum())), 3))
