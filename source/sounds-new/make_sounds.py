"""Writes the WAV files for the lever, bolt, cylinder, string, ramrod and motor sounds into this folder (44.1 kHz, 16 bit, mono, peak 0.71, like the others).

    python -I make_sounds.py        needs numpy; the same numbers come out every time

Every sound is a few knocks of ringing metal or wood with a burst of noise, and scrapes of filtered noise between them.
The main knock is the loudest sample: Sounds.cs times each file by it. Any file can be replaced by a recording of the same name.
"""
import os, struct
import numpy as np

RATE, HERE = 44100, os.path.dirname(os.path.abspath(__file__))


class Sound:
    def __init__(self, seconds, rng, pitch):
        self.a, self.rng, self.pitch = np.zeros(int(seconds * RATE)), rng, pitch

    def put(self, at, b, gain):
        i = int(at * RATE)
        n = min(len(b), len(self.a) - i)
        if n > 0: self.a[i:i + n] += gain * b[:n]

    def noise(self, n, low, high):
        """Noise between two frequencies, loudness 1."""
        f = np.fft.rfftfreq(n, 1 / RATE)
        low, high = low * self.pitch, min(high * self.pitch, 20000)
        shape = 1 / (1 + (low / np.maximum(f, 1)) ** 4) / (1 + (f / high) ** 4)
        x = np.fft.irfft(np.fft.rfft(self.rng.standard_normal(n)) * shape, n)
        return x / (np.sqrt((x * x).mean()) + 1e-9)

    def knock(self, at, gain, tones, ring, click=(1500, 9000), snap=0.004):
        """One part hitting another: tones in Hz ring for "ring" seconds, a click of noise in front."""
        at += self.rng.uniform(-.002, .002)
        n = int(min(.35, ring * 7 + .03) * RATE)
        t = np.arange(n) / RATE
        b = np.zeros(n)
        for k, f in enumerate(tones):
            f = f * self.pitch * self.rng.uniform(.975, 1.025)
            b += np.sin(2 * np.pi * f * t + self.rng.uniform(0, 6)) * np.exp(-t / (ring * self.rng.uniform(.8, 1.2) / (1 + .25 * k))) / (1 + .3 * k)
        b = b / max(1, len(tones)) ** .5 + .38 * self.noise(n, *click) * np.exp(-t / snap)
        rise = np.minimum(1, t / .0004)
        self.put(at, b * rise, gain * self.rng.uniform(.93, 1.07))

    def scrape(self, at, seconds, gain, low, high, grain=0, to=1.0):
        """Something sliding; grain: how many ticks a second it has (a ratchet, a rough rail)."""
        n = int(seconds * RATE)
        t = np.arange(n) / n
        b = self.noise(n, low, high) * np.sin(np.pi * np.clip(t, 0, 1)) ** .6 * (1 + (to - 1) * t)
        if grain: b *= .35 + .65 * np.exp(-((t * seconds * grain + self.rng.uniform(0, 1)) % 1) * 5)
        self.put(at, b, gain)


def lever_open(s):
    s.scrape(.0, .10, .05, 900, 5000); s.knock(.012, .22, (1900, 3100), .008)
    s.knock(.115, .70, (620, 1450, 2600, 4100), .020); s.knock(.135, .25, (980, 3300), .012)
def lever_close(s):
    s.scrape(.0, .11, .06, 700, 4200); s.knock(.05, .18, (1700, 2900), .008)
    s.knock(.120, .80, (430, 980, 2100, 3600), .024, (900, 7000)); s.knock(.142, .30, (1500, 2700), .010)
def rbolt_open(s):
    s.knock(.02, .30, (1250, 2600, 4300), .014); s.scrape(.05, .13, .07, 1100, 6500, 130)
    s.knock(.205, .85, (560, 1380, 2750, 4700), .022); s.knock(.222, .22, (2100, 3900), .010)
def rbolt_close(s):
    s.scrape(.0, .11, .07, 1000, 6000, 120); s.knock(.125, .42, (500, 1150, 2350), .018)
    s.knock(.205, .80, (820, 1750, 3300), .020, (1200, 8000)); s.knock(.222, .20, (2600, 4400), .008)
def round_in(s):
    s.scrape(.0, .06, .05, 1500, 7000); s.knock(.075, .70, (1350, 2900, 4800), .010); s.knock(.098, .35, (900, 2200), .012)
def clip_in(s):
    s.knock(.02, .35, (1700, 3600), .010); s.scrape(.05, .13, .12, 1300, 7500, 42); s.knock(.195, .80, (760, 1850, 3400), .016)
    s.knock(.24, .25, (2400, 5200), .020)
def cylinder_open(s):
    s.knock(.010, .34, (2300, 4300), .007); s.scrape(.02, .05, .04, 2000, 8000); s.knock(.080, .75, (1150, 2500, 4900), .014)
def cylinder_close(s):
    s.scrape(.0, .045, .05, 1800, 8000); s.knock(.055, .85, (980, 2150, 3900), .015); s.knock(.070, .30, (3100, 5200), .008)
def cylinder_eject(s):
    s.scrape(.0, .03, .07, 2200, 9000); s.knock(.032, .65, (1500, 3300), .009)
    for i in range(6): s.knock(.07 + .022 * i + s.rng.uniform(0, .012), .20, (3900 + 300 * i, 6400), .016, (3000, 12000), .002)
def cylinder_load(s):
    for i in range(3): s.knock(.01 + .018 * i, .22, (2600, 4700), .007)
    s.knock(.085, .75, (1100, 2400, 4200), .012); s.knock(.115, .35, (1900, 5100), .007)
