"""前作的声音 -> sounds/*.wav（单声道 16 位）。响度按被替换的原声调，过响处软限幅。用法: python -I sounds.py <work>"""
import os
import sys
import wave

import numpy as np

W = sys.argv[1]
OUT = os.path.join(W, "..", "sounds")
# 名字: (前作文件, 目标响度 rms)
SET = {"roar": ("radiance_scream_long", .185), "grab": ("radiance_scream_short", .225), "roar_far": ("radiance_misc_scream", .17),
       "fit": ("hollow_knight_bulging_start_scream", .16), "shake": ("brkn_wand_headbanging_loop", .11),
       "burst": ("explosion_4_wet", .15), "pop": ("enemy_death_sword", .12)}
os.makedirs(OUT, exist_ok=True)
for n, (src, want) in SET.items():
    w = wave.open(os.path.join(W, "ref", src + ".wav"))
    assert w.getsampwidth() == 2
    a = np.frombuffer(w.readframes(w.getnframes()), "<i2").reshape(-1, w.getnchannels()).mean(1) / 32768
    was = float(np.sqrt((a ** 2).mean()))
    g = want / was
    for _ in range(12):                     # 软限幅会吃掉一点响度，补几次
        b = np.tanh(a * g * .9) / .9
        g *= want / float(np.sqrt((b ** 2).mean()))
        g = min(g, want / was * 1.8)
    b = np.clip(b, -.98, .98)
    o = wave.open(os.path.join(OUT, n + ".wav"), "wb")
    o.setnchannels(1); o.setsampwidth(2); o.setframerate(w.getframerate())
    o.writeframes((b * 32767).astype("<i2").tobytes()); o.close()
    print(f"{n:9} {len(b) / w.getframerate():.2f}s rms {was:.3f} -> {np.sqrt((b ** 2).mean()):.3f} peak {np.abs(b).max():.2f} {os.path.getsize(os.path.join(OUT, n + '.wav')) // 1024} KB")
