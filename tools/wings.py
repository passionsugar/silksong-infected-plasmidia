"""翅膀的感染细节：脉络、小鼓包、深浅不匀、不整齐的边。paint.py 和 paint_angel.py 调用。

每片翅膀先分出来，建一套自己的坐标：t 从翅根 0 到翅尖 1，s 从一侧边 -1 到另一侧边 1。
细节全画在 (t, s) 上，种子固定，按“左右 + 第几片”取花样，所以翅膀怎么扇，花纹都跟着走，不会逐帧乱跳。
画风照前作的脓包：平涂、珊瑚红细描边、少量深斑点。
"""
import math

import cv2
import numpy as np
from scipy import ndimage as nd

import grade

LUM = np.array([0.299, 0.587, 0.114])
FULL = 135.0            # 一片完整翅膀露出来的长度（像素）


def _hex(s):
    return grade.solid(np.array([int(s[i:i + 2], 16) / 255 for i in (1, 3, 5)]))


VEIN, PATCH, BUMP = _hex("#e4694a"), _hex("#f58b5b"), _hex("#ffb884")


def _step(a, b, x):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


class Wing:
    """一片翅膀：所在的框、掩码、坐标。"""

    def __init__(self, box, mask, chest):
        self.box, self.mask = box, mask
        ys, xs = np.nonzero(mask)
        p = np.stack([xs + box[1].start, ys + box[0].start], 1).astype(np.float64)
        c = p.mean(0)
        ev, vec = np.linalg.eigh(np.cov(p.T))
        d = vec[:, 1]
        if (c - chest) @ d < 0:
            d = -d
        self.area, self.long = len(p), math.sqrt(ev[1] / max(ev[0], 1e-3))
        self.d, self.n = d, np.array([-d[1], d[0]])
        self.c = c
        self.angle = math.atan2(*(c - chest)[::-1])
        u, v = (p - c) @ d, (p - c) @ self.n
        lo, hi = np.percentile(u, [.4, 99.6])
        root = (np.asarray(chest) - c) @ d + 48             # 翅根该在的地方；露出来的部分离它很远 = 根被挡住了
        self.u0 = lo if lo - root < 26 or hi - lo > FULL * .8 else max(root, hi - FULL * 1.05)
        self.u1 = hi
        # 中线和半宽：分段量，再平滑
        k = 26
        e = np.linspace(lo, hi, k + 1)
        i = np.clip(np.searchsorted(e, u) - 1, 0, k - 1)
        mid, hw, at = [], [], []
        for j in range(k):
            q = v[i == j]
            if len(q) > 2:
                mid.append((q.min() + q.max()) / 2)
                hw.append((q.max() - q.min()) / 2 + .5)
                at.append((e[j] + e[j + 1]) / 2)
        at, mid, hw = np.array(at), np.array(mid), np.array(hw)
        self.poly = np.polyfit(at, mid, min(3, len(at) - 1), w=np.sqrt(hw))
        self.at, self.hw = at, nd.gaussian_filter1d(hw, 1.6, mode="nearest")
        self.lo, self.hi = lo, hi
        self.half = float(self.hw.max())
        self.rank = 0

    def point(self, t, s):
        """(t, s) -> 图上的像素坐标。"""
        u = self.u0 + np.asarray(t, float) * (self.u1 - self.u0)
        uc = np.clip(u, self.lo, self.hi)
        v = np.polyval(self.poly, uc) + np.asarray(s, float) * np.interp(uc, self.at, self.hw)
        return self.c + u[..., None] * self.d + v[..., None] * self.n

    def coords(self, x, y):
        q0, q1 = x - self.c[0], y - self.c[1]
        u, v = q0 * self.d[0] + q1 * self.d[1], q0 * self.n[0] + q1 * self.n[1]
        uc = np.clip(u, self.lo, self.hi)
        return (u - self.u0) / (self.u1 - self.u0), (v - np.polyval(self.poly, uc)) / np.interp(uc, self.at, self.hw)


