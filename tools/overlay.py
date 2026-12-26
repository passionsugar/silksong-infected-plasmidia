"""脓包、寄生气球、脓液弹、脓柱、地上脓液的小图集 fx.png 和数据 fx.txt（插件运行时读）。
用法: python -I overlay.py <work> [art]
art = 只重做图片，身体各帧的数据照抄现有的 fx.txt（不读 128 MB 的身体图集，几秒钟）。

脓包不画进身体图集：图集里每一帧都裁得很紧，超出轮廓的部分会被切掉。这里只算出每一帧
胸、腹、头在哪，插件把前作的脓包原图挂在身上跟着走，才能撑破轮廓，发作时也能鼓起来。
素材都是前作原图：Abyss_19 的 large_blob / small_blob，Parasite Balloon，Orange Glob，空洞骑士的
down_slam_blasts（夹着黑丝的脓柱）和 shot_effect（溅开的脓液，hk1_tk2d.py 导出到 work/thk），floor_goop_01~03。
"""
import json
import math
import os
import sys
from concurrent.futures import ThreadPoolExecutor

import cv2
import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import grade  # noqa: E402
import paint as P  # noqa: E402

W = sys.argv[1]
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "textures")      # 写进脚本自己所在的那份仓库
WIDTH = 2048

# 脓柱：从地面鼓起来的几帧、立着的几帧、散掉的一帧。最亮的爆发帧（6、7 号，大黄光）不要
THK = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "work", "thk")
RISE, STAND, FADE = (1, 2, 3, 4, 5), (8, 9, 10, 11, 12), (13,)
PILLAR_K, SPLAT_K = .75, .42            # 存多大：屏幕上只有原来一半大，不用存满

# 在待机帧（19 号，387x417）上摆好的位置：(层, 部位, x, y, 直径, 种类, 自转)。层 b = 身体后面，f = 前面
IDLE = [
    ("b", "h", 560, 60, 96, 0, .5), ("b", "h", 520, 30, 62, 1, -.6), ("b", "h", 604, 118, 50, 3, .2),
    ("b", "t", 520, 232, 80, 0, .9), ("b", "a", 322, 470, 66, 0, 2.4), ("b", "a", 338, 540, 40, 1, .4),
    ("f", "t", 478, 262, 58, 0, .2), ("f", "t", 452, 302, 38, 1, .9), ("f", "t", 506, 300, 30, 3, 0),
    ("f", "a", 352, 496, 44, 1, -.5), ("f", "a", 372, 548, 22, 4, 0),
    ("f", "h", 516, 96, 34, 3, .4), ("f", "h", 500, 132, 20, 5, 0), ("f", "h", 300, 186, 18, 4, .8), ("f", "t", 284, 318, 24, 5, .3),
]
FW, FH = 387, 417
K = 1024 / FH * .94


def idle_px(x, y):
    return (x * 1.28 - 512) / K + FW / 2, (y * 1.28 - 512) / K + FH / 2


def axes(lm):
    """每个部位的原点和方向：头朝上，胸、腹朝下（和待机帧一致）。"""
    (tx, ty), (ax, ay), (hx, hy) = lm
    d = math.hypot(ax - tx, ay - ty) or 1
    down = ((ax - tx) / d, (ay - ty) / d)
    d = math.hypot(hx - tx, hy - ty) or 1
    up = ((hx - tx) / d, (hy - ty) / d)
    return {"t": ((tx, ty), down), "a": ((ax, ay), down), "h": ((hx, hy), (-up[0], -up[1]))}


def frames():
    a = np.load(os.path.join(P.S, "body.npy"))
    info = json.load(open(os.path.join(W, "prev", "BlueAngelCln.json"), encoding="utf-8"))
    hg, wd = a.shape[:2]

    def one(s):
        i, n, _, x0, y0, x1, y1, fl = s
        if "bubble_shield" in n or "projectile" in n:
            return None
        px = a[round((1 - y1) * hg):round((1 - y0) * hg), round(x0 * wd):round(x1 * wd)].astype(np.float32) / 255
        if fl:
            px = P.upright(px)
        lm = P.FIX[i] if i in P.FIX else P.landmarks(px)
        return (i, n, px, lm) if lm else None
    with ThreadPoolExecutor(8) as ex:
        return [r for r in ex.map(one, info["sprites"]) if r]


