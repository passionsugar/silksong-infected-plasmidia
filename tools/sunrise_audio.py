"""投技演出的声音，全部用前作无上辐光登场时的原声，先后顺序也照原作：吸入 -> 太阳轰鸣 -> 长啸 -> 闪光；扣血时是 final_hit。
用法: python -I sunrise_audio.py <放前作 wav 的 zip> <sounds 目录>   时间点和 src 里的 Sunrise.cs、影片一致。"""
import io
import os
import sys
import wave
import zipfile

import numpy as np

R = 44100
SUN, OPEN, RING, WHITE = .80, 2.10, 3.10, 3.45
z = zipfile.ZipFile(sys.argv[1])


def src(n):
    a = wave.open(io.BytesIO(z.read(f"radiance_{n}.wav")))
    assert (a.getnchannels(), a.getsampwidth(), a.getframerate()) == (1, 2, R)
    return np.frombuffer(a.readframes(a.getnframes()), "<i2").astype(np.float64) / 32768


def env(n, *pts):
    """按 (秒, 音量) 折线调音量。"""
    t = np.arange(n) / R
    return np.interp(t, [p[0] for p in pts], [p[1] for p in pts])


def save(n, a, want):
    """want: 最响的 0.4 秒的响度。过响处软限幅。"""
    k = int(.4 * R)
    top = np.sqrt(max((a[i:i + k] ** 2).mean() for i in range(0, max(1, len(a) - k), R // 20)))
    b = np.tanh(a * want / top * .9) / .9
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

a = src("final_hit")[:int(3.4 * R)]
save("sun_hit", a * env(len(a), (0, 1), (1.0, .9), (3.4, 0)), .25)
