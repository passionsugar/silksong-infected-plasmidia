"""把迪娅的图集改成前作“被感染”的样子（只在本机跑，输出给 pack.py 压成 BC7）。

用法: python -I paint.py <work> [preview] [debug] [out=<目录>] [only=<帧号,...>]
preview = 只处理预览用的帧；debug = 画出地标；out = 结果写到别处（默认就是 work）；only = 只处理这几帧，不存图集
色阶取自前作 infected_large_blob / Bursting Zombie；水疱用前作 large_blob / small_blob 原精灵。
"""
import json
import math
import os
import sys
from concurrent.futures import ThreadPoolExecutor

import cv2
import numpy as np
from PIL import Image
from scipy import ndimage as nd

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import grade  # noqa: E402
import wings as WG  # noqa: E402

Image.MAX_IMAGE_PIXELS = None
W = sys.argv[1]
PREVIEW = "preview" in sys.argv
DEBUG = "debug" in sys.argv
OUT = next((a[4:] for a in sys.argv if a.startswith("out=")), W)
ONLY = next(({int(v) for v in a[5:].split(",")} for a in sys.argv if a.startswith("only=")), None)
S = os.path.join(W, "src")
cv2.setNumThreads(1)


def hexc(s):
    return [int(s[i:i + 2], 16) / 255 for i in (1, 3, 5)]


# 亮度 -> 感染色。描边的深蓝落在 0.12~0.22，翅膀底色 0.62，浅色环带 0.8 以上。
RAMP = [(0.00, "#1c0705"), (0.06, "#521a11"), (0.13, "#8e3527"), (0.22, "#c9523c"), (0.40, "#ee7550"), (0.54, "#fb9360"),
        (0.66, "#ff9f66"), (0.80, "#ffb57c"), (0.92, "#ffcb98"), (1.00, "#ffdcb4")]
RX = np.array([r[0] for r in RAMP])
RC = grade.texture(np.array([hexc(r[1]) for r in RAMP]))      # 反算过战斗调色，显示出来才是上面这些颜色
RS = grade.solid(np.array([hexc(r[1]) for r in RAMP]))        # 不透明处用的
GLOW = np.array(hexc("#ff7a2c"))          # 半透明光晕不反算：淡了在暗处会被调色翻蓝
LUM = np.array([0.299, 0.587, 0.114])


def ramp(l, al=None):
    t = np.stack([np.interp(l, RX, RC[:, k]) for k in range(3)], -1)
    if al is None:
        return t
    k = sstep(0.6, 0.95, al)[..., None]
    return t * (1 - k) + np.stack([np.interp(l, RX, RS[:, k]) for k in range(3)], -1) * k


