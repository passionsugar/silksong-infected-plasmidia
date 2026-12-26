"""在前作（空洞骑士）的数据文件里按原始字节找名字（感染、橙色相关），快速定位素材在哪个文件。

用法: python -I hk1_names.py <hollow_knight_Data> <输出 json> <并行数>
"""
import json
import mmap
import os
import re
import sys
from collections import Counter
from concurrent.futures import ProcessPoolExecutor

PAT = re.compile(rb"[\x20-\x7e]{0,48}(?:[Ii]nfect|INFECT|[Oo]range|ORANGE|[Pp]ustule|Broken Vessel|Lost Kin)[\x20-\x7e]{0,48}")


def scan(path):
    c = Counter()
    if os.path.getsize(path) == 0:
        return path, c
    with open(path, "rb") as f, mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ) as m:
        for x in PAT.finditer(m):
            c[x.group().decode("latin1").strip()] += 1
    return path, c


def main():
    root, dst, n = sys.argv[1], sys.argv[2], int(sys.argv[3])
    files = [os.path.join(root, f) for f in os.listdir(root)
             if re.fullmatch(r"(level\d+|sharedassets\d+\.assets|resources\.assets|globalgamemanagers\.assets)", f)]
    res = {}
    with ProcessPoolExecutor(n) as ex:
        for p, c in ex.map(scan, files, chunksize=4):
            if c:
                res[os.path.basename(p)] = dict(c.most_common())
    json.dump(res, open(dst, "w", encoding="utf-8"), indent=0, ensure_ascii=False)
    tot = Counter()
    for c in res.values():
        for k in c:
            tot[k] += 1
    print(len(files), "files,", len(res), "with hits")
    for k, v in tot.most_common(150):
        print(v, k)


if __name__ == "__main__":
    main()
