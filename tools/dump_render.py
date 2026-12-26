"""列出一个包里所有带渲染/颜色的组件：tk2d 精灵、SpriteRenderer、粒子、材质、MeshRenderer、灯、颜色字段。
跨包引用按 cabindex.json 解析到资源名。

用法: python -I dump_render.py <aa 目录> <cabindex.json> <输出 txt> <包（相对 aa 或绝对）> [根物体名过滤，逗号分隔]
"""
import json
import os
import sys

sys.stdout.reconfigure(encoding="utf-8")
import UnityPy

UnityPy.config.FALLBACK_UNITY_VERSION = "6000.0.61f1"

AA, IDX, OUT, BUNDLE = sys.argv[1:5]
FILT = [s for s in (sys.argv[5] if len(sys.argv) > 5 else "").split(",") if s]
idx = json.load(open(IDX, encoding="utf-8"))
_envs = {}


def load(rel):
    if rel not in _envs:
        p = rel if os.path.isabs(rel) else os.path.join(AA, rel)
        env = UnityPy.load(p)
        files = {}
        for name, f in env.cabs.items() if hasattr(env, "cabs") else []:
            files[name.lower()] = f
        _envs[rel] = (env, files)
    return _envs[rel]


class Files:
    def __init__(self):
        self.tree_cache = {}

    def resolve(self, sf, ref):
        """返回 (serialized file, obj) 或 None"""
        if not ref:
            return None
        fid, pid = ref.get("m_FileID", 0), ref.get("m_PathID", 0)
        if pid == 0:
            return None
        if fid == 0:
            return sf, sf.objects.get(pid)
        ext = sf.externals[fid - 1]
        cab = os.path.basename(ext.path).lower()
        rel = idx.get(cab)
        if rel is None:
            return "ext:" + ext.path, pid
        env, files = load(rel)
        t = files.get(cab)
        if t is None:
            for o in env.objects:
                if o.assets_file.name.lower() == cab:
                    t = o.assets_file
                    files[cab] = t
                    break
        return (t, t.objects.get(pid)) if t is not None else ("nofile:" + cab, pid)

    def tree(self, obj):
        k = (id(obj.assets_file), obj.path_id)
        if k not in self.tree_cache:
            try:
                self.tree_cache[k] = obj.read_typetree()
            except Exception as e:
                self.tree_cache[k] = {"__err__": repr(e)}
        return self.tree_cache[k]


F = Files()


def name_of(sf, ref):
    r = F.resolve(sf, ref)
    if r is None:
        return "-"
    f, o = r
    if isinstance(f, str) or o is None:
        return f"<{f if isinstance(f, str) else f.name}:{ref.get('m_PathID')}>"
    t = F.tree(o)
    n = t.get("m_Name") or t.get("name")
    if n is None and "m_GameObject" in t:
        n = "@" + name_of(f, t["m_GameObject"])
    if o.type.name == "MonoScript":
        n = t.get("m_ClassName")
    return f"{n}"


def col(c):
    if not isinstance(c, dict) or "r" not in c:
        return str(c)
    c = {k: (v if v == v and abs(v) < 1e6 else 9999.0) for k, v in c.items()}
    return "#%s a%.2f" % ("".join("%02x" % max(0, min(255, round(c[k] * 255))) for k in "rgb") +
                          ("(hdr %.2f)" % max(c["r"], c["g"], c["b"]) if max(c["r"], c["g"], c["b"]) > 1.01 else ""), c.get("a", 1))


def grad(g):
    st = g.get("minMaxState", 0)
    out = [f"mode{st} max={col(g.get('maxColor'))} min={col(g.get('minColor'))}"]
    for k in ("maxGradient", "minGradient"):
        gr = g.get(k)
        if gr and st in (1, 3, 4):
            keys = [col(gr[f"key{i}"]) for i in range(gr.get("m_NumColorKeys", 2))]
            out.append(k + "[" + ", ".join(keys) + "]")
    return " ".join(out)


def mat(sf, ref):
    r = F.resolve(sf, ref)
    if r is None:
        return "-"
    f, o = r
    if isinstance(f, str) or o is None:
        return f"<{f}:{ref.get('m_PathID')}>"
    t = F.tree(o)
    sp = t.get("m_SavedProperties", {})
    tex = {}
    for k, v in sp.get("m_TexEnvs", []):
        n = name_of(f, v.get("m_Texture"))
        if n != "-":
            tex[k] = n
    cols = {k: col(v) for k, v in sp.get("m_Colors", [])}
    return f"{t.get('m_Name')} shader={name_of(f, t.get('m_Shader'))} tex={tex} col={cols} kw={t.get('m_ValidKeywords')}"


