"""Shows a converted model for the style check, and where its gun.json puts hands, sights and ports.

    python -I preview.py ppsh                          beside the AKMN, all sides, and through its sights
    python -I preview.py ppsh --beside r870 --choice Stock=folded
    python -I preview.py gnome                         a prop: all sides with a ruler
The picture is <models>/look/<id>_preview.png. Light and materials follow the game (metal, smoothness, occlusion, normal maps), without its sky.
"""
import os, sys
_here = os.path.dirname(os.path.abspath(__file__))
sys.path[:] = [p for p in sys.path if os.path.abspath(p or '.') != _here] + [_here]
import argparse
from concurrent.futures import ThreadPoolExecutor
import numpy as np
import draw, gunfile as gf, pack, recipe as rc

GREY, PAPER = (0.62, 0.64, 0.66), (158, 163, 168)
# what gun.json says about places, with the colour of its mark
MARKS = {'muzzle': (230, 30, 30), 'muzzleMount': (250, 140, 140), 'rearSight': (20, 130, 30), 'frontSight': (90, 210, 60), 'reticle': (200, 255, 60), 'bead': (0, 90, 40), 'ejectionPort': (240, 140, 0), 'loadingPort': (200, 90, 0), 'portMouth': (140, 70, 20),
         'rightHand': (40, 70, 230), 'foreEndGrip': (0, 170, 220), 'hinge': (150, 0, 200), 'magazineHand': (230, 60, 200), 'chargeHand': (120, 90, 240), 'boltRelease': (90, 40, 120), 'hammerPin': (70, 70, 70)}


def marks(info):
    o = []
    for k, c in MARKS.items():
        v = info.get(k)
        if not v or len(v) != 3: continue
        v = np.array(v, float)
        if k == 'foreEndGrip' and info.get('leftHandOff'): o.append((k, v, c)); k, v = 'left hand', v + info['leftHandOff']
        o.append((k, v, c))
    return o


def shot(scene, view, w, h, title, scale=None, centre=None, points=(), info={}):
    lo, hi = scene.bounds(view)
    for _, p, _ in points: lo, hi = np.minimum(lo, view @ p), np.maximum(hi, view @ p)
    if scale is None: scale = min((w - 30) / max(hi[0] - lo[0], 1e-6), (h - 50) / max(hi[1] - lo[1], 1e-6))
    if centre is None: centre = (lo + hi) / 2 + [0, 10 / scale, 0]
    pic, _ = scene.render(view, w, h, scale, centre, 2, True)
    img = draw.bytes_of(draw.over(pic, GREY))[..., :3].copy()
    at = lambda p: ((view @ np.asarray(p, float) - centre)[:2] * scale * [1, -1] + [w / 2, h / 2])
    if points:
        a, b = at([0, rc.BORE, lo[2]]), at([0, rc.BORE, hi[2]])
        ends = [[0, rc.BORE, -5], [0, rc.BORE, 5]]
        draw.line(img, *np.clip(at(ends[0]), 0, [w, h]), *np.clip(at(ends[1]), 0, [w, h]), (235, 90, 90))
        if info.get('rearSight') and info.get('frontSight'):
            r, f = np.array(info['rearSight'], float), np.array(info['frontSight'], float)
            draw.line(img, *at(r + (r - f) * 0.5), *at(f + (f - r) * 0.3), (60, 170, 50))
        for i, (k, p, c) in enumerate(points):
            x, y = at(p)
            draw.cross(img, x, y, c)
            draw.text(img, x + 8, y + (2 if i % 2 else -22), str(i + 1), colour=c, box=(255, 255, 255))
        if info.get('actionTravel'):
            s = np.array(info.get('ejectionPort', [0, rc.BORE, 0]), float)
            draw.line(img, *at(s), *at(s + info['actionTravel']), (240, 140, 0), 2)
    draw.rect(img, 0, 0, w, 22, PAPER, 1)
    draw.text(img, 6, 1, title)
    return img