def balloon():
    """17 帧转正，按帧号排好；返回 [(图, 中心相对枢轴的单位偏移, 单位宽高)] 和动画。"""
    im = np.asarray(Image.open(os.path.join(W, "ref", "Parasite_Balloon.png")).convert("RGBA"))
    j = json.load(open(os.path.join(W, "ref", "balloon.json")))
    h, w = im.shape[:2]
    out = []
    for name, b, _, uv, _pos in j["balloon"]:
        u = np.array(uv)
        ew, eh = b[3], b[4]
        # p0=左下 p1=右下 p2=左上 p3=右上，各自的 uv -> 仿射贴回正的
        tw, th = max(2, round(ew * 64)), max(2, round(eh * 64))
        src = np.float32([[u[k][0] * w, (1 - u[k][1]) * h] for k in (0, 1, 2)])
        dst = np.float32([[0, th], [tw, th], [0, 0]])
        q = im.astype(np.float32) / 255
        q[..., :3] *= q[..., 3:]
        q = cv2.warpAffine(q, cv2.getAffineTransform(src, dst), (tw, th), flags=cv2.INTER_LINEAR)
        q[..., :3] /= np.maximum(q[..., 3:], 1e-4)
        out.append((name, q.clip(0, 1), (b[0], b[1])))
    return out, j["clips"]


# 脓液弹：Orange_Glob.png 里的框（2 倍预览图上量的）。fly = 飞行中晃动，land = 拍在地上，pop = 碎开
GLOB = {"glob_fly": [(353, 598, 476, 695), (353, 705, 476, 808), (138, 575, 264, 682), (200, 769, 305, 895)],
        "glob_land": [(275, 430, 406, 502), (340, 512, 471, 584), (199, 697, 342, 757)],
        "glob_pop": [(317, 820, 482, 896), (122, 938, 192, 1018)]}


# 抓取演出里前景的她：层, 离胸口 x, y（朝下）, 直径, 种类, 自转
CAST = [("b", 66, -98, 74, 0, .4), ("b", 100, -70, 40, 3, .2), ("b", 40, -6, 60, 0, .9), ("b", -40, 112, 50, 0, 2.2),
        ("f", 26, 2, 42, 0, .2), ("f", 8, 30, 28, 1, .9), ("f", 46, 28, 22, 3, 0), ("f", -24, 122, 32, 1, -.5), ("f", 52, -66, 26, 3, .4), ("f", -58, -58, 14, 4, .8)]
CAST_CHEST = {0: (276, 206), 1: (267, 206), 2: (265, 206), 3: (260, 206), 4: (254, 206)}