def colors_in(d, path="", out=None, depth=0):
    if out is None:
        out = []
    if isinstance(d, dict):
        if set(d.keys()) == {"r", "g", "b", "a"}:
            out.append(f"{path}={col(d)}")
        elif depth < 7:
            for k, v in d.items():
                colors_in(v, path + "." + k if path else k, out, depth + 1)
    elif isinstance(d, list) and depth < 7:
        for i, v in enumerate(d[:40]):
            colors_in(v, f"{path}[{i}]", out, depth + 1)
    return out


def main():
    env, _ = load(BUNDLE)
    sfs = {}
    for o in env.objects:
        sfs.setdefault(id(o.assets_file), (o.assets_file, []))[1].append(o)
    out = open(OUT, "w", encoding="utf-8")
    for sf, objs in sfs.values():
        go, tr = {}, {}
        for o in objs:
            if o.type.name == "GameObject":
                go[o.path_id] = F.tree(o)
            elif o.type.name in ("Transform", "RectTransform"):
                tr[o.path_id] = F.tree(o)
        go_tr = {t["m_GameObject"]["m_PathID"]: pid for pid, t in tr.items()}

        def path(g):
            parts = []
            t = go_tr.get(g)
            while t:
                parts.append(go.get(tr[t]["m_GameObject"]["m_PathID"], {}).get("m_Name", "?"))
                t = tr[t]["m_Father"]["m_PathID"]
                if t not in tr:
                    break
            return "/".join(reversed(parts))
        rows = []
        for g, gt in go.items():
            p = path(g)
            if FILT and not any(p == s or p.startswith(s + "/") for s in FILT):
                continue
            lines = []
            for c in gt.get("m_Component", []):
                cp = c["component"]["m_PathID"]
                co = sf.objects.get(cp)
                if co is None:
                    continue
                tn = co.type.name
                if tn in ("Transform", "RectTransform"):
                    continue
                t = F.tree(co)
                if tn == "SpriteRenderer":
                    lines.append(f"  SR sprite={name_of(sf, t.get('m_Sprite'))} color={col(t.get('m_Color'))} en={t.get('m_Enabled')} sort={t.get('m_SortingLayerID')}/{t.get('m_SortingOrder')} mat={[mat(sf, m) for m in t.get('m_Materials', [])]}")
                elif tn == "MeshRenderer":
                    lines.append(f"  MR en={t.get('m_Enabled')} sort={t.get('m_SortingOrder')} mat={[mat(sf, m) for m in t.get('m_Materials', [])]}")
                elif tn in ("TrailRenderer", "LineRenderer"):
                    lines.append(f"  {tn} colors={colors_in(t)} mat={[mat(sf, m) for m in t.get('m_Materials', [])]}")
                elif tn == "ParticleSystem":
                    im = t.get("InitialModule", {})
                    s = f"  PS start={grad(im.get('startColor', {}))}"
                    cm = t.get("ColorModule", {})
                    if cm.get("enabled"):
                        s += " | overLife=" + grad(cm.get("gradient", {}))
                    lines.append(s)
                elif tn == "ParticleSystemRenderer":
                    lines.append(f"  PSR en={t.get('m_Enabled')} mat={[mat(sf, m) for m in t.get('m_Materials', [])]}")
                elif tn == "Light":
                    lines.append(f"  LIGHT color={col(t.get('m_Color'))} int={t.get('m_Intensity')} range={t.get('m_Range')}")
                elif tn == "MonoBehaviour":
                    sn = name_of(sf, t.get("m_Script"))
                    if sn == "tk2dSprite":
                        lines.append(f"  tk2dSprite coll={name_of(sf, t.get('collection'))} id={t.get('_spriteId')} color={col(t.get('_color'))}")
                    elif sn == "tk2dSpriteAnimator":
                        lines.append(f"  tk2dAnim lib={name_of(sf, t.get('library'))} clip={t.get('defaultClipId')}")
                    elif sn == "PlayMakerFSM":
                        lines.append(f"  FSM {t.get('fsm', {}).get('name')}")
                    else:
                        cs = colors_in(t)
                        extra = {k: name_of(sf, v) for k, v in t.items() if isinstance(v, dict) and set(v) == {"m_FileID", "m_PathID"} and v["m_PathID"] and k not in ("m_GameObject", "m_Script")}
                        lines.append(f"  [{sn}] {cs if cs else ''} {extra if extra else ''}")
                elif tn == "Animator":
                    lines.append(f"  Animator ctrl={name_of(sf, t.get('m_Controller'))}")
                elif tn in ("MeshFilter", "Rigidbody2D", "AudioSource") or "Collider" in tn:
                    pass
                else:
                    lines.append(f"  {tn}")
            rows.append((p, bool(gt.get("m_IsActive")), gt.get("m_Layer"), lines))
        rows.sort(key=lambda r: r[0])
        for p, act, layer, lines in rows:
            out.write(f"{'' if act else '(off) '}{p}  L{layer}\n")
            for l in lines:
                out.write(l + "\n")
    out.close()
    print("ok", OUT, "loaded:", len(_envs), "bundles")


main()
