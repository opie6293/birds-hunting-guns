"""The mod's own files: .gun (meshes), .bc and .png (pictures), same.txt. Mirrors source/mod/GunModel.cs."""
import os, struct
import numpy as np


class Part:
    """One movable piece. pos is measured from pivot; pos + pivot = rig space."""
    def __init__(self, name, pivot, pos, nor, uv, subs):
        self.name = name
        self.pivot = np.asarray(pivot, '<f4').reshape(3)
        self.pos = np.asarray(pos, '<f4').reshape(-1, 3)
        self.nor = np.asarray(nor, '<f4').reshape(-1, 3)
        self.uv = np.asarray(uv, '<f4').reshape(-1, 2)
        self.subs = [(int(m), np.asarray(t, '<i4').reshape(-1)) for m, t in subs]      # (material, triangle corners)

    @property
    def triangles(self): return sum(len(t) for _, t in self.subs) // 3


class Gun:
    def __init__(self, materials=(), parts=()):
        self.materials, self.parts = list(materials), list(parts)

    def find(self, name): return next((p for p in self.parts if p.name == name), None)


def read_gun(path):
    with open(path, 'rb') as f: b = f.read()
    at = 0

    def num():
        nonlocal at
        at += 4
        return struct.unpack_from('<i', b, at - 4)[0]

    def text():
        nonlocal at
        n = num()
        at += n
        return b[at - n:at].decode('utf-8')

    def arr(n, kind='<f4'):
        nonlocal at
        if at + 4 * n > len(b): raise ValueError('gun file is cut short: ' + path)
        at += 4 * n
        return np.frombuffer(b, kind, n, at - 4 * n)

    if b[:4] != b'BGUN': raise ValueError('not a gun file: ' + path)
    at = 4
    if num() != 1: raise ValueError('unknown version: ' + path)
    g = Gun([text() for _ in range(num())])
    for _ in range(num()):
        name, pivot, n = text(), arr(3), num()
        pos, nor, uv = arr(3 * n), arr(3 * n), arr(2 * n)
        subs = []
        for _ in range(num()):
            m, k = num(), num()
            subs.append((m, arr(k, '<i4')))
        g.parts.append(Part(name, pivot, pos, nor, uv, subs))
    if at != len(b): raise ValueError('%d bytes left over in %s' % (len(b) - at, path))
    return g


def gun_bytes(g):
    def text(s):
        s = s.encode('utf-8')
        return struct.pack('<i', len(s)) + s
    o = [b'BGUN', struct.pack('<ii', 1, len(g.materials))] + [text(m) for m in g.materials] + [struct.pack('<i', len(g.parts))]
    for p in g.parts:
        o += [text(p.name), p.pivot.tobytes(), struct.pack('<i', len(p.pos)), p.pos.tobytes(), p.nor.tobytes(), p.uv.tobytes(), struct.pack('<i', len(p.subs))]
        for m, t in p.subs: o += [struct.pack('<ii', m, len(t)), t.tobytes()]
    return b''.join(o)


def write_gun(path, g):
    with open(path, 'wb') as f: f.write(gun_bytes(g))


# ---- pictures. Arrays are (height, width, 4) uint8 with the FIRST ROW AT THE TOP, as in a PNG.

DXT1, DXT5 = 10, 12          # Unity's TextureFormat numbers


def bc_header(path):
    with open(path, 'rb') as f: h = f.read(20)
    if h[:4] != b'BCT1': raise ValueError('not a picture: ' + path)
    return struct.unpack('<4i', h[4:])                # width, height, number of sizes, format


def _unpack565(c):
    c = c.astype(np.int32)
    r, g, b = c >> 11 & 31, c >> 5 & 63, c & 31
    return np.stack([r << 3 | r >> 2, g << 2 | g >> 4, b << 3 | b >> 2], -1)