def find(px, lm):
    """分出一片一片的翅膀。每片都有深色描边围着；眼睛、肚子尖上的反光又小又圆，按形状去掉。"""
    rgb, al = px[..., :3], px[..., 3]
    v = rgb.max(-1)
    l = rgb @ LUM
    cool = (np.maximum(rgb[..., 1], rgb[..., 2]) - rgb[..., 0]) / np.maximum(v, 1e-3)
    blue = (al > .8) & (cool > .45) & (v > .6) & (l > .4)
    if blue.sum() < 900:
        return [], 0.0
    f = float(np.median(l[blue]))
    if lm is not None:
        chest = np.array(lm[0], float)
    else:
        ys, xs = np.nonzero((al > .85) & (v < .10))
        if len(ys) < 200:
            return [], f
        chest = np.array([xs.mean(), ys.mean()])
    best = []
    for k in (.86, .92, .96):           # 描边糊的帧要卡得紧一点才分得开
        fill = nd.binary_opening((al > .8) & (l > f * k) & ((cool > .45) | ((v > .78) & (cool > .04))))
        lab, _ = nd.label(fill)
        out = []
        for i, b in enumerate(nd.find_objects(lab), 1):
            m = lab[b] == i
            if m.sum() < 350:
                continue
            # 白边、环带里几乎不带蓝的像素会漏掉，留下锯齿：补回来（只补亮的，描边不动）
            b = tuple(slice(max(0, z.start - 5), min(n, z.stop + 5)) for z, n in zip(b, al.shape))
            m = lab[b] == i
            m |= nd.binary_closing(m, iterations=4) & (l[b] > f * .84) & (al[b] > .8) & (v[b] > .6)
            m = nd.binary_fill_holes(m)
            w = Wing(b, m, chest)
            if w.area > 1150 or w.long >= 2.1:
                out.append(w)
        if len(out) > len(best):
            best = out
        if len(best) >= 6 or best and max(w.half for w in best) < 27:
            break
    up = None
    if lm is not None:
        up = np.array(lm[2], float) - chest
    if up is None or np.hypot(*up) < 1:
        up = np.array([0.0, -1.0])
    a0 = math.atan2(up[1], up[0])
    for w in best:
        w.turn = (w.angle - a0 + math.pi) % (2 * math.pi) - math.pi         # 从头的方向量起：正 = 她的一侧，负 = 另一侧
        w.side = 1 if w.turn > 0 else 0
    return [w for w in best if abs(w.turn) > .75 or w.area > 1150], f            # 正对头顶方向的小块是侧着看的眼睛


def rank(wings, typical=None):
    """每一侧从头往尾数第几片。数目不够三片时（被挡住了）按同一段动画里的平均角度认。"""
    for s in (0, 1):            # 俯冲时翅膀收到背后，中线上的一片会算错边
        q = [w for w in wings if w.side == s]
        if len(q) == 4 and len(wings) - len(q) == 2:
            max(q, key=lambda w: abs(w.turn)).side = 1 - s
    for s in (0, 1):
        q = sorted((w for w in wings if w.side == s), key=lambda w: abs(w.turn))
        if len(q) >= 3 or not typical or typical.get(s) is None:
            for i, w in enumerate(q):
                w.rank = min(i, 2)
            continue
        ref, start = typical[s], 0
        for i, w in enumerate(q):
            left = len(q) - i - 1
            c = range(start, 3 - left)
            w.rank = min(c, key=lambda r: abs(abs(w.turn) - ref[r]))
            start = w.rank + 1


# 每个花样：小鼓包 (t, s, 半径)、深色块 (t, s, 长, 宽)。左右两边不一样，不对称才像长出来的
BUMPS = [[(.66, .34, 6.6), (.77, -.16, 4.2)], [(.52, -.36, 5.4), (.84, .20, 4.6)], [(.70, -.28, 6.2), (.40, .30, 3.8)],
         [(.58, -.34, 5.6)], [(.74, .30, 6.8), (.62, .02, 3.8), (.36, -.30, 3.6)], [(.80, -.12, 5.0), (.50, .38, 4.4)]]
PATCHES = [[(.30, -.35, .13, .55), (.80, .55, .12, .5)], [(.36, .45, .15, .5), (.70, -.62, .13, .45)], [(.55, .60, .16, .45), (.24, -.2, .10, .6)],
           [(.72, .42, .15, .55), (.34, -.5, .12, .45)], [(.28, .35, .12, .55), (.60, -.66, .15, .45)], [(.64, -.58, .14, .5), (.30, .3, .13, .5)]]


def _noise(seed, x, scale):
    """一维平滑噪声，0..1，只和 x、种子有关。"""
    g = np.random.default_rng(seed).random(64)
    x = np.asarray(x) * scale + 20
    i = np.clip(np.floor(x).astype(int), 0, 62)
    f = np.clip(x - i, 0, 1)
    f = f * f * (3 - 2 * f)
    return g[i] * (1 - f) + g[i + 1] * f


