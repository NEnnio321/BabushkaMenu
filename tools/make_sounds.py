#!/usr/bin/env python3
"""Writes the installer's two UI sounds (installer/click.wav, installer/swosch.wav).

Same synthesis as the mod's Sfx.cs (soft glass tap + airy swell), so the repo needs no
third-party audio. Pure Python, no packages. Run:  python tools/make_sounds.py
"""
import math, os, random, struct, wave

RATE = 48000
HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "installer")


def normalize(d, peak):
    m = max(1e-4, max(abs(v) for v in d))
    g = peak / m
    fade = min(len(d), RATE // 200)
    out = []
    for i, v in enumerate(d):
        v *= g
        left = len(d) - 1 - i
        if left < fade:
            v *= left / fade
        out.append(v)
    return out


def tap(pitch=1.0, length=0.085, gain=1.0):
    rng = random.Random(1234)
    lp, d = 0.0, []
    for i in range(int(RATE * length)):
        t = i / RATE
        attack = min(1.0, t / 0.0015)
        body = 0.34 * math.sin(2 * math.pi * 520 * pitch * t) * math.exp(-t / 0.026)
        p1 = 0.50 * math.sin(2 * math.pi * 1650 * pitch * t) * math.exp(-t / 0.017)
        p2 = 0.22 * math.sin(2 * math.pi * 2470 * pitch * t + 0.3) * math.exp(-t / 0.011)
        p3 = 0.10 * math.sin(2 * math.pi * 3930 * pitch * t + 1.1) * math.exp(-t / 0.006)
        lp += (rng.uniform(-1, 1) - lp) * 0.18
        tick = lp * 0.22 * math.exp(-t / 0.0018)
        d.append((body + p1 + p2 + p3 + tick) * attack)
    return normalize(d, 0.42 * gain)


def swell(opening=True, length=0.26):
    rng = random.Random(77 if opening else 78)
    lp1 = lp2 = phase = 0.0
    d = []
    n = int(RATE * length)
    for i in range(n):
        x = i / n
        env = math.sin(math.pi * x ** (0.7 if opening else 1.4)) ** 2
        cut = 0.04 + 0.10 * (x if opening else 1 - x)
        lp1 += (rng.uniform(-1, 1) - lp1) * cut
        lp2 += (lp1 - lp2) * cut
        f = 700 + 500 * x if opening else 1100 - 450 * x
        phase += 2 * math.pi * f / RATE
        d.append(lp2 * 1.6 * env + 0.18 * math.sin(phase) * env)
    return normalize(d, 0.28)


def write(name, data):
    path = os.path.join(OUT, name)
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes(b"".join(struct.pack("<h", max(-32767, min(32767, int(v * 32767)))) for v in data))
    print("wrote", os.path.normpath(path))


if __name__ == "__main__":
    write("click.wav", tap())
    write("swosch.wav", swell(True))
