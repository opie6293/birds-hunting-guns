"""Shop pictures, drawn with the light, rim and framing of the ones that are there.

    python -I icon.py ppsh                 a gun: icon.png, 512 x 148, from the left, in its folder (the same drawing as Icons.cs does in the game)
    python -I icon.py m67 gnome            a prop: icon.png, 256 x 256
    python -I icon.py --picture bolts      a group from recipes/pictures.json, like the ammo pictures: pictures/bolts.png
"""
import os, sys
_here = os.path.dirname(os.path.abspath(__file__))
sys.path[:] = [p for p in sys.path if os.path.abspath(p or '.') != _here] + [_here]
import argparse, json
import numpy as np
import draw, gunfile as gf, pack, recipe as rc


def frame(scene, view, w, h, margin=7, edge=4, fine=3):
    """As large as fits, in the middle, with the white rim (Icons.cs: Draw)."""
    lo, hi = scene.bounds(view)
    wide = max((hi[1] - lo[1]) * (1 + 2 * margin / h) * w / h, (hi[0] - lo[0]) * (1 + 2 * margin / w))
    pic, _ = scene.render(view, w, h, w / wide, (lo + hi) / 2, fine, False)
    return draw.bytes_of(draw.rim(pic, edge))


def gun_icon(p):
    p.pieces = [x for x in p.pieces if x[1].name != 'Speedloader']      # only in the hand while loading
    return frame(p.into(draw.Scene()), draw.LEFT, 512, 148)


def group(items, yaw=0, pitch=8, size=256):
    """Several things side by side. turn and at are in the picture's own directions: right, up, away;
    lean tips it to the left (+) at the end."""
    view, scene, sheets = draw.turned(yaw, pitch), draw.Scene(), {}
    for i in items:
        R = rc.euler([0, 0, i.get('lean', 0)]) @ rc.euler(i.get('turn', [0, 0, 0]))
        T = R * i.get('scale', 1)
        p = pack.Pack(i['model'])
        for (g, folder), part in p.pieces:
            if 'parts' in i and part.name not in i['parts']: continue
            pos, nor = (part.pos + part.pivot) @ T.T + i.get('at', [0, 0, 0]), part.nor @ R.T
            for m, t in part.subs:
                key = folder, g.materials[m]
                if key not in sheets: sheets[key] = draw.Sheet.load(folder, g.materials[m], 512)
                scene.add(pos @ draw.LEFT, nor @ draw.LEFT, part.uv, t, sheets[key])
    return frame(scene, view, size, size, 8, 6)


def main():
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument('ids', nargs='*'); a.add_argument('--picture', nargs='*', default=[]); a.add_argument('--out')
    a = a.parse_args()
    for id in a.ids:
        r = rc.load(id) if os.path.exists(os.path.join(rc.HERE, 'recipes', id + '.json')) else {}
        p = pack.Pack(id)
        for m in p.missing: print('  ! no part ' + m)
        if r.get('kind') == 'gun' or p.info: img = gun_icon(p)
        else:
            k = r.get('icon', {})
            img = frame(p.into(draw.Scene()), draw.turned(k.get('yaw', 35), k.get('pitch', 12)), *k.get('size', [256, 256]), 8, 6)
        out = a.out or os.path.join(p.folder, 'icon.png')
        if os.path.abspath(out).startswith(os.path.abspath(pack.FINISHED)): raise SystemExit('give --out: nothing is written into the game folder')
        gf.write_png(out, img)
        print(out)
    if a.picture:
        all = pack.read(os.path.join(rc.HERE, 'recipes', 'pictures.json'))
        for name in a.picture:
            k = all[name]
            out = a.out or os.path.join(rc.models(), 'out', name + '.png')
            gf.write_png(out, group(k['items'], k.get('yaw', 0), k.get('pitch', 8), k.get('size', 256)))
            print(out)


if __name__ == '__main__': main()
