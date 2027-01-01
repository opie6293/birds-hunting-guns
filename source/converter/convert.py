"""Turns a downloaded model into the mod's .gun file and pictures, as its recipe says.

    python -I convert.py ppsh kar98k ...      (python = the one inside Blender; Blender itself is only started for files it has to read or thin out)
    python -I convert.py --all                every recipe whose download is there
"""
import shutil, os, sys
_here = os.path.dirname(os.path.abspath(__file__))
sys.path[:] = [p for p in sys.path if os.path.abspath(p or '.') != _here] + [_here]      # at the end: inspect.py here must not hide Python's own
import argparse, hashlib, json, re, subprocess, tempfile, time
import numpy as np
import checks, draw, glb, gunfile as gf, recipe as rc

CELL = 16                                                # pixels of one colour in the palette picture


def srgb(c):
    c = np.clip(c, 0, 1)
    return np.where(c <= 0.0031308, c * 12.92, 1.055 * np.maximum(c, 1e-9) ** (1 / 2.4) - 0.055)


def byte(a): return (np.clip(a, 0, 1) * 255 + 0.5).astype(np.uint8)


def clean(name):
    """A material name that is safe as a file name."""
    words = re.findall('[A-Za-z0-9]+', name)
    return ''.join([words[0]] + [w[0].upper() + w[1:] for w in words[1:]]) if words else 'material'


def power(n, most):
    k = 32
    while k * 1.5 <= n and k < most: k *= 2
    return min(k, most)


