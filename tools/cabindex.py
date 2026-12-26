"""建 CAB 名 -> AssetBundle 文件 的索引（只读包头，不解压内容）。

用法: python -I cabindex.py <aa 目录> <输出 json>
"""
import io
import json
import os
import struct
import sys

import lz4.block


def cabs(path):
    with open(path, "rb") as f:
        def cstr():
            b = bytearray()
            while True:
                c = f.read(1)
                if c in (b"", b"\0"):
                    return b.decode("utf-8", "replace")
                b += c
        if cstr() != "UnityFS":
            return []
        ver = struct.unpack(">I", f.read(4))[0]
        cstr()
        cstr()
        size, csize, usize, flags = struct.unpack(">QIII", f.read(20))
        if ver >= 7:
            f.seek((f.tell() + 15) & ~15)
        if flags & 0x80:
            f.seek(size - csize)
        data = f.read(csize)
    comp = flags & 0x3F
    if comp in (2, 3):
        data = lz4.block.decompress(data, uncompressed_size=usize)
    elif comp == 1:
        import lzma
        props, dsize = data[0], struct.unpack("<I", data[1:5])[0]
        lc = props % 9
        rem = props // 9
        data = lzma.LZMADecompressor(lzma.FORMAT_RAW, filters=[
            {"id": lzma.FILTER_LZMA1, "dict_size": dsize, "lc": lc, "lp": rem % 5, "pb": rem // 5}]).decompress(data[5:])
    r = io.BytesIO(data)
    r.read(16)
    n = struct.unpack(">I", r.read(4))[0]
    r.read(n * 10)
    n = struct.unpack(">I", r.read(4))[0]
    out = []
    for _ in range(n):
        r.read(20)
        b = bytearray()
        while True:
            c = r.read(1)
            if c in (b"", b"\0"):
                break
            b += c
        out.append(b.decode())
    return out


def main():
    root, dst = sys.argv[1:3]
    idx, bad = {}, 0
    for d, _, files in os.walk(root):
        for fn in files:
            if not fn.endswith(".bundle"):
                continue
            p = os.path.join(d, fn)
            try:
                for c in cabs(p):
                    if not c.endswith((".resS", ".resource")):
                        idx[c.lower()] = os.path.relpath(p, root)
            except Exception as e:
                bad += 1
                print("bad", p, repr(e))
    json.dump(idx, open(dst, "w", encoding="utf-8"), indent=0)
    print(len(idx), "cabs,", bad, "bad")


main()
