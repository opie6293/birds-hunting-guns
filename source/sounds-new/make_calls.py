# Makes the calls of the seagull and the parrot and the two sounds of the flying saucer. No recordings are used.
# python make_calls.py [folder]      needs numpy; the result is the same every time
import os, sys, wave
import numpy as np

RATE = 44100


def curve(points, n):
    """A smooth line through (place 0..1, value)."""
    x = np.linspace(0, 1, n)
    p = np.array(points, float)
    y = np.interp(x, p[:, 0], p[:, 1])
    k = max(3, n // 40)
    w = np.hanning(k)
    return np.convolve(np.pad(y, k, mode='edge'), w / w.sum(), 'same')[k:-k]


def voice(pitch, loud, formants, tilt, rough, rough_hz, breath, rng):
    """One note of a bird: a tone with overtones, shaped by its throat, with some roughness and breath."""
    n = len(pitch)
    wander = np.convolve(rng.normal(0, 1, n), np.hanning(900) / 450, 'same')
    f0 = pitch * (1 + 0.006 * wander)
    phase = 2 * np.pi * np.cumsum(f0) / RATE
    out = np.zeros(n)
    for h in range(1, 24):
        f = f0 * h
        throat = sum(g * np.exp(-((f - c) / w) ** 2) for c, w, g in formants) + 0.04
        out += np.where(f < RATE * 0.42, throat * h ** -tilt, 0) * np.sin(phase * h + 0.6 * h)
    t = np.arange(n) / RATE
    shake = 1 - rough * (0.5 + 0.5 * np.sin(2 * np.pi * rough_hz * t + 2.5 * np.sin(2 * np.pi * 11 * t)))
    hiss = np.fft.rfft(rng.normal(0, 1, n))
    f = np.fft.rfftfreq(n, 1 / RATE)
    hiss = np.fft.irfft(hiss * sum(g * np.exp(-((f - c) / (w * 1.3)) ** 2) for c, w, g in formants), n)
    out = out / np.abs(out).max() * shake + breath * hiss / np.abs(hiss).max()
    return out * loud


def outdoors(x, rng):
    """A short, quiet echo from the trees, and no clicks at the ends."""
    tail = int(0.35 * RATE)
    y = np.concatenate([x, np.zeros(tail)])
    e = rng.normal(0, 1, tail) * np.exp(-np.arange(tail) / (0.09 * RATE))
    e /= np.sqrt((e ** 2).sum())
    size = len(y) + tail
    wet = np.fft.irfft(np.fft.rfft(y, size) * np.fft.rfft(e, size), size)[:len(y)]
    y = y + 0.16 * wet
    fade = int(0.02 * RATE)
    y[:200] *= np.linspace(0, 1, 200)
    y[-fade:] *= np.linspace(1, 0, fade)
    return y


def gull(seed):
    """The long call: a few 'kyow', the first ones longest."""
    rng = np.random.default_rng(seed)
    out, high = [], rng.uniform(0.94, 1.08)
    for i in range(rng.integers(3, 6)):
        n = int(RATE * rng.uniform(0.26, 0.34) * (1.25 if i == 0 else 1))
        up = high * (1 - 0.025 * i)
        pitch = curve([(0, 760), (0.16, 1240), (0.4, 1160), (0.75, 900), (1, 690)], n) * up
        loud = curve([(0, 0), (0.07, 0.9), (0.35, 1), (0.7, 0.6), (1, 0)], n) * (1 - 0.1 * i)
        out += [voice(pitch, loud, [(1300, 500, 0.8), (2700, 700, 1), (4300, 900, 0.45)], 0.35, 0.18, 62, 0.05, rng),
                np.zeros(int(RATE * rng.uniform(0.05, 0.11)))]
    return outdoors(np.concatenate(out), rng)


def parrot(seed):
    """One or two harsh 'rraak'."""
    rng = np.random.default_rng(seed)
    out, high = [], rng.uniform(0.92, 1.1)
    for i in range(1 + seed % 2 + (seed == 3)):
        n = int(RATE * rng.uniform(0.34, 0.52))
        pitch = curve([(0, 520), (0.12, 800), (0.55, 760), (0.85, 610), (1, 470)], n) * high
        loud = curve([(0, 0), (0.05, 1), (0.6, 0.9), (0.85, 0.5), (1, 0)], n)
        out += [voice(pitch, loud, [(1700, 600, 0.9), (3100, 800, 1), (5200, 1100, 0.5)], 0.1, 0.72, 94 * high, 0.22, rng),
                np.zeros(int(RATE * rng.uniform(0.08, 0.16)))]
    return outdoors(np.concatenate(out), rng)


def hum(seconds=4):
    """A loop: every part goes round a whole number of times, so the end fits the start."""
    n = RATE * seconds
    t = np.arange(n) / n * 2 * np.pi
    c = lambda hz: round(hz * seconds)
    x = 0.8 * np.sin(t * c(74)) + 0.5 * np.sin(t * c(111) + 0.8 * np.sin(t * 3)) + 0.3 * np.sin(t * c(148.5))
    x *= 0.8 + 0.2 * np.sin(t * c(6))
    x += 0.34 * np.sin(t * c(415) + 9 * np.sin(t * c(5.5))) * (0.75 + 0.25 * np.sin(t * 2))
    x += 0.16 * np.sin(t * c(623) + 6 * np.sin(t * c(5.5) + 1)) * (0.5 + 0.5 * np.sin(t * 5))
    return np.tanh(x * 0.9)


def beam():
    """1 s winding up, as long as the ring stands still, then the pull."""
    n = int(RATE * 4.0)
    s = np.arange(n) / RATE
    f = np.where(s < 1.0, 170 + 480 * s ** 2, 650 + 70 * np.sin(2 * np.pi * 9 * (s - 1.0)))
    p = 2 * np.pi * np.cumsum(f) / RATE
    x = np.sin(p) + 0.45 * np.sin(1.5 * p) + 0.3 * np.sin(2.01 * p) + 0.5 * np.sin(2 * np.pi * 82 * s)
    x *= np.interp(s, [0, 0.1, 1.0, 1.06, 3.4, 4.0], [0, 0.35, 0.8, 1, 0.8, 0]) * (0.82 + 0.18 * np.sin(2 * np.pi * 27 * s))
    return np.tanh(x * 0.8)


def save(folder, name, x, peak):
    x = x - x.mean()
    x = (x / np.abs(x).max() * peak * 32767).astype('<i2')
    with wave.open(os.path.join(folder, name + '.wav'), 'wb') as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(RATE)
        w.writeframes(x.tobytes())


if __name__ == '__main__':
    to = sys.argv[1] if len(sys.argv) > 1 else os.path.dirname(os.path.abspath(__file__))
    for i in (1, 2, 3):
        save(to, 'gull_%d' % i, gull(i), 0.85)
        save(to, 'parrot_%d' % i, parrot(i), 0.85)
    save(to, 'ufo_hum_1', hum(), 0.6)
    save(to, 'ufo_beam_1', beam(), 0.8)
