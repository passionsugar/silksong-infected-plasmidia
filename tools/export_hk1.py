"""从前作导出感染相关素材：按物体名找 MeshRenderer（tk2d 图集）和 SpriteRenderer（精灵）、粒子颜色。
用法: python -I export_hk1.py <hollow_knight_Data> <输出目录> <level 文件,...> <物体名正则>
"""
import os
import re
import sys

sys.stdout.reconfigure(encoding="utf-8")
import UnityPy
from PIL import Image


def h(c):
    return "#%02x%02x%02x a%.2f" % tuple([max(0, min(255, round(getattr(c, k) * 255))) for k in "rgb"] + [c.a])


def grad(g):
    st = g.minMaxState
    s = f"mode{st} max={h(g.maxColor)} min={h(g.minColor)}"
    if st in (1, 3, 4) and g.maxGradient is not None:
        gr = g.maxGradient
        ks = []
        for i in range(gr.m_NumColorKeys):
            k = getattr(gr, f"key{i}", None)
            if k is not None:
                ks.append(h(k))
        s += " grad[" + ", ".join(ks) + "]"
    return s


def save(img, path):
    if os.path.exists(path + ".png"):
        return
    img.save(path + ".png", compress_level=1)
    p = img.convert("RGBA")
    p.thumbnail((1500, 1500))
    bg = Image.new("RGBA", p.size, (24, 26, 34, 255))
    bg.alpha_composite(p)
    bg.convert("RGB").save(path + ".prev.jpg", quality=86)


def main():
    data, out, levels, pat = sys.argv[1:5]
    pat = re.compile(pat)
    os.makedirs(out, exist_ok=True)
    done = set()
    for lv in levels.split(","):
        env = UnityPy.load(os.path.join(data, lv))
        sf = next(iter(env.files.values()))
        print("=====", lv, len(sf.objects))
        for o in list(sf.objects.values()):
            if o.type.name != "GameObject":
                continue
            g = o.read()
            if not pat.search(g.m_Name):
                continue
            base = re.sub(r" \(\d+\)$", "", g.m_Name)
            for c in g.m_Component:
                p = c.component if hasattr(c, "component") else c[1]
                tn = p.type.name
                try:
                    if tn == "SpriteRenderer":
                        r = p.read()
                        key = (base, "SR")
                        if key in done or not r.m_Sprite:
                            continue
                        done.add(key)
                        s = r.m_Sprite.read()
                        ms = [m.read() for m in r.m_Materials if m]
                        print("SR ", g.m_Name, "sprite", s.m_Name, h(r.m_Color), "mat", [m.m_Name for m in ms], "sh", [m.m_Shader.read().m_ParsedForm.m_Name if m.m_Shader else None for m in ms])
                        save(s.image, os.path.join(out, "sp_" + re.sub(r"[^\w.-]+", "_", s.m_Name)))
                    elif tn == "MeshRenderer":
                        r = p.read()
                        key = (base, "MR")
                        if key in done:
                            continue
                        done.add(key)
                        for m in r.m_Materials:
                            if not m:
                                continue
                            mm = m.read()
                            for k, v in mm.m_SavedProperties.m_TexEnvs:
                                if v.m_Texture:
                                    t = v.m_Texture.read()
                                    print("MR ", g.m_Name, "mat", mm.m_Name, k, t.m_Name, t.m_Width, t.m_Height)
                                    if k == "_MainTex":
                                        save(t.image, os.path.join(out, "tk_" + re.sub(r"[^\w.-]+", "_", base)))
                    elif tn == "ParticleSystem":
                        r = p.read()
                        key = (base, "PS")
                        if key in done:
                            continue
                        done.add(key)
                        cm = r.ColorModule
                        print("PS ", g.m_Name, grad(r.InitialModule.startColor), ("life " + grad(cm.gradient)) if cm.enabled else "")
                    elif tn == "ParticleSystemRenderer":
                        r = p.read()
                        for m in r.m_Materials:
                            if m:
                                mm = m.read()
                                for k, v in mm.m_SavedProperties.m_TexEnvs:
                                    if v.m_Texture:
                                        t = v.m_Texture.read()
                                        key = (t.m_Name, "PT")
                                        if key not in done:
                                            done.add(key)
                                            print("PSR", g.m_Name, "mat", mm.m_Name, k, t.m_Name, t.m_Width, t.m_Height)
                                            save(t.image, os.path.join(out, "pt_" + re.sub(r"[^\w.-]+", "_", t.m_Name)))
                except Exception as e:
                    print("ERR", g.m_Name, tn, repr(e)[:200])


main()