def sstep(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


# 针、光弹：飞的时候一直在淡入淡出，要更饱和
SX = np.array([0.0, 0.25, 0.5, 0.8, 0.95, 1.0])
SC = np.array([[.19, .035, .01], [.80, .36, .10], [1, .60, .22], [1, .74, .36], [1, .88, .60], [1, .95, .78]])


def recolor(px, bubble=False, warm=False, shot=False):
    """px: float RGBA 0..1（非预乘）。蓝/青 -> 感染色阶；灰黑甲壳不动。"""
    rgb, al = px[..., :3], px[..., 3]
    v = rgb.max(-1)
    ch = np.maximum(rgb[..., 1], rgb[..., 2]) - rgb[..., 0]
    cool = ch / np.maximum(v, 1e-3)
    w = sstep(0.17, 0.32, cool) * sstep(0.14, 0.24, ch)
    w = np.maximum(w, sstep(0.88, 0.96, v) * sstep(0.02, 0.07, ch))   # 白环带、白光里残留的青
    # 半透明的暗蓝光晕：绝对色差小，但属于发光
    w = np.maximum(w, sstep(0.35, 0.6, cool) * sstep(0.05, 0.12, ch) * (1 - sstep(0.5, 0.85, al)))
    if warm:
        w = np.maximum(w, sstep(0.72, 0.9, v) * sstep(0.02, 0.07, ch))
    l = rgb @ LUM
    tgt = ramp(l, al)
    # 光晕（半透明的蓝）用更饱和的橙
    soft = (1 - sstep(0.45, 0.9, al)) * sstep(0.2, 0.45, l) * (1 - sstep(0.75, 0.95, l))
    tgt = tgt * (1 - 0.65 * soft[..., None]) + GLOW * 0.65 * soft[..., None]
    if bubble:
        # 护罩：不管原来偏灰还是偏蓝，整个当成一只大水疱；最暗的剪影留着
        w = np.maximum(w, sstep(0.08, 0.24, v))
        tgt = ramp(np.clip(l * 0.93, 0, 1), None if bubble == "shield" else np.full_like(l, 0.78))        # 身体图集里的护罩更半透明，蓝要多压一点
    if shot:
        w = np.maximum(w, sstep(0.25, 0.5, v))
        tgt = np.stack([np.interp(l, SX, SC[:, k]) for k in range(3)], -1)
    out = rgb * (1 - w[..., None]) + tgt * w[..., None]
    if warm:
        # 白光帧、白色投射物：压成暖白
        k = sstep(0.55, 0.95, l) * (1 - w)
        out = out * (1 - k[..., None]) + out * np.array([1.0, 0.93, 0.76]) * k[..., None]
    return np.concatenate([np.clip(out, 0, 1), al[..., None]], -1), w


BLOBS = [np.asarray(Image.open(os.path.join(S, "hk1", f"h343__sp_{n}.png")).convert("RGBA")).astype(np.float32) / 255
         for n in ("large_blob_030000", "large_blob_020000", "large_blob_010000", "small_blob_030000", "small_blob_020000", "small_blob_010000")]

for _b in BLOBS:
    _b[..., :3] = grade.solid(_b[..., :3])


def paste_blob(dst, kind, cx, cy, size, ang, squash=1.0, alpha=1.0, white=0.0):
    """把一只前作水疱贴到 dst（float RGBA）。size = 直径像素。"""
    p = BLOBS[kind].copy()
    if white:
        p[..., :3] = p[..., :3] * (1 - white) + np.array([1.0, 0.95, 0.82], np.float32) * white
    bh, bw = p.shape[:2]
    s = size / max(bh, bw)
    c, si = math.cos(ang) * s, math.sin(ang) * s
    m = np.array([[c, -si * squash, 0], [si, c * squash, 0]], np.float64)
    m[:, 2] = [cx - m[0, 0] * bw / 2 - m[0, 1] * bh / 2, cy - m[1, 0] * bw / 2 - m[1, 1] * bh / 2]
    p[..., :3] *= p[..., 3:]
    if s < 0.7:
        p = cv2.GaussianBlur(p, (0, 0), 0.35 / s)
    h, w = dst.shape[:2]
    o = cv2.warpAffine(p, m, (w, h), flags=cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT) * alpha
    a0, a1 = dst[..., 3], o[..., 3]
    ra = a1 + a0 * (1 - a1)
    hit = a1 > 1e-3
    mix = (o[..., :3] + dst[..., :3] * (a0 * (1 - a1))[..., None]) / np.maximum(ra, 1e-4)[..., None]
    dst[..., :3] = np.where(hit[..., None], mix, dst[..., :3])
    dst[..., 3] = np.where(hit, ra, a0)


def landmarks(px):
    """在原图（竖直方向）上找胸口（最厚的黑块）、腹（亮灰甲）和头的方向。返回 (胸xy, 腹xy, 头xy)。"""
    rgb, al = px[..., :3], px[..., 3]
    v = rgb.max(-1)
    ch = np.maximum(rgb[..., 1], rgb[..., 2]) - rgb[..., 0]
    op = al > 0.85
    black = op & (v < 0.10)
    gray = op & (ch < 0.15) & (v > 0.12) & (v < 0.95)
    dt = nd.distance_transform_edt(nd.binary_closing(black, iterations=1))
    if dt.max() < 9:
        return None
    # 胸口：最厚处附近整块黑毛领的重心（半径放大到两瓣都算进来，不然会在左右两瓣之间跳）
    ty, tx = np.unravel_index(np.argmax(nd.gaussian_filter(dt, 4)), dt.shape)
    yy, xx = np.mgrid[:op.shape[0], :op.shape[1]]
    for rad in (34, 58, 58, 58):
        m = (dt > 3.5) & ((xx - tx) ** 2 + (yy - ty) ** 2 < rad ** 2)
        if m.sum() < 60:
            break
        tx, ty = xx[m].mean(), yy[m].mean()
    # 腹：细长的亮灰甲；头：另一侧更宽的灰甲
    ys, xs = np.nonzero(gray)
    d = np.hypot(xs - tx, ys - ty)
    k = (d > 38) & (d < 210)
    if k.sum() < 400:
        return None
    gx, gy, wt = xs[k] - tx, ys[k] - ty, v[ys[k], xs[k]]
    best = None
    for deg in range(0, 360, 5):
        ux, uy = math.cos(math.radians(deg)), math.sin(math.radians(deg))
        t, s = gx * ux + gy * uy, -gx * uy + gy * ux
        ab = (t > 35) & (np.abs(s) < 36)                    # 腹：窄条
        hd = (t < -25) & (np.abs(s) < 110)                  # 头：对面宽块
        side = (t > 0) & (np.abs(s) > 48)                   # 腹侧不该有宽灰甲
        sc = min(ab.sum(), 7000) + 0.6 * min(hd.sum(), 9000) - 1.6 * side.sum()
        if ab.sum() > 300 and (best is None or sc > best[0]):
            best = (sc, ux, uy, ab, hd)
    if best is None:
        return None
    _, ux, uy, ab, hd = best
    ax, ay = tx + np.average(gx[ab], weights=wt[ab]), ty + np.average(gy[ab], weights=wt[ab])
    if hd.sum() > 300:
        hx, hy = tx + gx[hd].mean(), ty + gy[hd].mean()
    else:
        hx, hy = tx - ux * 75, ty - uy * 75
    return (tx, ty), (ax, ay), (hx, hy)


# 自动找错的帧：精灵号 -> ((胸), (腹), (头))，竖直方向的像素；None = 这帧不贴
FIX = {i: None for i in (50, 51, 52, 53, 54, 76, 77, 78, 79, 80, 81, 88, 91)}
FIX.update({14: ((248, 190), (254, 345), (241, 125)), 17: ((270, 172), (277, 326), (262, 118)),
            40: ((186, 152), (278, 145), (103, 149)), 89: ((279, 177), (281, 296), (281, 84))})


EYE = grade.solid(np.array(hexc("#ff9f66")))
DOT = grade.solid(np.array(hexc("#ec6a4c")))


def eyes(px_src, dst, idx, strict=False):
    """前作被感染的虫子：眼睛是实心的橙，没有高光。头上小块的蓝白连通块就是眼睛和小点；翅膀的块大得多。"""
    lm = FIX[idx] if idx in FIX else landmarks(px_src)
    if lm is None:
        return 0
    (tx, ty), _, (hx, hy) = lm
    d = math.hypot(hx - tx, hy - ty) or 1
    ux, uy = (hx - tx) / d, (hy - ty) / d
    rgb, al = px_src[..., :3], px_src[..., 3]
    v = rgb.max(-1)
    cool = (np.maximum(rgb[..., 1], rgb[..., 2]) - rgb[..., 0]) / np.maximum(v, 1e-3)
    light = (al > 0.5) & (v > 0.30) & ((cool > 0.42) | (v > 0.80))
    if strict:                          # 眼睛周围有火光的帧：只认实的、亮的
        light = (al > 0.97) & (v > 0.62) & ((cool > 0.42) | (v > 0.86))
    lab, n = nd.label(light)
    k = 0
    for i, b in enumerate(nd.find_objects(lab), 1):
        m = lab[b] == i
        area = int(m.sum())
        if not 12 < area < 3200:
            continue
        cy, cx = b[0].start + np.nonzero(m)[0].mean(), b[1].start + np.nonzero(m)[1].mean()
        t, s = (cx - tx) * ux + (cy - ty) * uy, abs(-(cx - tx) * uy + (cy - ty) * ux)
        if t < 34 or s > 118 or (cool[b][m] > 0.42).mean() < 0.25:
            continue
        box = (slice(max(0, b[0].start - 3), b[0].stop + 3), slice(max(0, b[1].start - 3), b[1].stop + 3))
        f = nd.binary_fill_holes(nd.binary_dilation(lab[box] == i, iterations=1)).astype(np.float32)
        f = (cv2.GaussianBlur(f, (0, 0), 0.8) * sstep(0.16, 0.34, v[box]))[..., None]
        dst[box][..., :3] = dst[box][..., :3] * (1 - f) + (EYE if area > 260 else DOT) * f
        k += 1
    return k


def pustules(px_src, dst, idx):
    """按地标放水疱：胸口一簇、腹部两只、头冠根部几只小的。"""
    lm = FIX[idx] if idx in FIX else landmarks(px_src)
    if DEBUG:
        print(idx, px_src.shape[:2], [tuple(int(v) for v in q) for q in lm] if lm else None)
    if lm is None:
        return "no-landmark"
    (tx, ty), (ax, ay), (hx, hy) = lm
    op = px_src[..., 3] > 0.85
    h, w = op.shape
    solid = nd.gaussian_filter(op.astype(np.float32), 4)

    def frame(x1, y1):
        dx, dy = x1 - tx, y1 - ty
        d = max(1e-3, math.hypot(dx, dy))
        return dx / d, dy / d, d
    aux, auy, ad = frame(ax, ay)
    hux, huy, hd = frame(hx, hy)
    ang = math.atan2(auy, aux) - math.pi / 2
    # 部位, 种类, 沿轴（部位距离的倍数；胸口是像素）, 侧向像素, 直径, 自转
    plan = [
        ("a", 3, 0.62, 15, 23, 0.4), ("a", 0, 1.10, -13, 42, 0.3), ("a", 1, 1.42, 8, 26, -0.4),
        ("h", 4, 0.62, 5, 18, 0.0), ("h", 3, 0.95, 60, 24, 0.4), ("h", 5, 1.12, -66, 19, 0.0), ("h", 5, 0.72, -47, 15, 0.7),
        ("t", 1, 0, 19, 33, 0.5), ("t", 0, 5, -17, 41, -0.5), ("t", 2, 23, 5, 25, 0.0),
    ]
    k = 0
    for part, kind, t, s, size, a in plan:
        for _ in range(9):
            if part == "a":
                x, y = tx + aux * ad * t - auy * s, ty + auy * ad * t + aux * s
            elif part == "h":
                x, y = tx + hux * hd * t - huy * s, ty + huy * hd * t + hux * s
            else:
                x, y = tx + aux * t - auy * s, ty + auy * t + aux * s
            xi, yi = int(round(x)), int(round(y))
            if 0 <= xi < w and 0 <= yi < h and solid[yi, xi] > 0.7:
                break
            s *= 0.8            # 落在身体外面就往轴线收
        else:
            continue
        paste_blob(dst, kind, x, y, size, ang + a, 0.92)
        k += 1
    if DEBUG:
        for (x, y), c in (((tx, ty), (0, 1, 0)), ((ax, ay), (1, 1, 0)), ((hx, hy), (1, 0, 1))):
            cv2.circle(dst, (int(x), int(y)), 7, (*c, 1), -1)
    return f"ok{k}"


def upright(a):
    """tk2d flipped：图集里存的是 x、y 对调的图，转回竖直方向（自己就是自己的逆）。"""
    return np.ascontiguousarray(np.swapaxes(a[::-1, ::-1], 0, 1))


# 翅膀的力度：一般 1；光晕重、扇得糊的帧淡一点；整个人是白光或一团黑影的帧（一闪而过）不画
SKIP = {51, 52, 53, 54, 76, 77, 78, 79, 80, 81, 82, 83, 84, 85, 86, 88}
FORCE = {i: .85 for i in (*range(0, 18), 34, 49, 50, 87, 91, *range(112, 117))} | {i: .62 for i in range(92, 97)}


def main():
    a = np.load(os.path.join(S, "body.npy"), mmap_mode="r")
    info = json.load(open(os.path.join(W, "prev", "BlueAngelCln.json"), encoding="utf-8"))
    hg, wd = a.shape[:2]
    boxes = {}
    for i, n, _, x0, y0, x1, y1, fl in info["sprites"]:
        b = (round(x0 * wd), round((1 - y1) * hg), round(x1 * wd), round((1 - y0) * hg))
        boxes.setdefault(b, (i, n, fl))
    todo = list(boxes.items())
    if PREVIEW:
        want = {18, 19, 0, 7, 10, 14, 17, 31, 36, 40, 46, 70, 84, 89, 95, 98, 99, 105}
        todo = [t for t in todo if t[1][0] in want]
    if ONLY:
        todo = [t for t in todo if t[1][0] in ONLY]
    save = not (PREVIEW or ONLY)
    out = np.array(a) if save else None
    res = {}

    def cut(b, fl):
        px = a[b[1]:b[3], b[0]:b[2]].astype(np.float32) / 255
        return upright(px) if fl else px

    # 先看一遍所有帧：翅膀少于三片的一侧，按同一段动画里三片齐全的帧来认是哪一片
    def look(t):
        b, (i, n, fl) = t
        if i in SKIP or "projectile" in n or "bubble_shield" in n:
            return i, n, []
        px = cut(b, fl)
        ws, _ = WG.find(px, FIX[i] if i in FIX else landmarks(px))
        return i, n, [(w.side, abs(w.turn)) for w in ws]
    seen = {}
    with ThreadPoolExecutor(2) as ex:
        for i, n, ws in ex.map(look, boxes.items() if not ONLY else todo):
            for s in (0, 1):
                q = sorted(v for k, v in ws if k == s)
                if len(q) == 3:
                    seen.setdefault((n[:-4], s), []).append(q)
    typical = {k: np.mean(v, 0) for k, v in seen.items()}

    def one(t):
        b, (i, n, fl) = t
        px = cut(b, fl)
        bub = "bubble_shield" in n
        warm = any(k in n for k in ("cast", "projectile", "tele", "antic", "dive", "drift"))
        body = not bub and "projectile" not in n
        ws, src = [], px
        if body and i not in SKIP:
            lm = FIX[i] if i in FIX else landmarks(px)
            ty = {s: typical.get((n[:-4], s)) for s in (0, 1)}
            ws, f = WG.find(px, lm)
            if ws:
                WG.rank(ws, ty)
                src = WG.fray(px, ws)
                ws, f = WG.find(src, lm)            # 边收过，重新量一遍
                WG.rank(ws, ty)
        q, _ = recolor(src, "shield" if bub else False, warm, "projectile" in n)
        if ws:
            WG.detail(src, q, ws, f, ramp, FORCE.get(i, 1.0))
        st = "-"
        if body:
            st = f"ok eyes{eyes(px, q, i)} wings" + "".join(f" {w.side}{w.rank}" for w in ws)        # 脓包由插件挂在身上（overlay.py），不画进图集
        res[i] = (n, st)
        back = upright(q) if fl else q
        if save:
            out[b[1]:b[3], b[0]:b[2]] = np.clip(back * 255 + 0.5, 0, 255).astype(np.uint8)
        return i, (np.clip(q, 0, 1) * 255 + .5).astype(np.uint8)

    with ThreadPoolExecutor(2) as ex:
        done = sorted(ex.map(one, todo), key=lambda r: r[0])
    print("\n".join(f"{i} {r[0]} {r[1]}" for i, r in sorted(res.items()) if r[1] != "-"))
    if ONLY:
        np.savez(os.path.join(OUT, "only.npz"), **{str(i): q for i, q in done})
        return
    # 预览拼图
    cell, cols = (400, 6) if PREVIEW else (240, 10)
    show = done if PREVIEW else [d for d in done if "projectile" not in res[d[0]][0]]
    rows = math.ceil(len(show) / cols)
    sheet = Image.new("RGBA", (cols * cell, rows * cell), (48, 52, 64, 255))
    for k, (i, q) in enumerate(show):
        im = Image.fromarray(q)
        im.thumbnail((cell - 4, cell - 4))
        sheet.alpha_composite(im, ((k % cols) * cell + 2, (k // cols) * cell + 2))
    sh = np.asarray(sheet.convert("RGB")).copy()
    for k, (i, _) in enumerate(show):
        cv2.putText(sh, str(i), ((k % cols) * cell + 4, (k // cols) * cell + 20), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (255, 255, 255), 1, cv2.LINE_AA)
    Image.fromarray(sh).save(os.path.join(OUT, "paint_prev.jpg"), quality=88)
    if save:
        np.save(os.path.join(OUT, "body_infected.npy"), out)


if __name__ == "__main__":
    main()
