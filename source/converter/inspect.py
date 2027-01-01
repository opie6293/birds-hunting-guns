"""Shows what is in a download, so that its recipe can be written: lists on the screen and three pictures.

    python -I inspect.py ppsh                     everything; uses what the recipe already says about direction and size
    python -I inspect.py ppsh --pieces 2,5        only these pieces, larger, with their islands numbered
    python -I inspect.py ppsh --islands 10-40     only these islands
    python -I inspect.py ppsh --box=-0.05,-0.1,0,0.05,0.05,0.2      only what lies in this box (rig space, metres)

Pictures: <id>_look.png (all sides with a ruler), <id>_pieces.png (every piece alone), <id>_islands.png (numbered islands);
with --pieces, --islands or --box: <id>_close.png (as it looks) and <id>_islands.png.
"""
import os, sys
_here = os.path.dirname(os.path.abspath(__file__))
sys.path[:] = [p for p in sys.path if os.path.abspath(p or '.') != _here] + [_here]      # at the end, or this file hides Python's own inspect
import argparse, colorsys, json
from concurrent.futures import ThreadPoolExecutor
import numpy as np
import draw, glb, gunfile as gf, recipe as rc

VIEWS = {'left': (draw.LEFT, 'z', 'y'), 'right': (draw.RIGHT, 'z', 'y'), 'top': (draw.TOP, 'z', 'x'), 'below': (draw.BELOW, 'z', 'x'), 'front': (draw.FRONT, 'x', 'y'), 'back': (draw.BACK, 'x', 'y')}
GREY = (0.62, 0.64, 0.66)
PAPER = tuple(int(255 * v) for v in GREY)