class Atlas:
    def __init__(self):
        self.pics = []
        self.x = self.y = 2
        self.row = 0

    def add(self, name, px, ppu, pivot=(.5, .5)):
        h, w = px.shape[:2]
        if self.x + w + 2 > WIDTH:
            self.x, self.y, self.row = 2, self.y + self.row + 3, 0
        self.pics.append((name, px, self.x, self.y, pivot, ppu))
        self.x += w + 3
        self.row = max(self.row, h)

    def bake(self):
        """高度按用到的行数取整。返回 (整张图, rect 行)。"""
        high = -(-(self.y + self.row + 2) // 64) * 64
        a = np.zeros((high, WIDTH, 4), np.float32)
        lines = []
        for name, px, x, y, pivot, ppu in self.pics:
            h, w = px.shape[:2]
            a[y:y + h, x:x + w] = px
            lines.append(f"rect {name} {x} {high - y - h} {w} {h} {pivot[0]:.4f} {pivot[1]:.4f} {ppu:.3f}")
        return a, lines


def bleed(px):
    """透明处填上邻近的颜色，缩小采样时边上不发黑。"""
    a = px[..., 3:]
    c = px[..., :3] * a
    k, m = c.copy(), a.copy()
    for s in (1, 2, 4):
        k, m = k + cv2.GaussianBlur(c, (0, 0), s) * .05, m + cv2.GaussianBlur(a, (0, 0), s)[..., None] * .05
    px = px.copy()
    px[..., :3] = np.where(a > .02, px[..., :3], np.clip(k / np.maximum(m, 1e-5), 0, 1))
    return px


def tone(px):
    q = px.astype(np.float32).copy()
    q[..., :3] = grade.solid(q[..., :3])
    return bleed(np.clip(q, 0, 1).astype(np.float32))


def shrink(px, k):
    q = px.copy()
    q[..., :3] *= q[..., 3:]
    q = cv2.resize(q, None, fx=k, fy=k, interpolation=cv2.INTER_AREA)
    q[..., :3] /= np.maximum(q[..., 3:], 1e-4)
    return q.clip(0, 1)


def load(path):
    return np.asarray(Image.open(path).convert("RGBA")).astype(np.float32) / 255


def goo(at):
    """脓柱、溅花、地上的脓液。枢轴都在底边（脓柱按原来的枢轴，三种高度的帧能对上）。"""
    meta = json.load(open(os.path.join(THK, "sprites.json")))
    clips = []
    for clip, fps, ids in (("goo_rise", 12, RISE), ("goo_stand", 12, STAND), ("goo_fade", 8, FADE)):
        for i in ids:
            m = meta[f"down_slam_blasts{i:04d}"]
            q = shrink(load(os.path.join(THK, m["file"])), PILLAR_K)
            rgb = q[..., :3]
            lum = rgb.max(-1, keepdims=True)
            # 柱子外面那圈半透明的橙雾是光，不是脓：压掉大半；黑丝和脓流（不透明的）不动
            soft = np.clip((q[..., 3:] - .35) / .45, 0, 1) * .75 + .25
            q[..., 3:] *= np.where(lum > .25, soft, 1)
            at.add(f"{clip}{i}", tone(q), 64 * PILLAR_K, (-m["min"][0] / m["size"][0], -m["min"][1] / m["size"][1]))
        clips.append(f"clip {clip} {fps} " + " ".join(f"{clip}{i}" for i in ids))
    for i in range(4):          # 原图朝右溅，转成朝上
        q = np.rot90(shrink(load(os.path.join(THK, f"shot_effect{i:04d}.png")), SPLAT_K)).copy()
        at.add(f"splat{i}", tone(q), 64 * SPLAT_K, (.5, 0))
    clips.append("clip splat 16 splat0 splat1 splat2 splat3")
    for i in range(3):
        at.add(f"goop{i}", tone(load(os.path.join(W, "src", "hk1", f"h40__sp_floor_goop_0{i + 1}.png"))), 64, (.5, 0))
    return clips


def main():
    os.makedirs(OUT, exist_ok=True)
    at = Atlas()
    for k, b in enumerate(P.BLOBS):          # 已经按调色补偿过
        at.add(f"blob{k}", bleed(b.astype(np.float32)), max(b.shape[:2]))       # 长边 = 1 单位，大小由插件定
    bal, clips = balloon()
    for i, (name, q, c) in enumerate(bal):
        h, w = q.shape[:2]
        at.add(f"balloon{i}", tone(q), 64, (.5 - c[0] * 64 / w, .5 - c[1] * 64 / h))
    g = np.asarray(Image.open(os.path.join(W, "ref", "Orange_Glob.png")).convert("RGBA")).astype(np.float32) / 255
    glob_lines = []
    for n, bs in GLOB.items():
        for i, (x0, y0, x1, y1) in enumerate(bs):
            at.add(f"{n}{i}", tone(g[y0 // 2:(y1 + 1) // 2, x0 // 2:(x1 + 1) // 2]), 64, (.5, 0 if n == "glob_land" else .5))
        glob_lines.append(f"clip {n} 12 " + " ".join(f"{n}{i}" for i in range(len(bs))))
    glob_lines += goo(at)
    pic, lines = at.bake()
    lines += [f"clip balloon_{n} {fps:g} " + " ".join(f"balloon{i}" for i in fr) for n, fr, fps, _, _ in clips] + glob_lines

    def save():
        Image.fromarray((pic * 255 + .5).clip(0, 255).astype(np.uint8)).save(os.path.join(OUT, "fx.png"), optimize=True)
        open(os.path.join(OUT, "fx.txt"), "w", encoding="ascii", newline="\n").write("\n".join(lines) + "\n")
        print("fx.png", pic.shape[1], "x", pic.shape[0], os.path.getsize(os.path.join(OUT, "fx.png")), "bytes,", len(at.pics), "pictures")

    if "art" in sys.argv:
        lines += [q for q in open(os.path.join(OUT, "fx.txt"), encoding="ascii").read().splitlines() if q.split(" ")[0] in ("still", "stillblob", "blob", "frame")]
        save()
        return
    sp = json.load(open(os.path.join(W, "ref", "angel_sprites.json")))
    for k, (x, y) in CAST_CHEST.items():
        q = sp[f"BA_lense_grab_cast000{k}"]
        lines.append(f"still BA_lense_grab_cast000{k} {q['rect'][0] + x:.1f} {q['rect'][1] + q['rect'][3] - y:.1f}")
    lines += [f"stillblob {la} {x} {y} {sz} {kd} {ro}" for la, x, y, sz, kd, ro in CAST]
    fr = frames()
    base = axes(next(f[3] for f in fr if f[0] == 19))
    blobs = []
    for layer, part, x, y, size, kind, rot in IDLE:
        px, py = idle_px(x, y)
        (ox, oy), (dx, dy) = base[part]
        t = (px - ox) * dx + (py - oy) * dy          # 沿轴（朝下）
        s = (px - ox) * -dy + (py - oy) * dx         # 侧向
        blobs.append((layer, part, t, s, size, kind, rot - math.atan2(dy, dx) + math.pi / 2))
        lines.append(f"blob {layer} {part} {t:.1f} {s:.1f} {size} {kind} {blobs[-1][6]:.3f}")
    for i, n, px, lm in fr:
        h, w = px.shape[:2]
        ax = axes(lm)
        v = [w, h] + [c for p in "tah" for c in (*ax[p][0], math.atan2(ax[p][1][1], ax[p][1][0]))]
        lines.append(f"frame {i} " + " ".join(f"{q:.3f}" for q in v))
    save()
    print("frames with pustules", len(fr))

    # 预览：重画过的身体 + 脓包，全部帧拼一张
    body = np.load(os.path.join(W, "body_infected.npy"))
    info = {s[0]: s for s in json.load(open(os.path.join(W, "prev", "BlueAngelCln.json"), encoding="utf-8"))["sprites"]}
    hg, wd = body.shape[:2]
    cell, cols, pad = 236, 10, 70

    def shot(f):
        i, n, px, lm = f
        _, _, _, x0, y0, x1, y1, fl = info[i]
        q = body[round((1 - y1) * hg):round((1 - y0) * hg), round(x0 * wd):round(x1 * wd)].astype(np.float32) / 255
        q = np.pad(P.upright(q) if fl else q, ((pad, pad), (pad, pad), (0, 0)))
        back = np.zeros_like(q)
        ax = axes(lm)
        for want, dst in (("b", back), ("f", q)):
            for layer, part, t, s, size, kind, rot in blobs:
                if layer == want:
                    (ox, oy), (dx, dy) = ax[part]
                    P.paste_blob(dst, kind, ox + dx * t - dy * s + pad, oy + dy * t + dx * s + pad, size, rot + math.atan2(dy, dx) - math.pi / 2)
        a1, a0 = q[..., 3:], back[..., 3:]
        ra = a1 + a0 * (1 - a1)
        rgb = (q[..., :3] * a1 + back[..., :3] * a0 * (1 - a1)) / np.maximum(ra, 1e-4)
        rgb = grade.forward(rgb) * ra + np.array([.30, .33, .40]) * (1 - ra)       # 过一遍战斗调色 = 屏幕上的样子
        im = Image.fromarray((rgb.clip(0, 1) * 255).astype(np.uint8))
        if i == 19:
            im.save(os.path.join(W, "overlay_idle.png"))
        im.thumbnail((cell - 4, cell - 4), Image.LANCZOS)
        return i, im
    with ThreadPoolExecutor(8) as ex:
        shots = list(ex.map(shot, fr))
    sheet = Image.new("RGB", (cols * cell, math.ceil(len(shots) / cols) * cell), (76, 84, 102))
    for k, (i, im) in enumerate(shots):
        sheet.paste(im, ((k % cols) * cell + 2, (k // cols) * cell + 2))
    sh = np.asarray(sheet).copy()
    for k, (i, _) in enumerate(shots):
        cv2.putText(sh, str(i), ((k % cols) * cell + 4, (k // cols) * cell + 20), cv2.FONT_HERSHEY_SIMPLEX, .6, (255, 255, 255), 1, cv2.LINE_AA)
    Image.fromarray(sh).save(os.path.join(W, "overlay_prev.jpg"), quality=88)


main()