def _veins(var):
    """一片翅膀的脉络：[(点 t,s 数组, 起点宽, 终点宽)]。"""
    r = np.random.default_rng(700 + var)
    ph = r.uniform(0, 6.28)

    def main_s(t):
        return .13 * np.sin(t * 5.2 + ph) * np.minimum(1, t * 4)
    t = np.linspace(.0, .87, 26)
    out = [(np.stack([t, main_s(t)], 1), 2.7, 1.2)]
    sg = 1 if var % 2 else -1
    for i, tb in enumerate((.22, .38, .53, .67)):
        tb += r.uniform(-.03, .03)
        ln, end = r.uniform(.17, .24), sg * r.uniform(.62, .82)
        k = np.linspace(0, 1, 12)
        s = main_s(tb) + (end - main_s(tb)) * k ** .8
        tt = tb + ln * k ** 1.25
        out.append((np.stack([tt, s], 1), 1.9, .9))
        if i % 2 == var % 2:                # 岔枝上再分一根
            j = 5
            out.append((np.stack([tt[j] + .11 * k[:8] * 1.4, s[j] + (main_s(tb + .2) - s[j]) * .30 * k[:8]], 1), 1.2, .8))
        sg = -sg
    return out


VEINS = [_veins(v) for v in range(6)]


def fray(px, wings, amount=1.0):
    """边缘不整齐：几处往里收两三个像素。只收不放，图集裁得紧，往外长会被切掉。外面挨着别的翅膀的地方不动。"""
    al = px[..., 3]
    h, w = al.shape
    dx, dy = np.zeros((h, w), np.float32), np.zeros((h, w), np.float32)
    for g in wings:
        if g.half < 9:
            continue
        pad = 16
        y0, y1, x0, x1 = max(0, g.box[0].start - pad), min(h, g.box[0].stop + pad), max(0, g.box[1].start - pad), min(w, g.box[1].stop + pad)
        m = np.zeros((y1 - y0, x1 - x0), bool)
        m[g.box[0].start - y0:g.box[0].stop - y0, g.box[1].start - x0:g.box[1].stop - x0] = g.mask
        out, inn = nd.distance_transform_edt(~m), nd.distance_transform_edt(m)
        sd = nd.gaussian_filter(out - inn, 3.0)
        gy, gx = np.gradient(sd)
        n = np.hypot(gx, gy) + 1e-4
        gx, gy = gx / n, gy / n
        yy, xx = np.mgrid[y0:y1, x0:x1].astype(np.float32)
        t, s = g.coords(xx, yy)
        var = g.side * 3 + g.rank
        a = np.where(s > 0, _noise(40 + var, t, 5.5), _noise(60 + var, t, 5.5))
        a = nd.gaussian_filter(_step(.35, 1.0, a) * _step(.12, .3, t), 2.0) * 3.0 * amount
        far = cv2.remap(al, xx + (gx * 9).astype(np.float32), yy + (gy * 9).astype(np.float32), cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT)
        a = a * nd.gaussian_filter((1 - far) ** 2, 3) * np.exp(-((sd - 3) / 7.0) ** 2) * (out < 12)
        dx[y0:y1, x0:x1] += (gx * a).astype(np.float32)
        dy[y0:y1, x0:x1] += (gy * a).astype(np.float32)
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    q = px.copy()
    q[..., :3] *= q[..., 3:]
    q = cv2.remap(q, xx + dx, yy + dy, cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT)
    q[..., :3] /= np.maximum(q[..., 3:], 1e-4)
    hit = np.hypot(dx, dy)[..., None] > .02
    return np.where(hit, q, px).astype(np.float32)