def shrink(a, lost, least=32):
    """Halves a picture as long as nobody would see the difference: even its busiest squares stay within lost (of 255) of the full one."""
    best, full = a, a.astype(np.float32)
    h, w = a.shape[:2]
    while min(best.shape[:2]) > least:
        half = gf.resize(best, best.shape[1] // 2, best.shape[0] // 2)
        e = ((gf.resize(half, w, h) - full) ** 2).mean(2)
        e = e[:h // 8 * 8, :w // 8 * 8].reshape(h // 8, 8, w // 8, 8).mean((1, 3))
        if np.sqrt(np.percentile(e, 98)) > lost: break
        best = half
    return best


class Skins:
    """The materials of one result."""
    def __init__(self, r, surface):
        self.r, self.s = r, surface
        self.names, self.pictures, self.notes = [], {}, []
        self.most = r.get('maxTexture', 2048 if r.get('kind') == 'gun' else 1024)
        self.palette, self.table = None, []
        self.own, self.up, self.finishes = {}, {}, {}

    def line(self, m):
        """What the recipe says about a material of the download."""
        import fnmatch
        for k, v in self.r.get('materials', {}).items():
            if fnmatch.fnmatch(m['name'], k): return {'name': v} if isinstance(v, str) else v
        return {}

    def index(self, name):
        if name not in self.names: self.names.append(name)
        return self.names.index(name)

    def textured(self, m): return any(m[k] is not None for k in ('base', 'mr', 'normal')) and not self.line(m).get('plain')

    def of(self, i):
        """Output material for material i of the download; None = palette."""
        m = self.s.model.materials[i]
        if not self.textured(m): return None
        if i not in self.own:
            l = self.line(m)
            name = l.get('name') or m.get('own') or self.r['id'] + clean(m['name'])[:1].upper() + clean(m['name'])[1:]
            if name in self.pictures and self.pictures[name] != i and 'name' not in l: name += str(i)
            self.own[i] = self.index(name)
            self.pictures.setdefault(name, i)
        return self.own[i]

    def cell(self, colour, metal, smooth):
        """Place in the palette of a colour (linear), metalness and smoothness."""
        key = tuple(byte(srgb(np.asarray(colour)[:3])).tolist()) + (int(metal * 255 + 0.5), int(smooth * 255 + 0.5))
        if key not in self.table: self.table.append(key)
        return self.table.index(key)

    def paint_of(self, m):
        """Factors of a material without pictures: linear colour, metal, smooth."""
        l = self.line(m)
        c, metal, smooth = m['colour'][:3].copy(), m['metal'], 1 - m['rough']
        if m['specular'] is not None: c, metal, smooth = from_specular(c, m['specular'], m['gloss'])
        c = np.maximum(c, np.clip(m['glow'], 0, 1)) if m['emissive'] is None else c
        if 'colour' in l: c = draw.linear(np.array(l['colour'], float))
        return c, float(l.get('metal', metal)), float(np.clip(l.get('smooth', smooth) * l.get('smoothScale', 1), 0, 1))

    def palette_size(self):
        n = 2
        while n * n < len(self.table): n *= 2
        return n

    def make(self, folder):
        """Writes every picture, equal ones once."""
        jobs = [(n, i) for n, i in self.pictures.items()]
        same, seen, sizes = {}, {}, {}
        for name in self.names:
            if name == self.palette: maps = self.draw_palette()
            else: maps = self.draw_textured(name, self.s.model.materials[self.pictures[name]])
            for kind, a in list(zip(('color', 'mask', 'normal'), maps)) + list(self.finishes.pop(name, {}).items()):
                key = hashlib.sha1(a.tobytes() + str(a.shape).encode()).hexdigest()
                full = name + '_' + kind if kind in ('color', 'mask', 'normal') else kind
                if (full.endswith('_color'), key) in seen: same[full] = seen[full.endswith('_color'), key]; continue
                seen[full.endswith('_color'), key] = full
                gf.write_png(os.path.join(folder, full + '.png'), a)
                sizes[full] = a.shape[1], a.shape[0]
        if same:
            with open(os.path.join(folder, 'same.txt'), 'w', newline='\r\n') as f: f.write(''.join('%s = %s\n' % k for k in sorted(same.items())))
        return sizes

    def draw_palette(self):
        n = self.palette_size()
        c, m = np.zeros((n * n, 4), np.uint8), np.zeros((n * n, 4), np.uint8)
        c[:] = (128, 128, 128, 255)
        m[:] = (0, 255, 0, 80)
        for i, k in enumerate(self.table): c[i, :3], m[i, 0], m[i, 3] = k[:3], k[3], k[4]
        big = lambda a: a.reshape(n, n, 4).repeat(CELL, 0).repeat(CELL, 1)
        return big(c)[..., :3], big(m), flat_normal()

    def draw_textured(self, name, m):
        l = self.line(m)
        first = next((m[k] for k in ('base', 'mr', 'normal') if m[k] is not None), None)
        size = self.s.model.image(first).shape[1::-1] if l.get('paint') else None

        def img(k):
            a = self.s.model.image(m[k])
            for spot in l.get('paint', []):
                if k in spot.get('pictures', (k,)): a = paint_over(a, spot, size, k != 'normal')
            a = cut(a, m.get('cut'))
            if l.get('pad'): a = pad(a, covered(self.s.uv, self.s.tris[self.s.keep & (self.s.material == m['index'])], a.shape[1], a.shape[0]))
            return a.repeat(l['enlarge'], 0).repeat(l['enlarge'], 1) if 'enlarge' in l else a
        most = min(self.most, l.get('size', self.most))
        base, mr, nor, occ = [img(k) if m[k] is not None else None for k in ('base', 'mr', 'normal', 'occlusion')]
        glow = img('emissive') if m['emissive'] is not None and m['glow'].max() > 0 and l.get('glow', True) else None
        # colour
        fit = lambda a, top: gf.resize(a, power(a.shape[1], top), power(a.shape[0], top))
        c = fit(base, most)[..., :3] if base is not None else np.full((32, 32, 3), 255, np.uint8)
        lin, metal, smooth = draw.linear(c / np.float32(255)) * m['colour'][:3].astype(np.float32), None, None
        top = min(most, self.r.get('maskTexture', max(1024, most // 2)))
        if m['specular'] is not None:
            g = gf.resize(mr, c.shape[1], c.shape[0]) if mr is not None else np.full(c.shape[:2] + (4,), 255, np.uint8)
            lin, metal, smooth = from_specular(lin, draw.linear(g[..., :3] / np.float32(255)) * m['specular'], g[..., 3] / 255 * m['gloss'])
            metal, smooth = np.broadcast_to(metal, lin.shape[:2]), np.broadcast_to(smooth, lin.shape[:2])
        if glow is not None: lin = np.maximum(lin, draw.linear(gf.resize(glow, c.shape[1], c.shape[0])[..., :3] / np.float32(255)) * np.clip(m['glow'], 0, 1))
        if 'colour' in l: lin = lin * draw.linear(np.array(l['colour'], float))
        if 'bright' in l: lin = lin * l['bright']
        colour = byte(srgb(lin))
        # mask: red = metal, green = occlusion, blue = nothing, alpha = smoothness
        if metal is None:
            g = fit(mr, top) if mr is not None else np.full((32, 32, 4), 255, np.uint8)
            metal, smooth = g[..., 2] / 255 * m['metal'], 1 - g[..., 1] / 255 * m['rough']
        h, w = metal.shape
        if occ is not None:
            o = fit(occ, top)
            if o.shape[0] * o.shape[1] > h * w: h, w = o.shape[:2]
        mask = np.zeros((h, w, 4), np.uint8)
        put = lambda a: gf.resize(np.ascontiguousarray(byte(a)[..., None]), w, h)[..., 0]
        mask[..., 0] = put(metal) if 'metal' not in l else int(l['metal'] * 255)
        mask[..., 1] = 255 if occ is None else byte(1 + (gf.resize(o, w, h)[..., 0] / 255.0 - 1) * m['occlusion_strength'])
        mask[..., 3] = put(np.clip((smooth if 'smooth' not in l else np.full_like(np.asarray(smooth, float), l['smooth'])) * l.get('smoothScale', 1), 0, 1))
        self.finishes[name] = {}
        for other, f in l.get('finishes', {}).items():
            a, b = painted(colour, mask, f)
            if not l.get('keepSize'): a, b = shrink(a, 2.5), shrink(b, 5.0)
            self.finishes[name].update({other + '_color': a, other + '_mask': b})
        # normal: x in alpha, y (up) in green, the rest white, which is how the game's shader unpacks a compressed one
        if nor is None: packed = flat_normal()
        else:
            a = nor.copy()
            a = np.stack([np.full_like(a[..., 0], 255), a[..., 1], np.full_like(a[..., 0], 255), a[..., 0]], -1)
            if m['normal'] not in self.up:               # judged on the whole picture, also for a piece of it
                whole = self.s.model.image(m['normal'])
                self.up[m['normal']] = checks.green(np.stack([whole[..., 1]] * 3 + [whole[..., 0]], -1))
            up = self.up[m['normal']]
            turn = l.get('flipGreen', up < -0.05)
            if turn: a[..., 1] = 255 - a[..., 1]
            self.notes.append('%s: normal map %s (%+.2f)%s' % (name, 'has green up' if up > 0.05 else 'has green down' if up < -0.05 else 'is too plain to tell which way green goes', up, ', turned over' if turn else ''))
            k = m['normal_scale'] * l.get('normal', 1)
            a = fit(a, most)
            if abs(k - 1) > 0.01:
                xy = (a[..., [3, 1]] / 127.5 - 1) * k
                xy /= np.maximum(1, np.linalg.norm(xy, axis=-1, keepdims=True))
                a[..., 3], a[..., 1] = byte(xy[..., 0] / 2 + 0.5), byte(xy[..., 1] / 2 + 0.5)
            packed = a
        if not (l.get('keepSize') or 'enlarge' in l): colour, mask, packed = shrink(colour, 2.5), shrink(mask, 5.0), shrink(packed, 2.5)
        return colour, mask, packed


def painted(colour, mask, f):
    """Pictures of a finish: the plain grey or black surface gets another paint; bright scratches, brass and coloured marks stay as they are."""
    lin = draw.linear(colour[..., :3] / np.float32(255))
    step = lambda x, a, b: np.clip((x - a) / (b - a), 0, 1)
    lum, most = lin.mean(-1), lin.max(-1)
    level = f.get('level', 0.03)
    stay = np.maximum(step(lum, level * 2.5, level * 6), step((most - lin.min(-1)) / np.maximum(most, 1e-6), 0.35, 0.55) * step(lum, level * 0.5, level))[..., None]
    paint = draw.linear(np.array(f['colour'], float)) * (np.clip(lum / level, 0.15, 2.5) ** f.get('detail', 0.6))[..., None]
    out, h, w = mask.copy(), *mask.shape[:2]
    share = gf.resize(byte(stay), w, h)[..., 0] / 255.0
    for k, v in ((0, f.get('metal')), (3, f.get('smooth'))):
        if v is not None: out[..., k] = byte(v * (1 - share) + mask[..., k] / 255.0 * share)
    return byte(srgb(paint * (1 - stay) + lin * stay)), out


def cut(a, part):
    """A piece of a picture: [left, top, right, bottom] in shares of it."""
    if part is None: return a
    h, w = a.shape[:2]
    x0, y0, x1, y1 = [int(round(v * n)) for v, n in zip(part, (w, h, w, h))]
    return a[y0:max(y1, y0 + 1), x0:max(x1, x0 + 1)]


def covered(uv, tris, w, h):
    """Which pixels of a picture (row 0 = top) the triangles use."""
    t = uv[tris]
    t = (t - np.floor(t.min(1, keepdims=True) + 1e-6)) * [w, h]
    m = draw.raster(t, np.zeros(t.shape[:2]), w, h)[0] >= 0
    t = t * 0.9 + t.mean(1, keepdims=True) * 0.1         # slivers narrower than a pixel: just inside their edges
    e = np.concatenate([t[:, [0, 1]], t[:, [1, 2]], t[:, [2, 0]]])
    for k in np.linspace(0.02, 0.98, 25):
        q = (e[:, 0] * (1 - k) + e[:, 1] * k).astype(int)
        m[np.clip(q[:, 1], 0, h - 1) * w + np.clip(q[:, 0], 0, w - 1)] = True
    return m.reshape(h, w)[::-1]


def pad(a, used):
    """Fills the unused rest from smaller and smaller copies of what is used: then the small copies, which are seen from afar, keep the colours."""
    c, m = a.astype(np.float32) * used[..., None], used.astype(np.float32)[..., None]
    steps = [(c, m)]
    while max(steps[-1][0].shape[:2]) > 1:
        c, m = [np.pad(x, ((0, x.shape[0] % 2), (0, x.shape[1] % 2), (0, 0))) for x in steps[-1]]
        half = lambda x: x[::2, ::2] + x[1::2, ::2] + x[::2, 1::2] + x[1::2, 1::2]
        steps.append((half(c), half(m)))
    out = steps[-1][0] / np.maximum(steps[-1][1], 1e-9)
    for c, m in reversed(steps[:-1]):
        up = out.repeat(2, 0).repeat(2, 1)[:c.shape[0], :c.shape[1]]
        out = np.where(m > 0, c / np.maximum(m, 1e-9), up)
    return np.where(used[..., None], a, (out + 0.5).astype(a.dtype))


def paint_over(a, spot, size, grain=True):
    """Hides an emblem: the spot is filled smoothly from its rim, with the grain found there, or with what lies around the place "from".
    Places count from the top left corner, in shares of the picture or, above 1, in pixels of a picture of this size."""
    h, w = a.shape[:2]
    share = lambda v: [x / n if max(v) > 1 else x for x, n in zip(v, size * 2)]
    if 'box' in spot: x0, y0, x1, y1 = share(spot['box'])
    else:
        (x, y), q = share(spot['at']), spot['radius']
        q = (q / size[0], q / size[1]) if q > 1 else (q, q * size[0] / size[1])
        x0, y0, x1, y1 = x - q[0], y - q[1], x + q[0], y + q[1]
    cx, cy, rx, ry = (x0 + x1) / 2 * w, (y0 + y1) / 2 * h, (x1 - x0) / 2 * w, (y1 - y0) / 2 * h
    soft, edge = max(1.5, spot.get('soft', 0.08) * min(rx, ry)), max(5, 0.25 * min(rx, ry))
    l, o, r, u = [int(np.clip(v, 0, n)) for v, n in ((cx - rx - edge, w), (cy - ry - edge, h), (cx + rx + edge + 1, w), (cy + ry + edge + 1, h))]
    y, x = np.mgrid[o:u, l:r] + 0.5
    if 'box' in spot: out = np.maximum(np.abs(x - cx) - rx, np.abs(y - cy) - ry)
    else: out = (np.hypot((x - cx) / rx, (y - cy) / ry) - 1) * min(rx, ry)
    old = a[o:u, l:r].astype(np.float32)
    if 'from' in spot:
        fx, fy = share(spot['from'])
        new = a[np.clip((y + fy * h - cy).astype(int), 0, h - 1), np.clip((x + fx * w - cx).astype(int), 0, w - 1)].astype(np.float32)
    else:
        luck = np.random.default_rng(0)
        rim = np.argwhere((out > soft / 2) & (out < edge))
        some = rim[luck.permutation(len(rim))[:240]]
        # each rim point stands for its small neighbourhood, so that one scratch does not draw a streak
        near = np.stack([np.median(old[max(0, i - 2):i + 3, max(0, j - 2):j + 3].reshape(-1, old.shape[2]), 0) for i, j in some])
        new = np.empty_like(old)
        for i in range(len(old)):
            d = (some[:, 0] - i) ** 2 + (some[:, 1][None] - np.arange(old.shape[1])[:, None]) ** 2
            k = 1 / (d + 4.0) ** 1.5
            new[i] = k @ near / k.sum(1, keepdims=True)
        if grain:
            g = (old - new)[rim[:, 0], rim[:, 1]]
            far = np.abs(g).sum(1)
            g = g[far <= np.percentile(far, 85)]
            new += g[luck.integers(0, len(g), old.shape[:2])]
    k = np.clip(0.5 - out / soft, 0, 1)[..., None]
    a = a.copy()
    a[o:u, l:r] = np.clip(new * k + old * (1 - k) + 0.5, 0, 255).astype(np.uint8)
    return a


def undress(s, model, lines):
    """Chosen pieces get a material of their own, with their own piece of the pictures: then a finish can colour the steel and leave the wood alone."""
    for name, pick in lines.items():
        mine = s.pick(pick) & s.keep
        for i in np.unique(s.material[mine]):
            t = mine & (s.material == i)
            m = dict(model.materials[i], name=name, own=name, index=len(model.materials))
            used, back = np.unique(s.tris[t], return_inverse=True)
            uv = s.uv[used]
            uv = uv - np.floor(uv.min(0) + 1e-6)
            pic = next((model.image(m[k]) for k in ('base', 'mr', 'normal') if m[k] is not None), None)
            if pic is not None and uv.max() <= 1 + 1e-6 and 'cut' not in m:
                part = []
                for lo, hi, n in ((uv[:, 0].min(), uv[:, 0].max(), pic.shape[1]), (1 - uv[:, 1].max(), 1 - uv[:, 1].min(), pic.shape[0])):
                    need, size = (hi - lo) * n + 8, 32
                    while size < need: size *= 2
                    a = 0 if size >= n else int(np.clip(round((lo + hi) / 2 * n - size / 2), 0, n - size)) // 4 * 4
                    part.append((a / n, min(1.0, (a + size) / n)))
                (u0, u1), (v0, v1) = part
                m['cut'] = u0, v0, u1, v1
                uv = np.stack([(uv[:, 0] - u0) / (u1 - u0), 1 - (1 - uv[:, 1] - v0) / (v1 - v0)], 1)
            model.materials.append(m)
            first = len(s.pos)                           # their own corners, as a neighbour may share one
            s.pos, s.nor, s.uv, s.colour = [np.concatenate([a, b]) for a, b in ((s.pos, s.pos[used]), (s.nor, s.nor[used]), (s.uv, uv), (s.colour, s.colour[used]))]
            s.tris[t] = back.reshape(-1, 3) + first
            s.material[t] = m['index']


def flat_normal(): return np.tile(np.array([255, 128, 255, 128], np.uint8), (32, 32, 1))


def from_specular(diffuse, specular, gloss):
    """Khronos' own way from specular/glossiness to metal/rough. Linear values."""
    d, s = np.asarray(diffuse, float), np.asarray(specular, float)
    light = lambda c: np.sqrt((c * c * [0.299, 0.587, 0.114]).sum(-1))
    one = 1 - s.max(-1)
    a, b, c = 0.04, light(d) * one / 0.96 + light(s) - 0.08, 0.04 - light(s)
    metal = np.where(light(s) < 0.04, 0, np.clip((-b + np.sqrt(np.maximum(0, b * b - 4 * a * c))) / (2 * a), 0, 1))
    m = metal[..., None]
    from_d = d * one[..., None] / 0.96 / np.maximum(1 - m, 1e-4)
    from_s = (s - 0.04 * (1 - m)) / np.maximum(m, 1e-4)
    return np.clip(from_d * (1 - m * m) + from_s * m * m, 0, 1), metal, np.asarray(gloss, float)


# ---- added shapes

def lathe(profile, sides):
    """A body of revolution about z from [z, radius] points, from the back to the front. Sharp where the profile turns more than about 20 degrees."""
    p = np.array(profile, float)
    pos, nor, tris = [], [], []
    d = np.diff(p, axis=0)
    n = np.stack([-d[:, 1], d[:, 0]], 1)
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-12)     # (along z, outwards)
    a = np.linspace(0, 2 * np.pi, sides + 1)
    ring = np.stack([np.cos(a), np.sin(a)], 1)
    count = 0
    for i in range(len(d)):
        for j, k in ((i, i - 1), (i + 1, i + 1)):
            m = n[i] + n[k] if 0 <= k < len(d) and n[i] @ n[k] > 0.93 else n[i]
            m = m / np.linalg.norm(m)
            pos.append(np.column_stack([ring * p[j, 1], np.full(sides + 1, p[j, 0])]))
            nor.append(np.column_stack([ring * m[1], np.full(sides + 1, m[0])]))
        q = count + np.arange(sides)
        r = q + sides + 1
        if p[i, 1] > 1e-9: tris.append(np.stack([q, q + 1, r], 1))
        if p[i + 1, 1] > 1e-9: tris.append(np.stack([q + 1, r + 1, r], 1))
        count += 2 * (sides + 1)
    return np.concatenate(pos), np.concatenate(nor), np.concatenate(tris)


def box(size):
    pos, nor, tris = [], [], []
    for k in range(3):
        for s in (-1, 1):
            n, u, v = np.zeros(3), np.zeros(3), np.zeros(3)
            n[k], u[(k + 1) % 3], v[(k + 2) % 3] = s, 1, s
            c = len(tris) * 4
            pos += [n - u - v, n + u - v, n + u + v, n - u + v]
            nor += [n] * 4
            tris.append([[c, c + 1, c + 2], [c, c + 2, c + 3]])
    return np.array(pos) * np.array(size, float) / 2, np.array(nor), np.concatenate(tris)


def soft_box(size, bevel):
    """A box with broken edges: the bevels carry the normals of both sides, so that they catch the light like a round edge."""
    pos, nor, tris = [], [], []
    h = np.array(size, float) / 2
    at = lambda s, k: 3 * ((s[0] > 0) * 4 + (s[1] > 0) * 2 + (s[2] > 0)) + k       # the corner that lies on side k
    for s in np.array([[x, y, z] for x in (-1, 1) for y in (-1, 1) for z in (-1, 1)]):
        for k in range(3):
            n = np.zeros(3)
            n[k] = s[k]
            pos.append(s * (h - bevel) + n * bevel)
            nor.append(n)
        tris.append([at(s, 0), at(s, 1), at(s, 2)])
    for k in range(3):
        u, v = (k + 1) % 3, (k + 2) % 3
        for a, b in ((-1, -1), (-1, 1), (1, -1), (1, 1)):
            s, e = np.zeros(3), np.zeros(3)
            s[k] = e[k] = 1
            s[u], s[v], e[u], e[v] = a, b, a, b
            e[k] = -1                                                        # edge along k, between the sides u and v
            tris += [[at(s, u), at(e, u), at(e, v)], [at(s, u), at(e, v), at(s, v)]]
        for a in (-1, 1):
            c = []
            for b, d in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
                s = np.zeros(3)
                s[k], s[u], s[v] = a, b, d
                c.append(at(s, k))
            tris += [[c[0], c[1], c[2]], [c[0], c[2], c[3]]]
    return np.array(pos), np.array(nor), np.array(tris)


def added(line):
    """A shape of the recipe's "add" list: lathe or box, moved and turned into place. Corner order follows the normals (= Unity's)."""
    pos, nor, tris = lathe(line['lathe'], line.get('sides', 24)) if 'lathe' in line else soft_box(line['box'], line['bevel']) if line.get('bevel') else box(line['box'])
    flip = (np.cross(pos[tris[:, 1]] - pos[tris[:, 0]], pos[tris[:, 2]] - pos[tris[:, 0]]) * nor[tris].sum(1)).sum(1) < 0
    tris[flip] = tris[flip][:, ::-1]
    out = []
    for at in line.get('at', [0, 0, 0]) if isinstance(line.get('at', [0])[0], list) else [line.get('at', [0, 0, 0])]:
        T = rc.euler(line.get('turn', [0, 0, 0]))
        out.append((pos @ T.T + at, nor @ T.T, tris))
    return out


# ---- putting it together

def merge(pos, nor, uv, tris):
    """Equal vertices become one; unused ones go."""
    used, t = np.unique(tris, return_inverse=True)
    key = np.round(np.concatenate([pos[used] * 1e6, nor[used] * 1e3, uv[used] * 1e5], 1)).astype(np.int64)
    _, first, back = np.unique(key, axis=0, return_index=True, return_inverse=True)
    order = np.argsort(first)                            # keeps the file's order
    rank = np.empty_like(order)
    rank[order] = np.arange(len(order))
    keep = used[first[order]]
    t = rank[back.reshape(-1)][t.reshape(-1)].reshape(-1, 3)
    t = t[(t[:, 0] != t[:, 1]) & (t[:, 1] != t[:, 2]) & (t[:, 0] != t[:, 2])]
    return pos[keep], nor[keep], uv[keep], t


def convert(r, out=None, quiet=False):
    say = (lambda *a: None) if quiet else print
    start = time.time()
    path = rc.source(r)
    pose = r.get('pose', {})
    model = glb.Model(path, pose.get('animation'), pose.get('time', 0.0)) if path else Nothing()
    s = rc.Surface(model)
    if path: s.place(r)
    plan = s.parts(r) if path else [(p, np.zeros(0, bool)) for p in r.get('parts', [])]
    if path and r.get('ownMaterial'): undress(s, model, r['ownMaterial'])
    skins = Skins(r, s)
    shapes = r.get('add', [])
    for a in shapes:                                     # a made shape may wear a copy of a picture that is there, tinted under "materials"
        like = a.get('like', {})
        if 'of' in like and not any(m['name'] == like['material'] for m in model.materials):
            m = next(m for m in model.materials if m['name'] == like['of'])
            model.materials.append(dict(m, name=like['material'], own=like['material'], index=len(model.materials)))
        if 'of' in like: skins.of(next(m['index'] for m in model.materials if m['name'] == like['material']))
    for name in [a['part'] for a in shapes]:
        if name not in [p['name'] for p, _ in plan]: plan.append(({'name': name}, np.zeros(len(s.tris), bool)))
    if not any(m.any() for _, m in plan) and not shapes: raise ValueError(r['id'] + ': nothing left to convert')

    # see-through and cut-out pictures: what nobody would see goes
    if path:
        gone = clear(s, model)
        if gone.any(): say('  %d triangles of invisible picture left out' % (gone & s.keep).sum())
        plan = [(p, m & ~gone) for p, m in plan]

    # materials without pictures share one small palette
    plain = np.array([not skins.textured(m) for m in model.materials] or [False])[s.material] if path else np.zeros(0, bool)
    cells = np.zeros(len(s.tris), int)
    for i in np.unique(s.material[plain & s.keep]):
        m = model.materials[i]
        c, metal, smooth = skins.paint_of(m)
        mine = plain & (s.material == i)
        face = s.colour[s.tris[mine]].mean(1)
        if m['base'] is not None and 'colour' not in skins.line(m):      # a picture of plain patches: each triangle takes the one in its middle
            a, u = cut(model.image(m['base']), m.get('cut')), s.uv[s.tris[mine]].mean(1) % 1
            face = face * draw.linear(a[np.minimum(a.shape[0] - 1, ((1 - u[:, 1]) * a.shape[0]).astype(int)), np.minimum(a.shape[1] - 1, (u[:, 0] * a.shape[1]).astype(int)), :3] / np.float32(255))
        if (face > 0.999).all(): cells[mine] = skins.cell(c, metal, smooth)
        else:                                            # colours painted on the corners or in a picture: one per triangle, in steps when there are many
            for steps in (255, 24):
                q, back = np.unique(np.round(srgb(face) * steps).astype(int), axis=0, return_inverse=True)
                if len(q) <= 64: break
            cells[mine] = np.array([skins.cell(draw.linear(k / steps) * c, metal, smooth) for k in q])[back.reshape(-1)]
    added_cells = [None if 'like' in a else skins.cell(draw.linear(np.array(a.get('colour', [0.5, 0.5, 0.5]), float)), a.get('metal', 0), a.get('smooth', 0.4)) for a in shapes]
    if skins.table: skins.palette = r['id'] + 'Palette'
    size = np.ptp(np.concatenate([s.pos, [[0, 0, 0], [1e-3] * 3]]), 0).max()

    def lay(pos, cell):
        """UVs inside a colour's square. They follow the shape a little, so that Unity can work out tangents."""
        n = skins.palette_size()
        k = np.stack([pos[:, 0] + 0.618 * pos[:, 2], pos[:, 1] + 0.382 * pos[:, 2]], 1) / max(size, 1e-3)
        return np.stack([(cell % n + 0.5 + np.clip(k[:, 0], -1, 1) * 0.2) / n, 1 - (cell // n + 0.5 - np.clip(k[:, 1], -1, 1) * 0.2) / n], 1)

    lefthanded = path and np.linalg.det(s.M) < 0
    gun, thin = gf.Gun(), {}
    for p, mask in plan:
        groups = {}
        for i in np.unique(s.material[mask]) if path else []:
            of = skins.of(i)
            m = mask & (s.material == i)
            t = s.tris[m]
            if lefthanded: t = t[:, ::-1]                # mirrored numbers: the corners run the other way round
            pos, nor, uv = s.pos, s.nor, s.uv
            if p.get('hollow'):                          # nothing may stand in this tube along z: what is inside goes, what reaches in ends at its wall
                x, y, wide = p['hollow']
                away = pos[:, :2] - [x, y]
                far = np.hypot(away[:, 0], away[:, 1])
                t = t[(far[t] >= wide).any(1)]
                pos = pos.copy()
                pos[:, :2] = np.where((far < wide)[:, None], [x, y] + away * (wide / np.maximum(far, 1e-9))[:, None], pos[:, :2])
            if p.get('flip'): t, nor = t[:, ::-1], -nor  # a lump that is inside out
            if p.get('flat'):                            # the file's normals are no good: every triangle gets its own
                pos, uv = pos[t.ravel()], uv[t.ravel()]
                n = np.cross(pos[1::3] - pos[::3], pos[2::3] - pos[::3])
                nor, t = (n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-20)).repeat(3, 0), np.arange(t.size).reshape(-1, 3)
            if of is None:                               # every corner its own, as neighbours may have other colours
                of = skins.index(skins.palette)
                pos, nor = pos[t.ravel()], nor[t.ravel()]
                uv, t = lay(pos, np.repeat(cells[m], 3)), np.arange(t.size).reshape(-1, 3)
            groups.setdefault(of, []).append((pos, nor, uv, t))
            if p.get('twoSided'): groups[of].append((pos, -nor, uv, t[:, ::-1]))      # the game draws front faces only
        for a, cell in zip(shapes, added_cells):
            if a['part'] != p['name']: continue
            for pos, nor, t in added(a):
                if cell is None:                         # wears one spot of a picture that is there anyway
                    of = skins.index(a['like']['material'])
                    uv = np.asarray(a['like']['uv'], float) + np.stack([pos[:, 0] + 0.618 * pos[:, 2], pos[:, 1] + 0.382 * pos[:, 2]], 1) * a['like'].get('spread', 0.05)
                else: of, uv = skins.index(skins.palette), lay(pos, np.full(len(pos), cell))
                groups.setdefault(of, []).append((pos, nor, uv, t))
        if 'wears' in p and groups: groups = {skins.index(p['wears']): [x for g in groups.values() for x in g]}
        if not groups:
            say('  ! part %s is empty and was left out' % p['name'])
            continue
        allp, alln, allu, subs, n = [], [], [], [], 0
        for of in groups:
            tt = []
            for pos, nor, uv, t in groups[of]:
                pos, nor, uv, t = merge(pos, nor, uv, t)
                allp.append(pos); alln.append(nor); allu.append(uv); tt.append(t + n)
                n += len(pos)
            subs.append((of, np.concatenate(tt)))
        pos, nor, uv = np.concatenate(allp), np.concatenate(alln), np.concatenate(allu)
        lo, hi = pos.min(0), pos.max(0)
        pivot = p.get('pivot', [0, 0, 0])
        if pivot == 'middle': pivot = (lo + hi) / 2
        elif isinstance(pivot, dict):
            if rc.given(pivot): pivot = np.mean(s.bounds(s.pick(pivot)), 0)
            else:
                say('  ! part %s has no pivot yet: its own middle is used' % p['name'])
                pivot = (lo + hi) / 2
        pivot = np.array([m if v is None else v for v, m in zip(pivot, (lo + hi) / 2)], float)      # null: the middle on that axis
        if 'scale' in p or 'turn' in p:
            T = rc.euler(p.get('turn', [0, 0, 0]))
            k = np.ones(3) * p.get('scale', 1)           # one number, or one for each axis
            pos, nor = (pos - pivot) * k @ T.T + pivot, nor / k @ T.T
        if 'shift' in p: pos, pivot = pos + p['shift'], pivot + np.array(p['shift'], float)
        part = gf.Part(p['name'], pivot, pos - pivot, nor / np.maximum(np.linalg.norm(nor, axis=1, keepdims=True), 1e-20), uv, subs)
        gun.parts.append(part)
        if 'triangles' in p: thin[part.name] = p['triangles']
    gun.materials = skins.names
    total = sum(p.triangles for p in gun.parts)
    if 'triangles' in r and total > r['triangles']:
        rest = sum(p.triangles for p in gun.parts if p.name not in thin)
        room = max(0.05, (r['triangles'] - sum(thin.values())) / max(1, rest))
        for p in gun.parts: thin.setdefault(p.name, int(p.triangles * min(1, room)))
    if thin: decimate(gun, thin)

    # the folder is laid out like the mod's own: guns beside each other, everything else in props
    folder = out or os.path.join(rc.models(), 'out', *{'gun': [], 'picture': ['pictures']}.get(r.get('kind'), ['props']), r['id'])
    os.makedirs(folder, exist_ok=True)
    for f in os.listdir(folder):                         # leftovers of an earlier try
        if f.endswith(('.gun', '.bc', 'same.txt')) or re.search('_(color|mask|normal)[.]png$', f): os.remove(os.path.join(folder, f))
    sizes = skins.make(folder)
    file = os.path.join(folder, r['id'] + '.gun')
    gf.write_gun(file, gun)
    report(r, s, gun, file, skins, sizes, say, start)
    return folder


class Nothing:
    pieces, materials = [], []


def clear(s, model):
    """Triangles that lie wholly in the see-through part of a cut-out picture."""
    gone = np.zeros(len(s.tris), bool)
    for i, m in enumerate(model.materials):
        mine = np.flatnonzero(s.material == i)
        if m['alpha'] == 'OPAQUE' or m['base'] is None or not len(mine): continue
        a = cut(model.image(m['base']), m.get('cut'))[::-1, :, 3]
        if a.min() > 250: continue
        u = s.uv[s.tris[mine]]
        seen = np.zeros(len(mine), bool)
        for k in ((1, 1, 1), (4, 1, 1), (1, 4, 1), (1, 1, 4), (1, 1, 0), (0, 1, 1), (1, 0, 1), (9, 1, 1), (1, 9, 1), (1, 1, 9)):
            p = (u * (np.array(k) / sum(k))[:, None]).sum(1) % 1
            seen |= a[np.minimum(a.shape[0] - 1, (p[:, 1] * a.shape[0]).astype(int)), np.minimum(a.shape[1] - 1, (p[:, 0] * a.shape[1]).astype(int))] > (m['cutoff'] * 255 if m['alpha'] == 'MASK' else 12)
        gone[mine[~seen]] = True
    return gone


def decimate(gun, thin):
    """Blender thins parts out; normals are taken from the full shape."""
    at = tempfile.mkdtemp(prefix='birdshunting-')
    try:
        a, b = os.path.join(at, 'full.gun'), os.path.join(at, 'thin.gun')
        gf.write_gun(a, gun)
        script = os.path.join(_here, 'thin.py')
        r = subprocess.run([glb.blender(), '-b', '--factory-startup', '--python-exit-code', '1', '--python', script, '--', a, b, json.dumps(thin)], capture_output=True, text=True)
        if not os.path.exists(b): raise RuntimeError('thinning out failed:\n' + (r.stdout + r.stderr)[-3000:])
        gun.parts = gf.read_gun(b).parts
    finally: shutil.rmtree(at, ignore_errors=True)


def report(r, s, gun, file, skins, sizes, say, start):
    again = gf.read_gun(file)
    if gf.gun_bytes(again) != gf.gun_bytes(gun): raise RuntimeError('the file does not read back as it was written')
    say('%s: %d parts, %d triangles, %.1f MB, %.1f s' % (file, len(gun.parts), sum(p.triangles for p in gun.parts), os.path.getsize(file) / 1e6, time.time() - start))
    lo, hi = np.full(3, 1e9), np.full(3, -1e9)
    wrong = ['the recipe does not say yet where the %s is' % k for k in getattr(s, 'todo', [])]
    for p in again.parts:
        w = p.pos + p.pivot
        l, h = w.min(0), w.max(0)
        lo, hi = np.minimum(lo, l), np.maximum(hi, h)
        t = np.concatenate([t for _, t in p.subs])
        bad = checks.winding(p.pos, p.nor, t)
        if not (np.isfinite(p.pos).all() and np.isfinite(p.nor).all() and np.isfinite(p.uv).all()): wrong.append(p.name + ': broken numbers')
        if bad > 0.02: wrong.append('%s: %.0f%% of the surface faces inwards' % (p.name, bad * 100))
        say('  %-20s %6d tris  pivot %s  x %+.3f..%+.3f  y %+.3f..%+.3f  z %+.3f..%+.3f  %s' % (p.name, p.triangles, ' '.join('%+.3f' % v for v in p.pivot), l[0], h[0], l[1], h[1], l[2], h[2], ' '.join(gun.materials[m] for m, _ in p.subs)))
    say('  size  %.3f wide  %.3f high  %.3f long (metres)' % tuple(hi - lo))
    for name, i in (('width', 0), ('height', 1), ('length', 2)):
        want = r.get('expect', {}).get(name)
        if want and not 0.8 < (hi - lo)[i] / want < 1.25: wrong.append('%s is %.3f m, the real one %.3f m' % (name, (hi - lo)[i], want))
    say('  pictures  ' + '  '.join('%s %dx%d' % (k, *v) for k, v in sizes.items()))
    for n in skins.notes: say('  ' + n)
    for m in s.model.materials if s.model.materials else []:
        if m['alpha'] == 'BLEND' or m['see_through']:
            if (s.keep & (s.material == m['index'])).any(): wrong.append('material %s was see-through; the mod draws it solid (paint it dark or drop it)' % m['name'])
        if m['other_uv'] and (s.keep & (s.material == m['index'])).any(): wrong.append('material %s: %s lies on another UV set and was left out' % (m['name'], ', '.join(m['other_uv'])))
    for w in wrong: say('  ! ' + w)


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument('ids', nargs='*')
    a.add_argument('--all', action='store_true')
    a.add_argument('--out', help='folder for the result (one id only)')
    a = a.parse_args(sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else None)
    ids = a.ids
    if a.all:
        for f in sorted(os.listdir(os.path.join(rc.HERE, 'recipes'))):
            if not f.endswith('.json') or f == 'pictures.json': continue
            try: rc.source(rc.load(f[:-5]))
            except FileNotFoundError: continue
            ids.append(f[:-5])
    if len(ids) > 1:                                     # each in its own process, all at once
        work = [(i, subprocess.Popen([glb.python(), '-I', os.path.abspath(__file__), i], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)) for i in ids]
        bad = 0
        for i, p in work:
            print(p.communicate()[0].rstrip())
            bad += p.returncode != 0
        sys.exit(1 if bad else 0)
    for i in ids: convert(rc.load(i), a.out)


if __name__ == '__main__': main()