def colours(n):
    return [colorsys.hsv_to_rgb((i * 0.381966) % 1, 0.45 + 0.35 * (i % 3) / 2, 0.95 - 0.25 * (i // 3 % 3) / 2) for i in range(max(1, n))]


def ruler(img, view, h_name, v_name, scale, centre):
    """Lines every round number of metres, with the rig-space number on them."""
    h, w = img.shape[:2]
    step = next(s for s in (0.001, 0.002, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.5, 1, 2, 5, 10, 20, 50, 100, 1000) if s * scale >= 62 or s == 1000)
    digits = max(0, int(np.ceil(-np.log10(step) - 1e-9)))
    for name, row, size in ((h_name, 0, w), (v_name, 1, h)):
        k = 'xyz'.index(name)
        sign = view[row, k]
        lo, hi = centre[row] - size / 2 / scale, centre[row] + size / 2 / scale
        for i in range(int(np.ceil(lo / step)), int(hi / step) + 1):
            p = size / 2 + (i * step - centre[row]) * scale
            s = '%.*f' % (digits, i * step * sign + 0.0)
            if row == 0:
                draw.line(img, p, h - 30, p, h - 21, (30, 30, 30)); draw.line(img, p, 22, p, h - 30, (150, 152, 156)) if i == 0 else None
                draw.text(img, p - 5 * len(s), h - 21, s)
            else:
                draw.line(img, 0, h - p, 8, h - p, (30, 30, 30)); draw.line(img, 8, h - p, w, h - p, (150, 152, 156)) if i == 0 else None
                draw.text(img, 10, h - p - 10, s)
    draw.text(img, w - 12, h - 42, h_name); draw.text(img, 2, 24, v_name)


def view_of(scene, name, w, h, title, labels=None, fine=2, rulers=True, detail=True):
    """One framed picture. labels: text by tag, written where that tag shows most."""
    v, a, b = VIEWS[name]
    lo, hi = scene.bounds(v)
    left, top = (64, 26) if rulers else (8, 24)
    W, H = w - left - 8, h - top - (34 if rulers else 8)
    scale = min(W / max(hi[0] - lo[0], 1e-6), H / max(hi[1] - lo[1], 1e-6))
    centre = (lo + hi) / 2
    centre[0] -= (left - 8) / 2 / scale
    centre[1] += (top - (34 if rulers else 8)) / 2 / scale
    pic, tags = scene.render(v, w, h, scale, centre, fine, detail)
    img = draw.bytes_of(draw.over(pic, GREY))[..., :3].copy()
    if rulers: ruler(img, v, a, b, scale, centre)
    if labels:
        tags = tags[::-1]
        n = np.bincount(tags[tags >= 0])
        taken = []
        for t in np.argsort(-n)[:140]:
            if n[t] < 12 or t not in labels: continue
            ys, xs = np.nonzero(tags == t)
            i = np.argmin((xs - xs.mean()) ** 2 + (ys - ys.mean()) ** 2)
            s, x, y = labels[t], xs[i], ys[i]
            wide = 10 * len(s) + 2
            spot = next(((x + dx - wide / 2, y + dy - 10) for dx, dy in ((0, 0), (0, -22), (0, 22), (wide, 0), (-wide, 0), (wide, 22), (-wide, -22), (0, 44), (0, -44)) if not any(abs(x + dx - u) < (wide + k) / 2 and abs(y + dy - q) < 20 for u, q, k in taken)), None)
            if spot is None: continue
            taken.append((spot[0] + wide / 2, spot[1] + 10, wide))
            draw.line(img, x, y, spot[0] + wide / 2, spot[1] + 10, (0, 0, 0))
            draw.text(img, *spot, s, box=(255, 255, 255))
    draw.rect(img, 0, 0, w, 22, PAPER, 1)
    draw.text(img, 6, 1, title)
    return img


def tall(scene, names, w, least=170, most=640):
    """Height that suits all these views at this width."""
    k = [(lambda b: (b[1] - b[0])[1] / max((b[1] - b[0])[0], 1e-6))(scene.bounds(VIEWS[v][0])) for v in names]
    return int(min(most, max(least, max(k) * (w - 72) + 70)))


def at_once(jobs):
    with ThreadPoolExecutor(8) as pool: return [f.result() for f in [pool.submit(*j) for j in jobs]]


def grid(cells, across):
    h, w = cells[0].shape[:2]
    while len(cells) % across: cells.append(np.full((h, w, 3), PAPER, np.uint8))
    for c in cells: c[:, -1] = c[-1] = 90
    return np.concatenate([np.concatenate(cells[i:i + across], 1) for i in range(0, len(cells), across)])


def sheet_of(model, m, most=1024):
    base = model.image(m['base']) if m['base'] is not None else None
    c = m['colour'][:3] if m['base'] is not None or m['emissive'] is not None or m['glow'].max() == 0 else np.maximum(m['colour'][:3], np.clip(m['glow'], 0, 1))
    if base is None: s = draw.Sheet(np.full((1, 1, 4), 255, np.uint8), np.full((1, 1, 4), (int(m['metal'] * 255), 255, 0, int(255 - m['rough'] * 255)), np.uint8))
    else:
        k = max(1, max(base.shape[:2]) // most)
        mask = None
        if m['mr'] is not None and m['specular'] is None:
            g = model.image(m['mr'])[::k, ::k].astype(float)
            mask = np.stack([g[..., 2] * m['metal'], g[..., 0] * 0 + 255, g[..., 0] * 0, 255 - g[..., 1] * m['rough']], -1).astype(np.uint8)
        else: mask = np.full((1, 1, 4), (int(m['metal'] * 255), 255, 0, int(255 - m['rough'] * 255)), np.uint8)
        s = draw.Sheet(base[::k, ::k], mask)
    s.colour = s.colour * c.astype(np.float32)
    return s


def scene_of(s, keep, by=None, sheets=None, tint=None):
    """by: triangle numbers (piece or island) to colour and tag by."""
    sc = draw.Scene()
    flip = np.linalg.det(s.M) < 0
    if by is None:
        for i in np.unique(s.material[keep]):
            t = s.tris[keep & (s.material == i)]
            sc.add(s.pos, s.nor, s.uv, t[:, ::-1] if flip else t, sheets[i])
    else:
        t, b = s.tris[keep], by[keep]
        order = np.argsort(b, kind='stable')
        t, b = t[order], b[order]
        cut = np.flatnonzero(np.diff(b)) + 1
        for tt, k in zip(np.split(t, cut), b[np.r_[0, cut]] if len(b) else []): sc.add(s.pos, s.nor, s.uv, tt, tint[k % len(tint)], int(k))
    return sc


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument('what', help='id, recipe file or model file')
    a.add_argument('--pieces'); a.add_argument('--islands'); a.add_argument('--box'); a.add_argument('--out', help='folder for the pictures'); a.add_argument('--rows', type=int, default=60, help='longest list of islands')
    a.add_argument('--views', default=None, help='left,right,top,below,front,back'); a.add_argument('--pose', help='name of an animation, or name@seconds')
    a.add_argument('--raw', action='store_true', help='forget what the recipe drops and cuts')
    a = a.parse_args(sys.argv[sys.argv.index('--') + 1:] if '--' in sys.argv else None)
    if os.path.splitext(a.what)[1].lower() in ('.glb', '.gltf', '.fbx', '.obj', '.blend'): r = {'id': os.path.splitext(os.path.basename(a.what))[0], 'glb': a.what}
    else: r = rc.load(a.what)
    if a.raw: r = {k: v for k, v in r.items() if k not in ('drop', 'slice')}
    pose = r.get('pose', {})
    if a.pose: pose = {'animation': a.pose.split('@')[0], 'time': float(a.pose.split('@')[1]) if '@' in a.pose else 0}
    path = rc.source(r)
    if path is None: raise SystemExit('this recipe builds its own shapes: use preview.py')
    m = glb.Model(path, pose.get('animation'), pose.get('time', 0.0))
    raw = np.concatenate([p.pos for p in m.pieces])
    print('%s\n  %d objects with a shape, %d nodes, %d triangles' % (path, len({p.node for p in m.pieces}), len(m.nodes), sum(len(p.tris) for p in m.pieces)))
    print('  file space: low %s  high %s  size %s' % tuple(np.round(v, 4).tolist() for v in (raw.min(0), raw.max(0), np.ptp(raw, 0))))
    s = rc.Surface(m)
    s.place(r)
    print('  shown as rig space: muzzle %s, up %s, scale %.5g%s' % (r.get('muzzle', '+z (guess)'), r.get('up', '+y (guess)'), s.scale, ', 0 in the middle until bore and trigger are given' if s.todo else '' if r.get('kind') == 'gun' else ', origin: %s' % json.dumps(r.get('origin', 'middle'))))
    if hasattr(s, 'straightened'): print('  straightened by %.2f degrees' % s.straightened)
    if m.json.get('animations'):
        print('animations')
        for x in m.json['animations']:
            end = max((m.json['accessors'][k['input']].get('max', [0])[0] for k in x['samplers']), default=0)
            n = sorted({m.name(c['target']['node']) for c in x['channels'] if 'node' in c['target']})
            print('  %-40s %.2f s, moves %d nodes: %s' % (x.get('name'), end, len(n), ' '.join(n[:12]) + (' ...' if len(n) > 12 else '')))
    print('materials')
    for x in m.materials[:-1]:
        o = []
        for k in ('base', 'mr', 'normal', 'occlusion', 'emissive'):
            if x[k] is not None: o.append('%s %dx%d' % (k, *m.image(x[k]).shape[1::-1]))
        print('  %-28s %5d tris  %s  colour %s metal %.2f rough %.2f%s%s%s' % (x['name'], (s.material == x['index']).sum(), ', '.join(o) or 'no pictures', np.round(x['colour'], 3).tolist(), x['metal'], x['rough'], '' if x['alpha'] == 'OPAQUE' else ' ' + x['alpha'], ' SPECULAR/GLOSS' if x['specular'] is not None else '', ' glows %s' % np.round(x['glow'], 2).tolist() if x['glow'].max() > 0 else ''))
    print('pieces (number, object, material)')
    bones = {}
    for p in m.pieces:
        k = s.piece == p.number
        lo, hi = s.bounds(k)
        print('  %3d %-26s %-22s %6d tris %4d islands%s%s  x %+.3f..%+.3f y %+.3f..%+.3f z %+.3f..%+.3f  %s' % (p.number, p.object[:26], m.materials[p.material]['name'][:22], k.sum(), len(np.unique(s.lump[k])), '' if p.uv is not None else ' NO UV', ' painted' if p.colour is not None else '', lo[0], hi[0], lo[1], hi[1], lo[2], hi[2], '' if s.keep[k].all() else 'dropped' if not s.keep[k].any() else 'partly dropped'))
        if p.bone is not None:
            for j in np.unique(p.bone): bones.setdefault(p.bones[j], []).append(p.pos[p.bone == j])
    if bones:
        print('bones that carry something (vertices)')
        print('  ' + '  '.join('%s %d' % (b, sum(map(len, v))) for b, v in sorted(bones.items(), key=lambda v: -sum(map(len, v[1])))[:120]))
    keep = s.keep.copy()
    part = bool(a.pieces or a.islands or a.box)
    if a.pieces: keep &= np.isin(s.piece, rc.numbers(a.pieces.split(',')))
    if a.islands: keep &= np.isin(s.lump, rc.numbers(a.islands.split(',')))
    if a.box:
        b = [float(v) for v in a.box.split(',')]
        keep &= s.pick({'box': [b[:3], b[3:]]})
    if not keep.any(): raise SystemExit('nothing to show')
    print('islands (number, piece)')
    n = np.bincount(s.lump[keep], minlength=s.lumps)
    show = np.argsort(-n, kind='stable')[:a.rows]
    for i in sorted(show[n[show] > 0]):
        k = keep & (s.lump == i)
        lo, hi = s.bounds(k)
        print('  %4d  piece %2d %6d tris  x %+.3f..%+.3f  y %+.3f..%+.3f  z %+.3f..%+.3f' % (i, s.piece[k][0], n[i], lo[0], hi[0], lo[1], hi[1], lo[2], hi[2]))
    if (n > 0).sum() > a.rows: print('  ... %d smaller ones (--rows)' % ((n > 0).sum() - a.rows))

    out = a.out or os.path.join(rc.models(), 'look')
    os.makedirs(out, exist_ok=True)
    name = os.path.join(out, r['id'])
    views = a.views.split(',') if a.views else None
    saved = []

    def save(kind, img):
        gf.write_png(name + kind, np.concatenate([img, np.full(img.shape[:2] + (1,), 255, np.uint8)], 2))
        saved.append(name + kind)
    tint = [draw.Sheet.flat(c) for c in colours(97)]
    sheets = {x['index']: sheet_of(m, x, 2048 if part else 1024) for x in m.materials}
    if part:
        sc = scene_of(s, keep, sheets=sheets)
        save('_close.png', np.concatenate(at_once([(view_of, sc, v, 1500, tall(sc, [v], 1500, 170, 700), '%s, from the %s' % (r['id'], v)) for v in views or ('left', 'right', 'top')])))
    else:
        sc = scene_of(s, keep, sheets=sheets)
        pairs = [views[i:i + 2] for i in range(0, len(views), 2)] if views else [('left', 'right'), ('top', 'below'), ('front', 'back')]
        high = [tall(sc, p, 760, 170, 430) for p in pairs]
        pics = at_once([(view_of, sc, v, 760, h, '%s, %s' % (r['id'], v)) for p, h in zip(pairs, high) for v in p])
        rows = []
        for p in pairs: rows.append(grid(pics[:len(p)], 2)); pics = pics[len(p):]
        save('_look.png', np.concatenate(rows))

        def alone(p):
            k = keep & (s.piece == p.number)
            lo, hi = s.bounds(k)
            best = 'left' if (hi - lo)[0] <= min((hi - lo)[1:]) * 1.01 else 'top' if (hi - lo)[1] <= (hi - lo)[2] else 'front'
            c = view_of(scene_of(s, k, sheets=sheets), best, 380, 250, '#%d %s' % (p.number, p.object[:24]), None, 2, False)
            draw.text(c, 6, 226, '%s, %d tris, %s' % (m.materials[p.material]['name'][:16], k.sum(), best))
            return c
        for i in range(0, len(m.pieces), 48):
            cells = at_once([(alone, p) for p in m.pieces[i:i + 48] if (keep & (s.piece == p.number)).any()])
            if cells: save('_pieces%s.png' % (i // 48 + 1 if i else ''), grid(cells, 4))
    sc = scene_of(s, keep, by=s.lump, tint=tint)
    wide = 1500 if part else 1300
    label = {int(i): str(i) for i in np.flatnonzero(n)}
    save('_islands.png', np.concatenate(at_once([(view_of, sc, v, wide, tall(sc, [v], wide, 170, 820), 'islands from the %s' % v, label) for v in views or ('left', 'right', 'top')])))
    print('pictures\n  ' + '\n  '.join(saved))


if __name__ == '__main__': main()
