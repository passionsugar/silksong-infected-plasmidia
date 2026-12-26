"""抓取演出图集 bay_angel、俯冲泡泡图集 bay_angel_bubble_dive 上色。用法: python -I paint_angel.py <work> [out=<目录>]

每张小图的位置来自图集自己的数据（work/ref/angel_atlas.json），按名字分别处理：
演出背景（巨大本体的一排眼睛、头顶的光斑、伤害镜头的光）压暗，前景的她和气泡按前作的桃橙画，翅膀的脉络、鼓包和战斗里是同一套（wings.py）。
"""
import json
import os
import sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import grade  # noqa: E402
import paint as P  # noqa: E402
import wings as WG  # noqa: E402

W = sys.argv[1]
S = os.path.join(W, "src")
OUT = P.OUT

# 名字开头 -> 亮度倍数（屏幕叠加的光，压暗 = 变弱）
DIM = {"BA_lense_grab_main_body_eyes_open_flare": .26, "BA_lense_grab_extras_0002_1": .40, "lense_hit_end_0002_1": .45, "lense_hit_end_0001_1": .5,
       "blue_angel_binding_circle_flare": .50, "blue_angel_binding_circle": .72, "Angel_eye_beam": .80}
HORNET = ("BA_hornet_dummy", "BA_hornet_death", "lense_death", "lense_hit_end_0000")


def prev(a, path, size):
    im = Image.fromarray(a)
    im.thumbnail(size)
    bg = Image.new("RGBA", im.size, (48, 52, 64, 255))
    bg.alpha_composite(im)
    bg.convert("RGB").save(path, quality=88)


def giant(px):
    """巨大本体：一排眼睛是实心的暗橙，上亮下暗；壳不动。"""
    rgb, al = px[..., :3], px[..., 3]
    v = rgb.max(-1)
    ch = np.maximum(rgb[..., 1], rgb[..., 2]) - rgb[..., 0]
    w = (P.sstep(.16, .34, ch / np.maximum(v, 1e-3)) * P.sstep(.06, .16, ch))[..., None]
    x = [0, .15, .35, .60, .85, 1]
    c = grade.texture(np.array([P.hexc(h) for h in ("#0d0809", "#2b1512", "#6a3324", "#a65a3c", "#c9744d", "#dd8a60")]))
    t = np.stack([np.interp(rgb @ P.LUM * 1.1, x, c[:, k]) for k in range(3)], -1)
    o = px.copy()
    o[..., :3] = rgb * (1 - w) + t * w
    return o


def light(px, k):
    """黑底上的光：亮度决定橙的深浅，再整体压暗。"""
    l = px[..., :3] @ P.LUM
    v = px[..., :3].max(-1)
    o = px.copy()
    o[..., :3] = P.ramp(np.clip(np.maximum(l, v * .55) * k * 1.05, 0, 1)) * (P.sstep(0, .16, v) * (k + (1 - k) * .25))[..., None]
    return o


def cast(px, name):
    blk = (px[..., 3] > .85) & (px[..., :3].max(-1) < .10)
    from scipy import ndimage as nd
    dt = nd.distance_transform_edt(nd.binary_closing(blk))
    h, w = blk.shape
    dt[:, :int(w * .30)] = dt[:, int(w * .70):] = 0
    dt[int(h * .62):] = 0
    ys, xs = np.nonzero(dt > dt.max() * .55)
    cx, cy = xs.mean(), 206.0               # 五帧的胸口都在这个高度，腹部比胸口厚，不能按厚度找
    P.FIX[-1] = ((cx, cy), (cx, cy + 120), (cx, cy - 78))
    src = px.astype(np.float32)
    ws, f = WG.find(src, P.FIX[-1])
    if ws:
        WG.rank(ws)
        src = WG.fray(src, ws)
        ws, f = WG.find(src, P.FIX[-1])
        WG.rank(ws)
    q, _ = P.recolor(src)
    if ws:
        WG.detail(src, q, ws, f, P.ramp, .85)
    n = P.eyes(px, q, -1, True)
    print(name, "chest", round(cx), round(cy), "eyes", n, "wings", " ".join(f"{g.side}{g.rank}" for g in ws))      # 脓包由插件贴（overlay.py 的 CAST）
    return q


