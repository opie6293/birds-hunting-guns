"""Draws converted guns without the game and without Blender. The light is the one of Icons.cs (and so of every icon.png);
Scene.render can add normal maps and occlusion, which the game has and the small icon leaves out."""
import os
import numpy as np
import gunfile as gf

SKY = np.array([0.75, 0.80, 0.90], np.float32)
LAMPS = np.array([[-0.8138, 0.5, -0.2962], [0.7198, 0.6428, -0.2620]], np.float32)
POWER = (5.0, 1.6)
# Icons.cs looks from the gun's left. These are its lamps seen from that camera: right, up, towards the eye.
LAMPS_VIEW = np.stack([-LAMPS[:, 2], LAMPS[:, 1], -LAMPS[:, 0]], 1)


def linear(c):
    c = np.asarray(c, np.float32)
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4).astype(np.float32)


def screen(f):
    f = np.where(f > 0.5, 1 - 0.5 * np.exp(1 - 2 * np.maximum(f, 0.5)), f)
    f = np.clip(f, 0, 1)
    return np.where(f <= 0.0031308, f * 12.92, 1.055 * np.maximum(f, 1e-9) ** (1 / 2.4) - 0.055).astype(np.float32)


class Sheet:
    """A material's pictures as the shader sees them. Row 0 = bottom (v = 0)."""
    def __init__(self, colour, mask=None, normal=None):
        up = lambda a: a[::-1]
        self.colour = linear(up(colour[..., :3]) / np.float32(255))
        h, w = self.colour.shape[:2]
        if mask is None: mask = np.full((1, 1, 4), (0, 255, 0, 110), np.uint8)
        pick = lambda a: up(a)[np.arange(h) * a.shape[0] // h][:, np.arange(w) * a.shape[1] // w]
        m = pick(mask)
        self.metal, self.occlusion, self.smooth = m[..., 0] / np.float32(255), m[..., 1] / np.float32(255), m[..., 3] / np.float32(255)
        self.normal = None
        if normal is not None:
            n = up(normal).astype(np.float32)
            x, y = n[..., 3] * n[..., 0] / 255 / 127.5 - 1, n[..., 1] / 127.5 - 1
            self.normal = np.stack([x, y, np.sqrt(np.maximum(0, 1 - x * x - y * y))], -1)

    @staticmethod
    def load(folder, name, biggest=512, normals=False):
        p = [gf.picture(os.path.join(folder, name + k), biggest) for k in ('_color', '_mask', '_normal')]
        if p[0] is None: return Sheet(np.full((1, 1, 4), (200, 60, 200, 255), np.uint8))
        return Sheet(p[0], p[1], p[2] if normals else None)

    @staticmethod
    def flat(rgb, metal=0.0, smooth=0.3):
        return Sheet(np.full((1, 1, 4), [int(255 * c) for c in rgb] + [255], np.uint8), np.full((1, 1, 4), (int(metal * 255), 255, 0, int(smooth * 255)), np.uint8))


def tangents(pos, nor, uv, tris):
    """What Unity's RecalculateTangents gives: direction of +u, and the sign that makes cross(n, t) * sign point along +v."""
    t = tris.reshape(-1, 3)
    e1, e2 = pos[t[:, 1]] - pos[t[:, 0]], pos[t[:, 2]] - pos[t[:, 0]]
    d1, d2 = uv[t[:, 1]] - uv[t[:, 0]], uv[t[:, 2]] - uv[t[:, 0]]
    det = d1[:, 0] * d2[:, 1] - d2[:, 0] * d1[:, 1]
    inv = np.where(np.abs(det) > 1e-14, np.sign(det), 0)[:, None]
    u, v = (e1 * d2[:, 1:2] - e2 * d1[:, 1:2]) * inv, (e2 * d1[:, :1] - e1 * d2[:, :1]) * inv
    unit = lambda a: a / np.maximum(np.linalg.norm(a, axis=-1, keepdims=True), 1e-20)
    u, v = unit(u), unit(v)
    U, V = np.zeros_like(pos), np.zeros_like(pos)
    for k in range(3):
        for c in range(3):
            U[:, c] += np.bincount(t[:, k], u[:, c], len(pos)); V[:, c] += np.bincount(t[:, k], v[:, c], len(pos))
    T = unit(U - nor * (U * nor).sum(1, keepdims=True))
    w = np.where((np.cross(nor, T) * V).sum(1) < 0, -1, 1).astype(np.float32)
    return T.astype(np.float32), w


def raster(xy, z, w, h, chunk=3000000):
    """xy (n,3,2) in pixels from the lower left, z (n,3) away from the eye. Gives the front triangle of every pixel (-1: none) and two weights."""
    front = np.full(w * h, -1, np.int32)
    depth = np.full(w * h, 1e9, np.float32)
    wa, wb = np.zeros(w * h, np.float32), np.zeros(w * h, np.float32)
    a, b, c = xy[:, 0].astype(np.float64), xy[:, 1].astype(np.float64), xy[:, 2].astype(np.float64)
    area = (b[:, 0] - a[:, 0]) * (c[:, 1] - a[:, 1]) - (b[:, 1] - a[:, 1]) * (c[:, 0] - a[:, 0])
    lo, hi = np.ceil(xy.min(1) - 0.5).astype(np.int64), np.floor(xy.max(1) - 0.5).astype(np.int64)
    lo, hi = np.maximum(lo, 0), np.minimum(hi, [w - 1, h - 1])
    size = np.maximum(hi - lo + 1, 0)
    n = size[:, 0] * size[:, 1]
    use = np.flatnonzero((n > 0) & (np.abs(area) > 1e-9) & np.isfinite(area))
    ends = np.cumsum(n[use])
    start = 0
    while start < len(use):
        stop = max(start + 1, int(np.searchsorted(ends, (ends[start - 1] if start else 0) + chunk, 'right')))
        part = use[start:stop]
        start = stop
        k = n[part]
        t = np.repeat(part, k)
        i = np.arange(k.sum()) - np.repeat(np.cumsum(k) - k, k)
        x, y = lo[t, 0] + i % size[t, 0], lo[t, 1] + i // size[t, 0]
        px, py = x + 0.5, y + 0.5
        A, B, C, one = a[t], b[t], c[t], 1 / area[t]
        p = ((B[:, 0] - px) * (C[:, 1] - py) - (B[:, 1] - py) * (C[:, 0] - px)) * one
        q = ((C[:, 0] - px) * (A[:, 1] - py) - (C[:, 1] - py) * (A[:, 0] - px)) * one
        r = 1 - p - q
        ok = (p >= 0) & (q >= 0) & (r >= 0)
        t, p, q, r, at = t[ok], p[ok], q[ok], r[ok], (y * w + x)[ok]
        d = (p * z[t, 0] + q * z[t, 1] + r * z[t, 2]).astype(np.float32)
        ok = d < depth[at]
        t, p, q, d, at = t[ok], p[ok], q[ok], d[ok], at[ok]
        order = np.argsort(-d, kind='stable')            # the nearest is written last and stays
        at, t, p, q, d = at[order], t[order], p[order], q[order], d[order]
        front[at] = t; depth[at] = d; wa[at] = p; wb[at] = q
    return front, depth, wa, wb


class Scene:
    def __init__(self): self.lumps = []

    def add(self, pos, nor, uv, tris, sheet, tag=0):
        tris = np.asarray(tris).reshape(-1, 3)
        if len(tris): self.lumps.append((np.asarray(pos, np.float32), np.asarray(nor, np.float32), np.asarray(uv, np.float32), tris, sheet, tag))

    def add_gun(self, gun, folder, parts=None, biggest=512, normals=False, shift=(0, 0, 0), turn=None, sheets=None):
        sheets = {} if sheets is None else sheets
        for p in gun.parts:
            if parts is not None and p.name not in parts: continue
            pos, nor = p.pos + p.pivot + np.asarray(shift, np.float32), p.nor
            if turn is not None: pos, nor = pos @ np.asarray(turn, np.float32).T, nor @ np.asarray(turn, np.float32).T
            for m, t in p.subs:
                key = (folder, gun.materials[m])
                if key not in sheets: sheets[key] = Sheet.load(folder, gun.materials[m], biggest, normals)
                self.add(pos, nor, p.uv, t, sheets[key])
        return self

    def bounds(self, axes=np.eye(3)):
        lo, hi = np.full(3, 1e9), np.full(3, -1e9)
        for pos, _, _, t, _, _ in self.lumps:
            p = pos[np.unique(t)] @ np.asarray(axes).T
            lo, hi = np.minimum(lo, p.min(0)), np.maximum(hi, p.max(0))
        return lo, hi

    def render(self, view, w, h, scale, centre, fine=2, detail=True, eye=None):
        """view: rows are screen right, screen up and away from the eye, in rig space. Scale: pixels per metre. centre: what is in the
        middle, in view axes. With eye (a place in rig space) the view narrows towards it, and scale is pixels per metre at one metre. Gives premultiplied colour (screen values) + cover as floats, and which lump's tag is in front; row 0 = bottom."""
        view = np.asarray(view, np.float32)
        W, H = w * fine, h * fine
        # A mirrored view (right-handed in a left-handed world) would show the gun's text the wrong way round.
        assert np.linalg.det(view) > 0, 'view is mirrored'
        P, N, UV, T, TW, S, G = [], [], [], [], [], [], []
        for i, (pos, nor, uv, t, sheet, tag) in enumerate(self.lumps):
            P.append(pos[t]); N.append(nor[t]); UV.append(uv[t]); S.append(np.full(len(t), i, np.int32)); G.append(np.full(len(t), tag, np.int32))
            if detail and sheet.normal is not None:
                a, b = tangents(pos, nor, uv, t)
                T.append(a[t]); TW.append(b[t])
            else: T.append(np.zeros_like(pos[t])); TW.append(np.ones(t.shape, np.float32))
        P, N, UV, T, TW, S, G = map(np.concatenate, (P, N, UV, T, TW, S, G))
        v = P @ view.T
        if eye is None: xy = v[..., :2] - np.asarray(centre, np.float32)[:2]
        else:
            v = v - view @ np.asarray(eye, np.float32)
            near = v[..., 2] < 0.02
            xy = v[..., :2] / np.maximum(v[..., 2:], 0.02)
            xy[near.any(1)] = np.nan
            v[..., 2] = -1 / np.maximum(v[..., 2], 0.02)                 # straight on the screen, unlike the distance itself
        xy = np.nan_to_num(xy * (scale * fine) + np.array([W, H], np.float32) * 0.5, nan=-10)
        front, depth, wa, wb = raster(xy, v[..., 2], W, H)
        at = np.flatnonzero(front >= 0)
        tri = front[at]
        k = np.stack([wa[at], wb[at], 1 - wa[at] - wb[at]], 1)[..., None]
        mix = lambda a: (a[tri] * (k if a.ndim == 3 else k[..., 0])).sum(1)
        n, uv = mix(N), mix(UV)
        size = np.linalg.norm(n, axis=1, keepdims=True)
        n = np.where(size > 1e-6, n / np.maximum(size, 1e-6), -view[2])
        uv = uv - np.floor(uv)
        lump = S[tri]
        paint, metal, smooth, occ = np.zeros((len(at), 3), np.float32), np.zeros(len(at), np.float32), np.zeros(len(at), np.float32), np.ones(len(at), np.float32)
        for i, l in enumerate(self.lumps):
            m = np.flatnonzero(lump == i)
            if not len(m): continue
            s = l[4]
            hh, ww = s.colour.shape[:2]
            y, x = np.minimum(hh - 1, (uv[m, 1] * hh).astype(int)), np.minimum(ww - 1, (uv[m, 0] * ww).astype(int))
            paint[m], metal[m], smooth[m] = s.colour[y, x], s.metal[y, x], s.smooth[y, x]
            if detail:
                occ[m] = s.occlusion[y, x]
                if s.normal is not None:
                    hh, ww = s.normal.shape[:2]
                    y, x = np.minimum(hh - 1, (uv[m, 1] * hh).astype(int)), np.minimum(ww - 1, (uv[m, 0] * ww).astype(int))
                    tn, nn = s.normal[y, x], n[m]
                    tt, tw = (T[tri[m]] * k[m]).sum(1), (TW[tri[m]] * k[m][..., 0]).sum(1, keepdims=True)
                    nn = tt * tn[:, :1] + np.cross(nn, tt) * np.sign(tw) * tn[:, 1:2] + nn * tn[:, 2:]
                    n[m] = nn / np.maximum(np.linalg.norm(nn, axis=1, keepdims=True), 1e-6)
        n = n @ view.T * np.array([1, 1, -1], np.float32)                # right, up, towards the eye
        if not detail: n = np.where(n[:, 2:] < 0, -n, n)                 # Icons.cs: the back of a thin plate
        rgb = shade(n, paint, metal, smooth, occ)
        out = np.zeros((W * H, 4), np.float32)
        out[at, :3], out[at, 3] = rgb, 1
        tag = np.full(W * H, -1, np.int32)
        tag[at] = G[tri]
        out = out.reshape(h, fine, w, fine, 4).mean((1, 3))
        return out, tag.reshape(H, W)[fine // 2::fine, fine // 2::fine]


def shade(n, paint, metal, smooth, occ=None):
    """Icons.cs Light(), for normals in view axes (right, up, towards the eye)."""
    rough, towards = np.maximum(0.08, 1 - smooth), np.maximum(0.02, n[:, 2])
    r0, r1, r2, r3 = 1 - rough, 0.0425 - 0.0275 * rough, 1.04 - 0.572 * rough, 0.022 * rough - 0.04
    a004 = np.minimum(r0 * r0, 2.0 ** (-9.28 * towards)) * r0 + r1
    mirror, haze = -1.04 * a004 + r2, 1.04 * a004 + r3
    wide = np.minimum(1, rough * rough + 0.075)
    w2, k = wide * wide, wide * 0.5
    matt, shine = np.zeros(len(n), np.float32), np.zeros(len(n), np.float32)
    for lamp, power in zip(LAMPS_VIEW, POWER):
        on = n @ lamp
        half = lamp + np.array([0, 0, 1], np.float32)
        half /= np.linalg.norm(half)
        q = np.maximum(0, n @ half) ** 2 * (w2 - 1) + 1
        lit = on > 0
        matt += np.where(lit, power * on / 3.14159, 0)
        shine += np.where(lit, power * on * w2 / (3.14159 * q * q) * 0.25 / np.maximum(1e-6, (on * (1 - k) + k) * (towards * (1 - k) + k)), 0)
    o = np.ones(len(n), np.float32) if occ is None else occ
    f0 = 0.04 + (paint - 0.04) * metal[:, None]
    return screen(paint * (1 - metal[:, None]) * (SKY * o[:, None] + matt[:, None]) + (f0 * mirror[:, None] + haze[:, None]) * SKY * o[:, None] + f0 * shine[:, None])


def rim(pic, edge=4, white=0.93):
    """The white rim of the icons: the outline made 4 pixels fatter, behind the thing."""
    h, w = pic.shape[:2]
    cover = np.zeros((h, w), np.float32)
    a = pic[..., 3]
    r = edge + 1
    big = np.pad(a, r)
    for dy in range(-r, r + 1):
        for dx in range(-r, r + 1):
            near = min(1.0, max(0.0, edge + 0.5 - (dx * dx + dy * dy) ** 0.5))
            if near > 0: cover = np.maximum(cover, near * big[r + dy:r + dy + h, r + dx:r + dx + w])
    return np.concatenate([pic[..., :3] + white * (1 - a[..., None]), cover[..., None]], -1)


def over(pic, colour):
    return np.concatenate([pic[..., :3] + (1 - pic[..., 3:]) * np.asarray(colour, np.float32), np.ones_like(pic[..., 3:])], -1)


def bytes_of(pic):
    """Floats with row 0 at the bottom -> bytes with row 0 at the top."""
    return (np.clip(pic, 0, 1) * 255 + 0.5).astype(np.uint8)[::-1].copy()


LEFT = np.array([[0, 0, -1], [0, 1, 0], [1, 0, 0]], np.float32)         # muzzle to the left, as on the shop cards
RIGHT = np.array([[0, 0, 1], [0, 1, 0], [-1, 0, 0]], np.float32)
TOP = np.array([[0, 0, -1], [1, 0, 0], [0, -1, 0]], np.float32)
BELOW = np.array([[0, 0, -1], [-1, 0, 0], [0, 1, 0]], np.float32)
FRONT = np.array([[-1, 0, 0], [0, 1, 0], [0, 0, -1]], np.float32)       # looking into the muzzle
BACK = np.eye(3, dtype=np.float32)                                     # as the player sees it


def turned(yaw, pitch):
    """Looking from the gun's left (yaw 0), turned towards its rear (+) or muzzle (-), from above (+)."""
    y, p = np.radians(yaw), np.radians(pitch)
    away = np.array([np.cos(y) * np.cos(p), -np.sin(p), np.sin(y) * np.cos(p)])
    right = np.cross([0, 1, 0], away)
    right /= np.linalg.norm(right)
    return np.stack([right, np.cross(away, right), away]).astype(np.float32)


# ---- writing on pictures (row 0 at the top, uint8)

_font = None


def text(img, x, y, s, big=1, colour=(20, 20, 20), box=None):
    """Letters are 10 x 20 pixels (times big), from font.png. Gives the width."""
    global _font
    if _font is None:
        a = gf.read_png(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'font.png'))
        _font = a[..., 3].reshape(20, 95, 10).transpose(1, 0, 2).astype(np.float32) / 255
    ch = np.concatenate([_font[ord(c) - 32 if 32 <= ord(c) < 127 else 31] for c in s] or [_font[0]], 1)
    if big > 1: ch = ch.repeat(big, 0).repeat(big, 1)
    h, w = ch.shape
    x, y = int(x), int(y)
    if box is not None: rect(img, x - 1, y, x + w + 1, y + h, box)
    x0, y0, x1, y1 = max(0, x), max(0, y), min(img.shape[1], x + w), min(img.shape[0], y + h)
    if x1 <= x0 or y1 <= y0: return w
    a = ch[y0 - y:y1 - y, x0 - x:x1 - x, None]
    img[y0:y1, x0:x1, :3] = (img[y0:y1, x0:x1, :3] * (1 - a) + np.array(colour[:3]) * a + 0.5).astype(np.uint8)
    return w


def rect(img, x0, y0, x1, y1, colour, a=0.75):
    x0, y0, x1, y1 = max(0, int(x0)), max(0, int(y0)), int(x1), int(y1)
    if x1 <= x0 or y1 <= y0: return
    img[y0:y1, x0:x1, :3] = (img[y0:y1, x0:x1, :3] * (1 - a) + np.array(colour[:3]) * a).astype(np.uint8)


def line(img, x0, y0, x1, y1, colour, thick=1):
    n = int(max(abs(x1 - x0), abs(y1 - y0))) + 1
    x, y = np.linspace(x0, x1, n).astype(int), np.linspace(y0, y1, n).astype(int)
    for dx in range(-(thick // 2), (thick + 1) // 2):
        for dy in range(-(thick // 2), (thick + 1) // 2):
            X, Y = x + dx, y + dy
            ok = (X >= 0) & (Y >= 0) & (X < img.shape[1]) & (Y < img.shape[0])
            img[Y[ok], X[ok], :3] = colour[:3]


def cross(img, x, y, colour, r=7):
    for c, t in (((255, 255, 255), 5), (colour, 2)):
        line(img, x - r, y, x + r, y, c, t); line(img, x, y - r, x, y + r, c, t)