def detail(px, q, wings, f, ramp, k=1.0):
    """px = 原图（收过边的），q = 换过色的，直接在 q 上画。f = 翅膀底色的亮度，k = 力度。"""
    SS = 3
    H, W = px.shape[:2]
    for g in wings:
        # 框放大一圈，把描边也包进来
        by, bx = (slice(max(0, b.start - 5), min(n, b.stop + 5)) for b, n in zip(g.box, (H, W)))
        mask = np.zeros((by.stop - by.start, bx.stop - bx.start), bool)
        mask[g.box[0].start - by.start:g.box[0].stop - by.start, g.box[1].start - bx.start:g.box[1].stop - bx.start] = g.mask
        h, w = mask.shape
        yy, xx = np.mgrid[by.start:by.stop, bx.start:bx.stop].astype(np.float64)
        t, s = g.coords(xx, yy)
        var = g.side * 3 + g.rank
        inside = cv2.GaussianBlur(nd.binary_erosion(nd.binary_fill_holes(mask)).astype(np.float32), (0, 0), .8)
        c = q[by, bx, :3].astype(np.float64)
        src, al = px[by, bx, :3] @ LUM, px[by, bx, 3]
        # 翅膀和描边交界的一圈：按亮度从描边过渡到底色（原来白边和描边混在一起的几个像素会剩下浅蓝的点）
        v = px[by, bx, :3].max(-1)
        cool = (px[by, bx, :3][..., 1:].max(-1) - px[by, bx, 0]) / np.maximum(v, 1e-3)
        ring = nd.binary_dilation(mask, iterations=2) & ~mask & (al > .6) & ((cool > .15) | (v > .6))
        ring |= nd.binary_dilation(mask, iterations=2) & (al > .6) & (v > .45) & (c[..., 2] > c[..., 0] * .82)            # 换色时漏掉的
        a = cv2.GaussianBlur(ring.astype(np.float32), (0, 0), .5)[..., None] * ring[..., None]
        c = c * (1 - a) + ramp(np.minimum(src, f), al) * a
        thin = min(1.0, max(0.0, (g.half - 5) / 8))            # 只露出一条边的翅膀：画淡一点

        # 浅色环带、内侧亮边：压向底色，深浅断断续续
        hi = _step(f * 1.03, f * 1.12, src)
        keep = .22 + .38 * _step(.25, .85, _noise(20 + var, s * .8 + t * .8, 2.2))
        c += (ramp(f + (src - f) * keep, al) - ramp(src, al)) * (hi * inside)[..., None]

        def over(m, col, a):
            nonlocal c
            m = (m * inside * a * k)[..., None]
            c = c * (1 - m) + col * m

        # 底色不匀：几块平涂的深色，边是硬的
        m = np.zeros((h, w))
        for pt, ps, lt, ls in PATCHES[var]:
            r = np.hypot((t - pt) / lt, (s - ps) / ls) + .22 * (_noise(80 + var, np.arctan2(s - ps, (t - pt) * 4) / 6.283, 7.0) - .5)
            m = np.maximum(m, 1 - _step(.90, 1.04, r))
        m = np.maximum(m, (1 - _step(.10, .17, t + .05 * np.sin(s * 5 + var))) * .8)          # 翅根深一点
        over(m, PATCH, .60)

        # 脉络：三倍大画再缩小
        cv = np.zeros((h * SS, w * SS), np.uint8)
        for pts, w0, w1 in VEINS[var][: None if g.half > 9 else 1]:
            xy = (g.point(pts[:, 0], pts[:, 1]) - [bx.start, by.start] + .5) * SS
            for i in range(len(xy) - 1):
                wd = (w0 + (w1 - w0) * i / (len(xy) - 1)) * SS * min(1.0, .45 + g.half / 30)
                cv2.line(cv, tuple(int(round(z * 8)) for z in xy[i]), tuple(int(round(z * 8)) for z in xy[i + 1]), 255, max(1, int(round(wd))), cv2.LINE_AA, 3)
        over(cv2.resize(cv, (w, h), interpolation=cv2.INTER_AREA) / 255.0, VEIN, .72 * (.5 + .5 * thin))

        # 小鼓包：浅色平涂、珊瑚红描边、一个深斑点
        if g.half > 10:
            for j, (pt, ps, rad) in enumerate(BUMPS[var]):
                (cx, cy), = g.point(np.array([pt]), np.array([ps]))
                rad *= min(1.0, g.half / 17)
                ang = math.atan2(g.d[1], g.d[0]) + j
                ex, ey = xx - cx, yy - cy
                ea, eb = ex * math.cos(ang) + ey * math.sin(ang), -ex * math.sin(ang) + ey * math.cos(ang)
                r = np.hypot(ea / 1.12, eb / .92)
                over(1 - _step(rad - .5, rad + .5, r), BUMP, 1.0)
                low = .5 + .5 * (ex * .5 + ey * .87) / np.maximum(np.hypot(ex, ey), 1e-3)        # 描边下重上轻，看着是鼓的
                over((1 - _step(.4 + .7 * low, 1.1 + .8 * low, np.abs(r - rad))) * (.45 + .55 * low), VEIN, .95)
                if rad > 5:
                    over(1 - _step(.8, 1.6, np.hypot((ea - rad * .3) * .8, (eb + rad * .25) * 1.3)), PATCH, .9)

        # 描边粗细不匀，往里吃一点
        far = nd.binary_dilation(mask, iterations=4) & ~nd.binary_dilation(mask, iterations=1)
        z = q[by, bx, :3][far & (al > .8) & (src < f * .8) & (src > .12) & (cool > .3)]
        if len(z) > 60 and thin > .3:
            edge = np.median(z, 0)
            d = nd.distance_transform_edt(np.pad(mask, 1))[1:-1, 1:-1]
            amp = np.where(s > 0, _noise(100 + var, t, 5.0), _noise(120 + var, t, 5.0))
            amp = 2.0 * nd.gaussian_filter(_step(.30, 1.0, amp), 1.5) * thin
            m = (1 - _step(amp - .3, amp + .7, d)) * _step(.2, .8, amp) * (mask | ring)
            a = (m * .85 * k)[..., None]
            c = c * (1 - a) + edge * a
        q[by, bx, :3] = np.clip(c, 0, 1)