def main():
    a = np.asarray(Image.open(os.path.join(S, "angel.webp")).convert("RGBA")).astype(np.float32) / 255
    j = json.load(open(os.path.join(W, "ref", "angel_atlas.json")))
    h = a.shape[0]
    out = a.copy()
    # 图集拼得很紧，小图的外框互相重叠：按连通块认领，归给装得下它的最小的那个框
    from scipy import ndimage as nd
    lab, _ = nd.label(a[..., 3] > .008, structure=np.ones((3, 3)))
    rects = {n: (round(v[1]) - 2, round(h - v[2] - v[4]) - 2, round(v[1] + v[3]) + 2, round(h - v[2]) + 2) for n, v in j.items()}
    owner = {}
    for k, b in enumerate(nd.find_objects(lab), 1):
        fit = [(q[2] - q[0]) * (q[3] - q[1]) for q in rects.values()]
        best = min(((s, n) for s, (n, q) in zip(fit, rects.items()) if q[0] <= b[1].start and q[1] <= b[0].start and q[2] >= b[1].stop and q[3] >= b[0].stop), default=None)
        if best is None:
            ov = lambda q: max(0, min(q[2], b[1].stop) - max(q[0], b[1].start)) * max(0, min(q[3], b[0].stop) - max(q[1], b[0].start))
            best = max((ov(q), n) for n, q in rects.items())
            if (b[1].stop - b[1].start) * (b[0].stop - b[0].start) > 900:
                print("  no single owner:", [b[1].start, b[0].start, b[1].stop, b[0].stop], "->", best[1])
        owner.setdefault(best[1], []).append(k)
    for n, (_, x, y, rw, rh, st, _, _) in sorted(j.items()):
        if n.startswith(HORNET):
            continue
        x0, y0, x1, y1 = round(x) - 1, round(h - y - rh) - 1, round(x + rw) + 1, round(h - y) + 1
        box = (slice(max(0, y0), y1), slice(max(0, x0), x1))
        rot = (st >> 2) & 15                # 0 正 1 左右翻 2 上下翻 3 转 180
        mine = np.isin(lab[box], owner.get(n, []))
        px = a[box] * mine[..., None]
        px = px[:, ::-1] if rot in (1, 3) else px
        px = np.ascontiguousarray(px[::-1] if rot in (2, 3) else px)
        dim = next((v for k, v in DIM.items() if n.startswith(k)), None)
        if n.startswith("BA_lense_grab_main_body_eyes_open0") or n == "BA_lense_grab_extras_0003_1":
            q = giant(px)
        elif n.startswith("BA_lense_grab_cast"):
            q = cast(px, n)
        elif n == "BA_lense_grab_main_body_roots":
            q = px
        elif dim is not None:
            q = light(px, dim)
        elif n.startswith(("BA_lense_pulse", "BA_lense_grab_extras_0001")):
            q, _ = P.recolor(px, True)
        else:
            q, _ = P.recolor(px)
            c2 = px[..., 2] - px[..., 0]            # 光斑里的灰蓝、暗蓝晕
            v = px[..., :3].max(-1)
            w = (np.maximum(P.sstep(.03, .09, c2), P.sstep(.25, .5, c2 / np.maximum(v, 1e-3)) * P.sstep(.01, .04, v)))[..., None]
            q[..., :3] = q[..., :3] * (1 - w) + P.ramp(np.clip(px[..., :3] @ P.LUM * 1.05, 0, 1)) * P.sstep(0, .10, v)[..., None] * w
        q = q[::-1] if rot in (2, 3) else q
        q = q[:, ::-1] if rot in (1, 3) else q
        out[box] = np.where(mine[..., None], q, out[box])
    out8 = np.clip(out * 255 + .5, 0, 255).astype(np.uint8)
    np.save(os.path.join(OUT, "angel_infected.npy"), out8)
    prev(out8, os.path.join(OUT, "angel_prev.jpg"), (1000, 2000))

    a = np.asarray(Image.open(os.path.join(S, "dive.webp")).convert("RGBA")).astype(np.float32) / 255
    out, _ = P.recolor(a, True)
    out8 = np.clip(out * 255 + .5, 0, 255).astype(np.uint8)
    np.save(os.path.join(OUT, "dive_infected.npy"), out8)
    prev(out8, os.path.join(OUT, "dive_prev.jpg"), (700, 700))


main()
