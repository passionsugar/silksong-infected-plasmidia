"""从前作导出 tk2d 合集里的精灵，转正后每帧一张图。
用法: python -I hk1_tk2d.py <hollow_knight_Data> <sharedassets 文件> <图集.png> <输出目录> <精灵名正则> [list]
图集用 export_hk1.py 先导出来。list = 只列名字和位置，不出图。
"""
import json
import os
import re
import struct
import sys

sys.stdout.reconfigure(encoding="utf-8")
import UnityPy  # noqa: E402
from PIL import Image  # noqa: E402

Image.MAX_IMAGE_PIXELS = None


def sprites(raw):
    """在合集的原始字节里找精灵定义：名字，后面跟包围盒、像素大小、四个顶点、法线、切线、uv。"""
    out = []
    for m in re.finditer(rb"[A-Za-z][ -~]{2,60}", raw):
        for cut in (0, 1, 2, 3):                    # 长度字段的低位字节可能刚好是可见字符
            s, n = m.start() + cut, m.end() - m.start() - cut
            if s >= 4 and 0 < struct.unpack_from("<i", raw, s - 4)[0] <= n:
                n = struct.unpack_from("<i", raw, s - 4)[0]
                break
        else:
            continue
        p = s + n
        p += -p % 4

        def arr(k):
            nonlocal p
            c = struct.unpack_from("<i", raw, p)[0]
            p += 4
            if not 0 <= c < 60:
                raise ValueError(c)
            v = [struct.unpack_from("<%df" % k, raw, p + i * 4 * k) for i in range(c)]
            p += c * 4 * k
            return v
        try:
            b, _ = arr(3), arr(3)
            p += 8
            pos, _, _, uv = arr(3), arr(3), arr(4), arr(2)
            if len(b) == 2 and len(pos) == 4 and len(uv) == 4 and all(-.01 <= c <= 1.01 for q in uv for c in q):
                out.append((raw[s:s + n].decode("latin1"), pos, uv))
        except (ValueError, struct.error):
            pass
    return out


def main():
    data, name, png, out, pat = sys.argv[1:6]
    only = len(sys.argv) > 6
    pat = re.compile(pat)
    env = UnityPy.load(os.path.join(data, name))
    im = None if only else Image.open(png).convert("RGBA")
    os.makedirs(out, exist_ok=True)
    meta = {}
    for o in env.objects:
        if o.type.name != "MonoBehaviour":
            continue
        raw = o.get_raw_data()
        if len(raw) < 1500:
            continue
        sp = sprites(raw)
        hit = [q for q in sp if pat.search(q[0])]
        if not hit:
            continue
        print("collection", o.path_id, len(raw), "sprites", len(sp), "matching", len(hit))
        if only:
            stems = {}
            for q in sp:
                stems.setdefault(re.sub(r"[ _]?\d+$", "", q[0]), []).append(q[0])
            print("  ", "; ".join(f"{k} x{len(v)}" for k, v in sorted(stems.items())))
            continue
        w, h = im.size
        for n, pos, uv in hit:
            # p0=左下 p1=右下 p2=左上 p3=右上
            ew, eh = abs(pos[1][0] - pos[0][0]), abs(pos[2][1] - pos[0][1])
            us, vs = [q[0] * w for q in uv], [(1 - q[1]) * h for q in uv]
            box = tuple(round(v) for v in (min(us), min(vs), max(us), max(vs)))
            q = im.crop(box)
            if abs(uv[1][0] - uv[0][0]) < abs(uv[1][1] - uv[0][1]):          # 图集里是转置着放的
                q = q.transpose(Image.TRANSPOSE)
                if uv[1][1] > uv[0][1]:
                    q = q.transpose(Image.FLIP_LEFT_RIGHT)
                if uv[2][0] > uv[0][0]:
                    q = q.transpose(Image.FLIP_TOP_BOTTOM)
            else:
                if uv[1][0] < uv[0][0]:
                    q = q.transpose(Image.FLIP_LEFT_RIGHT)
                if uv[2][1] < uv[0][1]:
                    q = q.transpose(Image.FLIP_TOP_BOTTOM)
            f = re.sub(r"[^\w-]+", "_", n) + ".png"
            q.save(os.path.join(out, f))
            meta[n] = {"file": f, "size": [ew, eh], "min": [min(p[0] for p in pos), min(p[1] for p in pos)], "px": q.size}
            print("  ", n, q.size, "units %.2f x %.2f" % (ew, eh), "min", ["%.2f" % v for v in meta[n]["min"]])
    json.dump(meta, open(os.path.join(out, "sprites.json"), "w"), indent=0)


main()