def hammer(s):
    s.knock(.008, .30, (2600, 4700), .005); s.knock(.045, .70, (1700, 3500, 5600), .009); s.scrape(.01, .03, .03, 2500, 9000)
def hammer_big(s):
    s.knock(.012, .35, (1300, 2700), .009); s.knock(.070, .75, (780, 1800, 3300), .016); s.scrape(.01, .055, .05, 1200, 6000, 200)
def string_draw(s):
    s.scrape(.0, .48, .07, 260, 1500, 34, 2.2); s.scrape(.05, .42, .035, 1500, 4000, 60, 1.8)
    s.knock(.495, .80, (720, 1650, 3200), .014); s.knock(.515, .25, (2300,), .010)
def string_shot(s):
    # the string slaps, the limbs thud, and the string hums on
    s.knock(.006, .85, (165, 250, 410), .030, (350, 3200), .007); s.knock(.012, .40, (92, 138), .055, (200, 1500), .006)
    s.scrape(.0, .05, .10, 900, 5000)
def arrow_in(s):
    s.scrape(.0, .09, .06, 600, 3800); s.knock(.105, .65, (900, 2100), .008, (900, 6000)); s.knock(.128, .18, (2900,), .006)
def pour(s):
    s.scrape(.05, .50, .10, 2600, 11000, 0, .7)
    for i in range(70): s.knock(.05 + .5 * s.rng.random() ** 1.2, .05 + .06 * s.rng.random(), (s.rng.uniform(3200, 7500),), .002, (4000, 14000), .001)
    s.knock(.015, .30, (700, 1500), .008, (700, 4000))
def shot_in(s):
    s.knock(.015, .28, (600, 1300), .008, (700, 4000))
    for i in range(46): s.knock(.05 + .36 * s.rng.random() ** 1.3, .10 + .16 * s.rng.random(), (s.rng.uniform(1100, 2600), s.rng.uniform(2800, 5200)), .006, (1500, 8000), .001)
def rod_out(s):
    s.scrape(.0, .17, .09, 500, 3600, 0, 1.3); s.knock(.175, .45, (540, 1250), .010, (600, 4500))
def ram(s):
    s.scrape(.0, .13, .06, 400, 2600, 0, 1.6); s.knock(.145, .85, (190, 420, 880), .020, (250, 2600), .006)


def spin_loop():
    """A seamless second of motor at full speed: gear whine, six barrels passing, air. All tones fit the length a whole number of times."""
    rng, n = np.random.default_rng(134), RATE
    t, a = np.arange(n) / RATE, np.zeros(n)
    turn = 22                                                  # turns a second; Sounds.Hum lowers the pitch while it is slower
    for h, g in ((1, .10), (6, .30), (12, .16), (18, .08), (19, .05), (36, .12), (37, .07), (72, .10), (73, .05), (110, .035), (144, .03)):
        a += g * np.sin(2 * np.pi * turn * h * t + rng.uniform(0, 6))
    f = np.fft.rfftfreq(n, 1 / RATE)
    air = np.fft.irfft(np.fft.rfft(rng.standard_normal(n)) / (1 + (250 / np.maximum(f, 1)) ** 4) / (1 + (f / 2600) ** 4), n)     # periodic, so there is no seam
    air /= np.sqrt((air * air).mean())
    return a + .13 * air * (1 + .5 * np.sin(2 * np.pi * turn * 6 * t))


def save(name, a, fade=True):
    if fade:
        end = int(.012 * RATE)
        a[-end:] *= np.linspace(1, 0, end)
    a = a / np.abs(a).max() * .71
    d = np.round(a * 32767).astype('<i2').tobytes()
    with open(os.path.join(HERE, name + '.wav'), 'wb') as f:
        f.write(b'RIFF' + struct.pack('<I', 36 + len(d)) + b'WAVEfmt ' + struct.pack('<IHHIIHH', 16, 1, 1, RATE, RATE * 2, 2, 16) + b'data' + struct.pack('<I', len(d)) + d)


#        name              how             seconds  pitch
SOUNDS = [('lever_open_rifle', lever_open, .24, 1), ('lever_close_rifle', lever_close, .26, 1),
          ('rbolt_open_rifle', rbolt_open, .32, 1), ('rbolt_close_rifle', rbolt_close, .32, 1),
          ('round_in_rifle', round_in, .18, 1), ('clip_in_rifle', clip_in, .36, 1),
          ('cylinder_open_pistol', cylinder_open, .18, 1), ('cylinder_close_pistol', cylinder_close, .17, 1),
          ('cylinder_eject_pistol', cylinder_eject, .30, 1), ('cylinder_load_pistol', cylinder_load, .22, 1),
          ('hammer_pistol', hammer, .12, 1), ('hammer_rifle', hammer_big, .17, 1),
          ('string_draw_rifle', string_draw, .60, 1), ('string_shot_rifle', string_shot, .34, 1), ('arrow_in_rifle', arrow_in, .20, 1),
          ('pour_rifle', pour, .62, 1), ('shot_in_rifle', shot_in, .50, 1), ('rod_out_rifle', rod_out, .25, 1), ('ram_rifle', ram, .28, 1)]

if __name__ == '__main__':
    for number, (name, how, seconds, pitch) in enumerate(SOUNDS):
        for take in range(3):
            s = Sound(seconds, np.random.default_rng(1000 * number + take), pitch * (1, .975, 1.03)[take])
            how(s)
            save('%s_%d' % (name, take + 1), s.a)
    save('spin_loop_rifle_1', spin_loop(), False)
