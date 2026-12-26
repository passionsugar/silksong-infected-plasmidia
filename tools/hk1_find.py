"""前作数据里按字节找名字（正则由参数给），外加场景列表。用法: python -I hk1_find.py <hollow_knight_Data> <输出 json> <并行数> <正则>"""
import json, mmap, os, re, sys
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
PAT = re.compile((r"[\x20-\x7e]{0,40}(?:" + sys.argv[4] + r")[\x20-\x7e]{0,40}").encode()) if len(sys.argv) > 4 else None
def scan(a):
    path, pat = a; c = Counter()
    if os.path.getsize(path):
        with open(path, "rb") as f, mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ) as m:
            for x in re.compile(pat).finditer(m): c[x.group().decode("latin1").strip()] += 1
    return path, c
if __name__ == "__main__":
    root, dst, n = sys.argv[1], sys.argv[2], int(sys.argv[3])
    fs = [os.path.join(root, f) for f in os.listdir(root) if re.fullmatch(r"(level\d+|sharedassets\d+\.assets|resources\.assets|globalgamemanagers\.assets)", f)]
    res = {}
    with ProcessPoolExecutor(n) as ex:
        for p, c in ex.map(scan, [(f, PAT.pattern) for f in fs], chunksize=4):
            if c: res[os.path.basename(p)] = dict(c.most_common())
    b = open(os.path.join(root, "globalgamemanagers"), "rb").read()
    scenes = [x.decode() for x in re.findall(rb"Assets/[\x20-\x7e]+?\.unity", b)]
    json.dump({"files": res, "scenes": scenes}, open(dst, "w", encoding="utf-8"), indent=0)
    print(len(fs), "files", len(res), "hits", len(scenes), "scenes")
