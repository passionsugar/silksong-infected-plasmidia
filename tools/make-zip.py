"""打安装包。用法: python -I make-zip.py <项目目录> [图集目录]   版本号取自 csproj。"""
import hashlib, os, re, sys, zipfile
r = sys.argv[1]
ver = re.search(r"<Version>([\d.]+)</Version>", open(os.path.join(r, "src", "InfectedPlasmidia", "InfectedPlasmidia.csproj"), encoding="utf-8").read()).group(1)
z = os.path.join(r, "dist", f"InfectedPlasmidia-{ver}.zip")
need = {"textures": ["angel.bc7.gz", "body.bc7.gz", "dive.bc7.gz", "fx.png", "fx.txt", "hit_orange.png", "spatter_orange.png", "cold.png", "cold.txt", "beam.png", "air_mote.png", "air_smoke.png", "sunrise.webm"],
        "sounds": [n + ".wav" for n in ("roar", "grab", "roar_far", "fit", "shake", "burst", "pop", "sun_catch", "sun_film", "sun_needles", "sun_hit")]}
for d, ns in need.items():
    miss = [n for n in ns if not os.path.exists(os.path.join(r, d, n))]
    if miss:
        sys.exit(f"missing in {d}: {miss}")
with zipfile.ZipFile(z, "w", zipfile.ZIP_DEFLATED) as f:
    f.write(os.path.join(r, "dist", "InfectedPlasmidia.dll"), "InfectedPlasmidia/InfectedPlasmidia.dll")
    f.write(os.path.join(r, "README.md"), "InfectedPlasmidia/README.md")
    for d, ns in need.items():
        for n in ns:
            f.write(os.path.join(r, d, n), f"InfectedPlasmidia/{d}/{n}")
with zipfile.ZipFile(z) as f:
    print("bad:", f.testzip())
    for i in f.infolist():
        print(i.filename, i.file_size, hashlib.sha256(f.read(i)).hexdigest()[:16].upper())
print(z, os.path.getsize(z))