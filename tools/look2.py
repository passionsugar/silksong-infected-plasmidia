"""抓取演出用的 bay_angel 图集和俯冲泡泡图集：先看清楚各块的位置。用法: python -I look2.py <work>"""
import os, sys
import numpy as np
from PIL import Image
S=os.path.join(sys.argv[1],"src")
for f in ("angel","dive"):
    im=Image.open(os.path.join(S,f+".webp")).convert("RGBA"); print(f,im.size)
    np.save(os.path.join(S,f+".npy"),np.asarray(im))
im=Image.open(os.path.join(S,"angel.webp")).convert("RGBA")
bg=Image.new("RGBA",(1100,1500),(60,64,74,255)); bg.alpha_composite(im.crop((0,1200,1400,2700)).resize((1100,1179))); bg.convert("RGB").save(os.path.join(sys.argv[1],"look2.jpg"),quality=88)
