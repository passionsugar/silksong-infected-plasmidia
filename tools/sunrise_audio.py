"""投技演出的声音，全部用前作无上辐光登场时的原声，先后顺序也照原作：吸入 -> 太阳轰鸣 -> 长啸 -> 闪光；针扎是它射剑的声音，扣血时是 final_hit。
用法: python -I sunrise_audio.py <放前作 wav 的 zip> <sounds 目录>   时间点和 src 里的 Sunrise.cs、影片一致。"""
import io
import os
import sys
import wave
import zipfile

import numpy as np

R = 44100
SUN, OPEN, RING, WHITE = .80, 2.10, 3.10, 3.45
# 她自己的叫声是原版的，由游戏放：扣血那一刻一声，0.7 秒后被放开时又一声。重击和针的余音在这两处给她让开
DUCK, HIT, FREE = 9, (.0, .42), (.66, 1.12)
z = zipfile.ZipFile(sys.argv[1])


def src(n):
    a = wave.open(io.BytesIO(z.read(f"radiance_{n}.wav")))
    assert (a.getnchannels(), a.getsampwidth(), a.getframerate()) == (1, 2, R)
    return np.frombuffer(a.readframes(a.getnframes()), "<i2").astype(np.float64) / 32768


def env(n, *pts):
    """按 (秒, 音量) 折线调音量。"""
    t = np.arange(n) / R
    return np.interp(t, [p[0] for p in pts], [p[1] for p in pts])


def duck(a, db, *spans):
    """在这些时间段（秒）里把人声的频段（600-5000 Hz）压低 db，低音和别的时候不动：大黄蜂的叫声要听得清。"""
    n, h = 1024, 256; w = np.sqrt(np.hanning(n + 1)[:n]); f = np.fft.rfftfreq(n, 1 / R); x = np.concatenate([np.zeros(n), a, np.zeros(2 * n)]); o = np.zeros(len(x))
    band = np.interp(f, [400, 700, 4200, 6000], [0, 1, 1, 0])
    for i in range(0, len(x) - n, h):
        t = (i + n / 2 - n) / R; k = max(np.interp(t, [p - .03, p, q, q + .12], [0, 1, 1, 0]) for p, q in spans)
        o[i:i + n] += np.fft.irfft(np.fft.rfft(x[i:i + n] * w) * 10 ** (-db * k * band / 20), n) * w * 2 * h / n
    return o[n:n + len(a)]


def save(n, a, want, cries=()):
    """want: 最响的 0.4 秒的响度。过响处软限幅。cries: 她叫的时候。"""
    k = int(.4 * R)
    top = np.sqrt(max((a[i:i + k] ** 2).mean() for i in range(0, max(1, len(a) - k), R // 20)))
    a = a * want / top
    if cries:
        a = duck(a, DUCK, *cries)
    b = np.tanh(a * .9) / .9
    b = np.clip(b, -.98, .98)
    b[-R // 50:] *= np.linspace(1, 0, R // 50)
    with wave.open(os.path.join(sys.argv[2], n + ".wav"), "wb") as o:
        o.setnchannels(1); o.setsampwidth(2); o.setframerate(R); o.writeframes((b * 32767).astype("<i2").tobytes())
    e = [int(1000 * np.sqrt((b[i:i + R // 10 * 2] ** 2).mean())) for i in range(0, len(b), R // 10 * 2)]
    print(f"{n}: {len(b) / R:.2f}s peak {np.abs(b).max():.2f} every 0.2s {e}")


a = src("tentacles_sucking_white")
save("sun_catch", a, .20)

out = np.zeros(int(5.2 * R))


def add(a, at, g, *pts):
    i = int(at * R); a = a[:len(out) - i]
    out[i:i + len(a)] += a * g * (env(len(a), *pts) if pts else 1)


end = WHITE - SUN
add(src("challenge"), SUN - .03, 1.0, (0, 1), (OPEN - SUN, .95), (end, .8), (end + .9, 0))
add(src("scream_long"), OPEN - .12, 1.55, (0, 1), (end - .4, 1), (end + .6, .55), (3.1, 0))
add(src("laser_prepare"), RING - .02, 1.5)
save("sun_film", out, .25)

# 原版针扎那段（0.67 秒）：针在这些时刻扎进去，用辐光射剑的声音，一下比一下高
out = np.zeros(int(1.5 * R)); shot = src("sword_shoot"); cut = src("sword_create_circular")
add(cut, 0, .8, (0, 1), (.5, .5), (1.27, 0))
for i, at in enumerate((.02, .16, .32, .49)):
    n = len(shot); k = 1 + .06 * i; add(np.interp(np.arange(int(n / k)) * k, np.arange(n), shot), at, .85 + .12 * i)
save("sun_needles", out, .24, [(.67 + HIT[0], .67 + HIT[1])])

a = src("final_hit")[:int(3.4 * R)]
save("sun_hit", a * env(len(a), (0, 1), (1.0, .9), (3.4, 0)), .25, [HIT, FREE])