def read_bc(path, biggest=None):
    """biggest: take the first stored size that is no wider than this."""
    w, h, mips, fmt = bc_header(path)
    if fmt not in (DXT1, DXT5): raise ValueError('picture format %d in %s' % (fmt, path))
    block, at = 8 if fmt == DXT1 else 16, 20
    while biggest and max(w, h) > biggest and mips > 1:
        at += (w + 3) // 4 * ((h + 3) // 4) * block
        w, h, mips = max(1, w // 2), max(1, h // 2), mips - 1
    bw, bh = (w + 3) // 4, (h + 3) // 4
    with open(path, 'rb') as f:
        f.seek(at)
        raw = np.frombuffer(f.read(bw * bh * block), np.uint8).reshape(-1, block)
    out = np.full((bw * bh, 16, 4), 255, np.uint8)
    col = raw[:, block - 8:]
    c0, c1 = col[:, 0].astype(int) | col[:, 1].astype(int) << 8, col[:, 2].astype(int) | col[:, 3].astype(int) << 8
    a, b = _unpack565(c0), _unpack565(c1)
    four = (c0 > c1) | (fmt == DXT5)
    pal = np.stack([a, b, np.where(four[:, None], (2 * a + b) // 3, (a + b) // 2), np.where(four[:, None], (a + 2 * b) // 3, 0)], 1).astype(np.uint8)
    bits = col[:, 4:].copy().view('<u4')
    out[:, :, :3] = np.take_along_axis(pal, (bits >> (2 * np.arange(16, dtype=np.uint32)) & 3).astype(int)[:, :, None], 1)
    if fmt == DXT5:
        a0, a1 = raw[:, :1].astype(int), raw[:, 1:2].astype(int)
        k = np.arange(1, 7)
        long = np.concatenate([a0, a1, ((7 - k) * a0 + k * a1) // 7], 1)
        k = np.arange(1, 5)
        short = np.concatenate([a0, a1, ((5 - k) * a0 + k * a1) // 5, a0 * 0, a0 * 0 + 255], 1)
        pal = np.where(a0 > a1, long, short).astype(np.uint8)
        six = np.zeros((len(raw), 8), np.uint8)
        six[:, :6] = raw[:, 2:8]
        out[:, :, 3] = np.take_along_axis(pal, (six.view('<u8') >> (3 * np.arange(16, dtype=np.uint64)) & 7).astype(int), 1)
    img = out.reshape(bh, bw, 4, 4, 4).transpose(0, 2, 1, 3, 4).reshape(bh * 4, bw * 4, 4)[:h, :w]
    return img[::-1]                                     # Unity stores the bottom row first


def read_png(path):
    """Any picture file, as (h, w, 4) uint8."""
    import OpenImageIO as oiio
    how = oiio.ImageSpec()
    how.attribute('oiio:UnassociatedAlpha', 1)           # without this every colour comes multiplied by the fourth channel
    i = oiio.ImageInput.open(path, how)
    a = i.read_image(0, 0, 0, i.spec().nchannels, oiio.UINT8) if i else None
    if a is None: raise ValueError('cannot read %s: %s' % (path, oiio.geterror()))
    i.close()
    return rgba(a)


def decode(data, name='picture.png'):
    """A PNG, JPEG or WebP that is already in memory."""
    import tempfile
    with tempfile.NamedTemporaryFile(suffix=os.path.splitext(name)[1] or '.png', delete=False) as f: f.write(data)
    try: return read_png(f.name)
    finally: os.unlink(f.name)


def rgba(a):
    a = np.atleast_3d(a)
    n = a.shape[2]
    if n == 1: a = np.repeat(a, 3, 2)
    elif n == 2: a = np.concatenate([np.repeat(a[:, :, :1], 3, 2), a[:, :, 1:]], 2)
    if a.shape[2] == 3: a = np.concatenate([a, np.full(a.shape[:2] + (1,), 255, a.dtype)], 2)
    return a[:, :, :4]


def write_png(path, a):
    import OpenImageIO as oiio
    a = np.ascontiguousarray(a)
    spec = oiio.ImageSpec(a.shape[1], a.shape[0], a.shape[2], oiio.UINT8)
    spec.attribute('png:compressionLevel', 6)
    spec.attribute('oiio:UnassociatedAlpha', 1)          # the fourth channel is a number, not a cover: leave the others alone
    o = oiio.ImageOutput.create(path)
    if o is None or not o.open(path, spec) or not o.write_image(a): raise ValueError('cannot write ' + path)
    o.close()


def resize(a, w, h):
    if a.shape[:2] == (h, w): return a
    import OpenImageIO as oiio
    spec = oiio.ImageSpec(a.shape[1], a.shape[0], a.shape[2], oiio.UINT8)
    spec.alpha_channel = -1
    b = oiio.ImageBuf(spec)
    b.set_pixels(oiio.ROI(), np.ascontiguousarray(a))
    r = oiio.ImageBufAlgo.resize(b, filtername='triangle' if w <= a.shape[1] else 'cubic', roi=oiio.ROI(0, w, 0, h, 0, 1, 0, a.shape[2]))
    return r.get_pixels(oiio.UINT8).reshape(h, w, -1)


_same = {}


def real(path):
    """same.txt says which picture name means which file."""
    at = os.path.dirname(path)
    if at not in _same:
        d = {}
        if os.path.exists(os.path.join(at, 'same.txt')):
            with open(os.path.join(at, 'same.txt'), encoding='utf-8-sig') as f:
                for line in f:
                    p = line.split('=')
                    if len(p) == 2: d[p[0].strip()] = p[1].strip()
        _same[at] = d
    other = _same[at].get(os.path.basename(path))
    return os.path.normpath(os.path.join(at, other)) if other else path


def picture(path, biggest=None):
    """<path>.png if it is there, else <path>.bc; None when neither is."""
    path = real(path)
    if os.path.exists(path + '.png'):
        a = read_png(path + '.png')
        while biggest and max(a.shape[:2]) > biggest: a = resize(a, max(1, a.shape[1] // 2), max(1, a.shape[0] // 2))
        return a
    return read_bc(path + '.bc', biggest) if os.path.exists(path + '.bc') else None
