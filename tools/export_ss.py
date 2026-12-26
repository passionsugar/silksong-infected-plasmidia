"""导出丝之歌里 Plasmidia 用到的贴图。
用法: python -I export_ss.py tk2d  <包> <输出目录> <合集名,...>     tk2d 合集的整张图集 + 精灵/动画清单
      python -I export_ss.py tex   <包> <输出目录> [名字正则]        包里的 Texture2D / Sprite
"""
import json
import os
import re
import sys

sys.stdout.reconfigure(encoding="utf-8")
import UnityPy

UnityPy.config.FALLBACK_UNITY_VERSION = "6000.0.61f1"


def save(img, path, prev=1500):
    img.save(path + ".png", compress_level=1)
    p = img.convert("RGBA")
    p.thumbnail((prev, prev))
    from PIL import Image
    bg = Image.new("RGBA", p.size, (24, 26, 34, 255))
    bg.alpha_composite(p)
    bg.convert("RGB").save(path + ".prev.jpg", quality=86)


def tk2d(bundle, out, names):
    env = UnityPy.load(bundle)
    gos = {}
    for o in env.objects:
        if o.type.name == "GameObject":
            t = o.read_typetree()
            if t["m_Name"] in names:
                gos[o.path_id] = (t, o.assets_file)
    for pid, (t, sf) in gos.items():
        for c in t["m_Component"]:
            co = sf.objects.get(c["component"]["m_PathID"])
            if co is None or co.type.name != "MonoBehaviour":
                continue
            d = co.read_typetree()
            if "spriteDefinitions" in d:
                info = {"name": t["m_Name"], "fields": [k for k in d], "materials": [], "sprites": []}
                for i, m in enumerate(d["materials"]):
                    mo = sf.objects.get(m["m_PathID"]) if m["m_FileID"] == 0 else None
                    if mo is None:
                        info["materials"].append(m)
                        continue
                    mt = mo.read_typetree()
                    tx = dict(mt["m_SavedProperties"]["m_TexEnvs"]).get("_MainTex", {}).get("m_Texture")
                    ext = None
                    to = None
                    if tx and tx["m_PathID"]:
                        if tx["m_FileID"] == 0:
                            to = sf.objects.get(tx["m_PathID"])
                        else:
                            ext = sf.externals[tx["m_FileID"] - 1].path
                    e = {"mat": mt["m_Name"], "tex": tx, "ext": ext}
                    if to is not None:
                        tt = to.read()
                        e.update(texname=tt.m_Name, w=tt.m_Width, h=tt.m_Height, fmt=str(tt.m_TextureFormat), readable=tt.m_IsReadable)
                        save(tt.image, os.path.join(out, f"{t['m_Name']}_{i}"))
                    info["materials"].append(e)
                for i, s in enumerate(d["spriteDefinitions"]):
                    uv = s["uvs"]
                    xs, ys = [u["x"] for u in uv], [u["y"] for u in uv]
                    info["sprites"].append([i, s["name"], s.get("materialId"), round(min(xs), 5), round(min(ys), 5), round(max(xs), 5), round(max(ys), 5), s.get("flipped")])
                json.dump(info, open(os.path.join(out, t["m_Name"] + ".json"), "w", encoding="utf-8"), ensure_ascii=False, indent=0)
                print(t["m_Name"], "sprites", len(info["sprites"]))
                for e in info["materials"]:
                    print("  ", e)


def tex(bundle, out, pat):
    env = UnityPy.load(bundle)
    names = []
    for o in env.objects:
        if o.type.name == "Texture2D":
            t = o.read()
            print("tex", t.m_Name, t.m_Width, t.m_Height, t.m_TextureFormat)
            if re.search(pat, t.m_Name):
                save(t.image, os.path.join(out, re.sub(r'[^\w.-]+', '_', t.m_Name)))
        elif o.type.name == "Sprite":
            names.append(o.peek_name() or "?")
    print("sprites", len(names), sorted(names))


if sys.argv[1] == "tk2d":
    tk2d(sys.argv[2], sys.argv[3], set(sys.argv[4].split(",")))
else:
    tex(sys.argv[2], sys.argv[3], sys.argv[4] if len(sys.argv) > 4 else ".")
