"""列出 Boss Scene 下所有组件引用的包外预制体（名字、来源包、谁引用），以及包里名字带 infect/orange 的资源。
用法: python -I list_refs.py <aa 目录> <cabs.json> <场景包> <根物体名>
"""
import json
import os
import re
import sys
from collections import defaultdict

sys.stdout.reconfigure(encoding="utf-8")
import UnityPy

UnityPy.config.FALLBACK_UNITY_VERSION = "6000.0.61f1"
AA, IDX, BUNDLE, ROOT = sys.argv[1:5]
idx = json.load(open(IDX, encoding="utf-8"))
envs = {}


def file_of(cab):
    cab = cab.lower()
    rel = idx.get(cab)
    if rel is None:
        return None, None
    if rel not in envs:
        envs[rel] = {}
        for o in UnityPy.load(os.path.join(AA, rel)).objects:
            envs[rel].setdefault(o.assets_file.name.lower(), o.assets_file)
    return envs[rel].get(cab), rel


def walk(d, path=""):
    if isinstance(d, dict):
        if set(d) == {"m_FileID", "m_PathID"}:
            if d["m_FileID"] > 0 and d["m_PathID"]:
                yield path, d["m_FileID"], d["m_PathID"]
        else:
            for k, v in d.items():
                yield from walk(v, path + "." + k)
    elif isinstance(d, list):
        for v in d:
            yield from walk(v, path)


def main():
    env = UnityPy.load(os.path.join(AA, BUNDLE))
    sfs = {}
    for o in env.objects:
        sfs.setdefault(id(o.assets_file), o.assets_file)
    refs = defaultdict(set)
    for sf in sfs.values():
        go, tr = {}, {}
        for pid, o in sf.objects.items():
            if o.type.name == "GameObject":
                go[pid] = o.read_typetree()
            elif o.type.name in ("Transform", "RectTransform"):
                tr[pid] = o.read_typetree()
        kids = defaultdict(list)
        for pid, t in tr.items():
            kids[t["m_Father"]["m_PathID"]].append(pid)
        todo = [p for p, t in tr.items() if go.get(t["m_GameObject"]["m_PathID"], {}).get("m_Name") == ROOT and t["m_Father"]["m_PathID"] == 0]
        while todo:
            t = todo.pop()
            todo += kids[t]
            g = go[tr[t]["m_GameObject"]["m_PathID"]]
            for c in g["m_Component"]:
                o = sf.objects.get(c["component"]["m_PathID"])
                if o is None or o.type.name != "MonoBehaviour":
                    continue
                for path, fid, pid in walk(o.read_typetree()):
                    if path.endswith("m_Script"):
                        continue
                    refs[(sf.externals[fid - 1].path.split("/")[-1], pid)].add(g["m_Name"])
    out = defaultdict(set)
    for (cab, pid), who in refs.items():
        f, rel = file_of(cab)
        if f is None or pid not in f.objects:
            continue
        o = f.objects[pid]
        tn = o.type.name
        if tn == "GameObject":
            out[("GO", o.read_typetree()["m_Name"], rel)] |= who
        elif tn == "MonoBehaviour":
            t = o.read_typetree()
            n = t.get("m_Name")
            if not n and "m_GameObject" in t and t["m_GameObject"]["m_PathID"]:
                g = f.objects.get(t["m_GameObject"]["m_PathID"])
                n = "@" + g.read_typetree()["m_Name"] if g else "?"
            if "Cue" not in str(n):
                out[("MB", n, rel)] |= who
                if n and "Effect" in n:
                    for p, fid, pid2 in walk(t):
                        if p.endswith("m_Script"):
                            continue
                        f2, rel2 = file_of(f.externals[fid - 1].path.split("/")[-1])
                        o2 = f2.objects.get(pid2) if f2 else None
                        if o2 is not None and o2.type.name == "GameObject":
                            out[("  via " + n, o2.read_typetree()["m_Name"], rel2)].add(p)
    for k, who in sorted(out.items()):
        if k[0] == "GO" or k[0].startswith("  via") or "ffect" in str(k[1]):
            print(k[0], "|", k[1], "|", k[2], "|", sorted(who)[:4], len(who))


main()
