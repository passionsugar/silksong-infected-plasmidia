"""从前作导出指定名字的声音。用法: python -I hk1_audio.py <hollow_knight_Data> <输出目录> <正则> <assets,...>"""
import os, re, sys
sys.stdout.reconfigure(encoding="utf-8")
import UnityPy
root, out, pat = sys.argv[1], sys.argv[2], re.compile(sys.argv[3])
os.makedirs(out, exist_ok=True)
for f in sys.argv[4].split(","):
    env = UnityPy.load(os.path.join(root, f))
    for o in list(next(iter(env.files.values())).objects.values()):
        if o.type.name != "AudioClip": continue
        c = o.read()
        if not pat.search(c.m_Name): continue
        try:
            for n, b in c.samples.items():
                open(os.path.join(out, n), "wb").write(b); print(f, c.m_Name, round(c.m_Length, 2), "s", c.m_Channels, "ch", c.m_Frequency, len(b))
        except Exception as e:
            print(f, c.m_Name, round(c.m_Length, 2), "s ERR", repr(e)[:200])
