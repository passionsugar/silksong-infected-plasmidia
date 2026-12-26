"""把画好的 .npy 压成 BC7，写成插件读的贴图包（gzip：头 + 原始块数据，行序和 Unity 一样自下而上）。
用法: python -I pack.py <work> <输出目录>
文件头：b"IPTX" + int32 宽 + int32 高 + int32 数据长度
"""
import gzip
import os
import struct
import sys
from concurrent.futures import ProcessPoolExecutor

import numpy as np

W, OUT = sys.argv[1], sys.argv[2]
NAMES = sys.argv[3].split(",") if len(sys.argv) > 3 else ["body", "angel", "dive"]
STRIP = 256


def enc(args):
    import etcpak
    name, y0, y1 = args
    a = np.load(os.path.join(W, name + "_infected.npy"), mmap_mode="r")
    h, w = a.shape[:2]
    # 第 y0..y1 行（自下而上数）
    s = np.ascontiguousarray(a[::-1][y0:y1])
    return etcpak.compress_bc7(s.tobytes(), w, y1 - y0)


def main():
    os.makedirs(OUT, exist_ok=True)
    jobs = []
    for n in NAMES:
        h = np.load(os.path.join(W, n + "_infected.npy"), mmap_mode="r").shape[0]
        jobs += [(n, y, min(h, y + STRIP)) for y in range(0, h, STRIP)]
    with ProcessPoolExecutor(6) as ex:
        res = list(ex.map(enc, jobs))
    import texture2ddecoder
    for n in NAMES:
        a = np.load(os.path.join(W, n + "_infected.npy"), mmap_mode="r")
        h, w = a.shape[:2]
        data = b"".join(r for r, j in zip(res, jobs) if j[0] == n)
        assert len(data) == w * h, (len(data), w * h)
        # 解回来核对：颜色顺序、行序、误差
        d = np.frombuffer(texture2ddecoder.decode_bc7(data[: w * 512], w, 512), np.uint8).reshape(512, w, 4)[..., [2, 1, 0, 3]]
        src = a[::-1][:512]
        m = src[..., 3] > 128
        err = np.abs(d.astype(int) - src.astype(int))[m].mean() if m.any() else 0
        p = os.path.join(OUT, n + ".bc7.gz")
        with open(p, "wb") as f, gzip.GzipFile("", "wb", 6, f, 0) as g:
            g.write(b"IPTX" + struct.pack("<iii", w, h, len(data)))
            g.write(data)
        print(n, w, h, "err", round(float(err), 2), "file KB", os.path.getsize(p) // 1024)


if __name__ == "__main__":
    main()