def sights(p, scene, w, h):
    """What the eye sees when aiming: the gun from eyeRelief behind the rear sight."""
    i = p.info
    r, f = np.array(i['rearSight'], float), np.array(i['frontSight'], float)
    away = (f - r) / np.linalg.norm(f - r)
    right = np.cross([0, 1, 0], away)
    right /= np.linalg.norm(right)
    view = np.stack([right, np.cross(away, right), away]).astype(np.float32)
    relief = i.get('eyeRelief', 0.3)
    eye = r - away * (relief if relief > 0 else 0.3)
    pic, _ = scene.render(view, w, h, h * 5, None, 2, True, eye)
    img = draw.bytes_of(draw.over(pic, GREY))[..., :3].copy()
    draw.line(img, w / 2 - 14, h / 2, w / 2 + 14, h / 2, (230, 30, 30)); draw.line(img, w / 2, h / 2 - 14, w / 2, h / 2 + 14, (230, 30, 30))
    draw.rect(img, 0, 0, w, 22, PAPER, 1)
    draw.text(img, 6, 1, 'through the sights: front sight belongs on the red cross')
    return img


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument('id'); a.add_argument('--beside'); a.add_argument('--choice', nargs='*', default=[], help='Slot=option'); a.add_argument('--out'); a.add_argument('--json', help='another gun.json')
    a = a.parse_args()
    p = pack.Pack(a.id, dict(c.split('=') for c in a.choice))
    if a.json: p.info = pack.read(a.json)
    for m in p.missing: print('  ! no part ' + m)
    gun = bool(p.info) or rc.load(a.id).get('kind') == 'gun' if not os.path.isdir(a.id) else bool(p.info)
    other = pack.Pack(a.beside or 'akmn') if gun or a.beside else None
    lo, hi = p.bounds()
    print('%s: %d parts shown, %d triangles, %.3f x %.3f x %.3f m' % (p.folder, len(p.pieces), sum(q.triangles for _, q in p.pieces), *(hi - lo)))
    mine, its = p.into(draw.Scene(), 1024, True, {}), other.into(draw.Scene(), 1024, True, {}) if other else None
    jobs, W = [], 1500
    if gun:
        l, h = other.bounds()
        long = max(hi[2] - lo[2], h[2] - l[2])
        k = (W - 40) / long
        for s, q, t in ((mine, p, a.id), (its, other, other.id)):
            x, y = q.bounds()
            jobs.append((shot, s, draw.LEFT, W, int((y[1] - x[1]) * k + 50), '%s, same scale and light' % t, k))
        jobs += [(shot, mine, draw.turned(35, 18), W // 2, 420, a.id), (shot, its, draw.turned(35, 18), W // 2, 420, other.id), (shot, mine, draw.turned(145, 15), W // 2, 420, a.id + ' from the right'), (shot, its, draw.turned(145, 15), W // 2, 420, other.id + ' from the right')]
        m = marks(p.info)
        if m:
            k = (W - 260) / (hi[2] - lo[2])
            high = lambda v: int(min(700, np.ptp([(v @ q)[1] for q in [lo, hi] + [x for _, x, _ in m]]) * k + 110))
            jobs += [(shot, mine, draw.LEFT, W, high(draw.LEFT), 'places from gun.json, from the left. Red line = bore, green = sights', None, None, m, p.info), (shot, mine, draw.TOP, W, high(draw.TOP), 'from above', None, None, m, p.info)]
            if p.info.get('rearSight') and p.info.get('frontSight'): jobs.append((sights, p, mine, W // 2, 420))
            jobs.append((shot, mine, draw.BACK, W // 2, 420, 'from behind', None, None, m, p.info))
        else: print('  no gun.json yet: no places to mark')
    else:
        jobs = [(shot, mine, v, W // 3, 420, t) for v, t in ((draw.turned(35, 18), a.id), (draw.turned(145, 15), 'from the right'), (draw.turned(-60, 35), 'from above'), (draw.LEFT, 'left, front to the left'), (draw.FRONT, 'front'), (draw.TOP, 'top'))]
        if its: jobs += [(shot, its, draw.turned(35, 18), W, 420, other.id)]
    with ThreadPoolExecutor(8) as pool: pics = [f.result() for f in [pool.submit(*j) for j in jobs]]
    rows, i = [], 0
    while i < len(pics):
        n = max(1, W // pics[i].shape[1])
        row = [pics[i]]
        while len(row) < n and i + len(row) < len(pics) and pics[i + len(row)].shape == pics[i].shape: row.append(pics[i + len(row)])
        i += len(row)
        while len(row) < n: row.append(np.full_like(row[0], 158))
        rows += [np.concatenate(row, 1)]
    if gun and marks(p.info):
        key = np.full((26 * ((len(marks(p.info)) + 3) // 4), W, 3), 158, np.uint8)
        for i, (k, v, c) in enumerate(marks(p.info)): draw.text(key, 8 + i % 4 * 372, i // 4 * 26 + 2, '%d %s %.3f %.3f %.3f' % (i + 1, k, *v), colour=c, box=(235, 235, 235))
        rows.append(key)
    for r in rows: r[-1] = 90
    img = np.concatenate([r if r.shape[1] == W else np.pad(r, ((0, 0), (0, W - r.shape[1]), (0, 0)), constant_values=158) for r in rows])
    out = a.out or os.path.join(rc.models(), 'look', p.id + '_preview.png')
    os.makedirs(os.path.dirname(out), exist_ok=True)
    gf.write_png(out, np.concatenate([img, np.full(img.shape[:2] + (1,), 255, np.uint8)], 2))
    print(out)


if __name__ == '__main__': main()
