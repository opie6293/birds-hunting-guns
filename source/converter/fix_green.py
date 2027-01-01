"""Turns the green channel of finished normal maps (.bc) over, without loss, where it is stored upside down.
Most guns of 0.4.0 have it so (see README.md, "Green up"): their engravings and screws are lit from below.

    python -I fix_green.py <mod folder> <output folder>        only looks and writes corrected copies; the mod folder itself is not touched
"""
import os, sys
_here = os.path.dirname(os.path.abspath(__file__))
sys.path[:] = [p for p in sys.path if os.path.abspath(p or '.') != _here] + [_here]
import numpy as np
import checks, gunfile as gf


def turn(path, out):
    """In DXT5 the green of a block lies between two 6-bit end points: turning both over turns every pixel over exactly."""
    if gf.bc_header(path)[3] != gf.DXT5: raise ValueError('not DXT5: ' + path)
    with open(path, 'rb') as f: b = np.frombuffer(f.read(), np.uint8).copy()
    ends = b[20:].reshape(-1, 16)[:, 8:12].copy().view('<u2')
    b[20:].reshape(-1, 16)[:, 8:12] = (ends ^ (63 << 5)).view(np.uint8)
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, 'wb') as f: f.write(b.tobytes())


def main():
    src, dst = [os.path.abspath(p) for p in sys.argv[1:3]]
    if os.path.commonpath([src, dst]) == src: raise SystemExit('the output folder must lie outside the mod folder')
    for at, _, files in os.walk(src):
        for f in sorted(files):
            if not f.endswith('_normal.bc'): continue
            p = os.path.join(at, f)
            up = checks.green(gf.read_bc(p, 1024))
            o = os.path.join(dst, os.path.relpath(p, src))
            if up < -0.05: turn(p, o)
            print('%-40s %+.2f %s' % (os.path.relpath(p, src), up, 'turned over' if up < -0.05 else 'is right' if up > 0.05 else 'too plain to tell, left alone'))


if __name__ == '__main__': main()
