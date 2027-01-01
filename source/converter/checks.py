"""Tests that need no eye: winding, normal-map direction, broken numbers."""
import numpy as np


def winding(pos, nor, tris):
    """Share of the surface whose corner order disagrees with its normals. Unity's front is clockwise in its left-handed space,
    and there cross(b - a, c - a) points out of the front, so a good .gun gives about 0."""
    t = np.asarray(tris).reshape(-1, 3)
    c = np.cross(pos[t[:, 1]] - pos[t[:, 0]], pos[t[:, 2]] - pos[t[:, 0]])
    size = np.linalg.norm(c, axis=1)
    return float(size[(c * nor[t].sum(1)).sum(1) < 0].sum() / max(1e-20, size.sum()))


def green(packed):
    """Is +green up (+v), as Unity and glTF want it, or down, as DirectX tools write it? A normal map is the slope of a height map, and a
    slope has no curl: d(slope x)/dv = d(slope y)/du. With green the wrong way round that fails.
    packed: a picture as the mod stores it (x in alpha, y in green), row 0 = top. Gives -1 .. 1: above 0 = up, below 0 = down, near 0 = too plain to tell."""
    a = packed.astype(np.float32)
    x, y = a[..., 3] / 127.5 - 1, a[..., 1] / 127.5 - 1
    z = np.sqrt(np.maximum(0.05, 1 - x * x - y * y))
    p, q = np.clip(-x / z, -3, 3), np.clip(-y / z, -3, 3)
    pv, qu = (p[:-2, 1:-1] - p[2:, 1:-1]) / 2, (q[1:-1, 2:] - q[1:-1, :-2]) / 2
    # islands end in hard jumps that mean nothing: leave the strongest few out
    size = np.abs(pv) + np.abs(qu)
    use = (size > 0.01) & (size < max(0.02, float(np.percentile(size, 99))))
    if use.sum() < 200: return 0.0
    pv, qu = pv[use], qu[use]
    return float(2 * (pv * qu).sum() / max(1e-9, (pv * pv + qu * qu).sum()))
