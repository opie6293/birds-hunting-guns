"""A recipe (recipes/<id>.json) turned into parts. All of it is explained in README.md."""
import fnmatch, json, os
import numpy as np
import glb

HERE = os.path.dirname(os.path.abspath(__file__))
BORE = 0.004                                             # height of the bore in rig space
KNOWN = {'id', 'kind', 'glb', 'title', 'credit', 'notes', 'muzzle', 'up', 'turn', 'straighten', 'mirror', 'length', 'height', 'width', 'scale', 'bore', 'trigger', 'origin', 'drop', 'slice', 'parts', 'rest', 'materials', 'ownMaterial', 'add',
         'maxTexture', 'maskTexture', 'triangles', 'pose', 'icon', 'real', 'expect'}
PART = {'name', 'pivot', 'shift', 'turn', 'scale', 'triangles', 'copy', 'wears', 'note', 'flip', 'flat', 'twoSided', 'hollow'}
PICK = {'pieces', 'islands', 'object', 'material', 'bone', 'box', 'not', 'any', 'all'}


def models():
    """Where the downloads are and the results go: the variable MODELS, else the folder models beside source."""
    return os.environ.get('MODELS') or os.path.join(os.path.dirname(os.path.dirname(HERE)), 'models')


def load(name):
    """By id, or by the path of a recipe file."""
    path = name if name.endswith('.json') else os.path.join(HERE, 'recipes', name + '.json')
    if os.path.exists(path):
        with open(path, encoding='utf-8-sig') as f: r = json.load(f)
    else: r = {}
    r.setdefault('id', os.path.splitext(os.path.basename(name))[0])
    odd = set(r) - KNOWN
    if odd: raise ValueError('%s: unknown lines %s' % (path, sorted(odd)))
    for p in r.get('parts', []):
        odd = set(p) - PART - PICK
        if odd or 'name' not in p: raise ValueError('%s: part %s: unknown or missing lines %s' % (path, p.get('name'), sorted(odd)))
    return r


def source(r):
    """The downloaded file, None when the recipe builds everything itself."""
    g = r.get('glb', r['id'])
    if g is None: return None
    if os.path.exists(g): return g
    for e in ('.glb', '.gltf', '.fbx', '.obj', '/scene.gltf'):
        p = os.path.join(models(), 'glb', g + e)
        if os.path.exists(p): return p
    raise FileNotFoundError('no download for %s: expected %s' % (r['id'], os.path.join(models(), 'glb', g + '.glb')))


def axis(a):
    if isinstance(a, str):
        v = np.zeros(3)
        v['xyz'.index(a.strip('+-').lower())] = -1 if a.startswith('-') else 1
        return v
    return np.asarray(a, float) / np.linalg.norm(a)


def euler(d):
    """Unity's order: about z, then x, then y. Degrees, in rig space (left-handed: numbers as in the Unity inspector)."""
    x, y, z = np.radians(d)
    cx, sx, cy, sy, cz, sz = np.cos(x), np.sin(x), np.cos(y), np.sin(y), np.cos(z), np.sin(z)
    return np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]]) @ np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]]) @ np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])


class Surface:
    """All triangles of the download in one list; lump = island number over the whole model."""
    def __init__(self, model):
        self.model = model
        P = model.pieces
        first = np.cumsum([0] + [len(p.pos) for p in P])
        self.raw = np.concatenate([p.pos for p in P]) if P else np.zeros((0, 3))
        self.raw_nor = np.concatenate([p.nor for p in P]) if P else np.zeros((0, 3))
        self.uv = np.concatenate([p.uv if p.uv is not None else np.zeros((len(p.pos), 2)) for p in P]) if P else np.zeros((0, 2))
        self.colour = np.concatenate([p.colour if p.colour is not None else np.ones((len(p.pos), 3)) for p in P]) if P else np.zeros((0, 3))
        self.tris = np.concatenate([p.tris + f for p, f in zip(P, first)]) if P else np.zeros((0, 3), int)
        self.piece = np.concatenate([np.full(len(p.tris), i) for i, p in enumerate(P)]) if P else np.zeros(0, int)
        lumps, n = [], 0
        for p in P:
            l = glb.islands(p.pos, p.tris)
            lumps.append(l + n)
            n += l.max() + 1
        self.lump = np.concatenate(lumps) if P else np.zeros(0, int)
        self.lumps = n
        self.material = np.array([p.material for p in P])[self.piece] if P else np.zeros(0, int)
        self.bones, bone = [], []                        # the bone that two of a triangle's corners follow; -1 = none
        for p in P:
            if p.bone is None: bone.append(np.full(len(p.tris), -1)); continue
            b = p.bone[p.tris]
            bone.append(np.where(b[:, 1] == b[:, 2], b[:, 1], b[:, 0]) + len(self.bones))
            self.bones += p.bones
        self.bone = np.concatenate(bone) if P else np.zeros(0, int)
        self.keep = np.ones(len(self.tris), bool)
        self.pos = self.raw
        self.nor = self.raw_nor

    def bone_mask(self, wanted):
        """What mostly follows these bones, and what hangs under a node of that name (moving parts are often plain objects under an animated node)."""
        fits = lambda s: any(fnmatch.fnmatch(s, w) for w in wanted)
        m = np.array([fits(b) for b in self.bones] + [False])[self.bone]
        return m | np.array([p.bone is None and any(fits(s) for s in p.route.split('/')) for p in self.model.pieces], bool)[self.piece]

    def pick(self, q):
        """Which triangles. Within one pick every line must be true; a list of picks is any of them."""
        if isinstance(q, list):
            m = np.zeros(len(self.tris), bool)
            for x in q: m |= self.pick(x)
            return m
        lines = {k: v for k, v in q.items() if k in PICK}
        m = np.full(len(self.tris), bool(lines))
        many = lambda v: v if isinstance(v, list) else [v]
        for k, v in lines.items():
            if k == 'all': continue
            elif k == 'any': m &= self.pick(v)
            elif k == 'not': m &= ~self.pick(v)
            elif k == 'pieces': m &= np.isin(self.piece, many(v))
            elif k == 'islands': m &= np.isin(self.lump, numbers(v))
            elif k == 'bone': m &= self.bone_mask(many(v))
            elif k == 'object':
                hit = [any(fnmatch.fnmatch(s, w) for s in [p.object, p.mesh] + p.route.split('/') for w in many(v)) for p in self.model.pieces]
                m &= np.array(hit, bool)[self.piece]
            elif k == 'material':
                hit = np.array([any(fnmatch.fnmatch(x['name'], w) for w in many(v)) for x in self.model.materials])
                m &= hit[self.material]
            elif k == 'box':
                lo, hi = [[-1e9 if a is None else a for a in v[0]], [1e9 if a is None else a for a in v[1]]]
                c = self.pos[self.tris].mean(1)
                m &= ((c >= lo) & (c <= hi)).all(1)
        return m

    def bounds(self, m=None):
        p = self.pos[np.unique(self.tris[self.keep if m is None else m])]
        if not len(p): raise ValueError('nothing picked')
        return p.min(0), p.max(0)

    def place(self, r):
        """From the file's space to rig space: right, up, muzzle. The file is right-handed and the game left-handed, so the map mirrors
        the numbers and not the thing: writing on it stays readable."""
        f, u = axis(r.get('muzzle', '+z')), axis(r.get('up', '+y'))
        right = np.cross(f, u)
        if np.linalg.norm(right) < 1e-6: raise ValueError('muzzle and up point the same way')
        right /= np.linalg.norm(right)
        M = np.stack([right, np.cross(right, f), f])
        if 'mirror' in r: M = np.diag([-1.0 if a in r['mirror'] else 1.0 for a in 'xyz']) @ M
        if 'drop' in r: self.keep &= ~self.pick([d for d in many(r['drop']) if 'box' not in json.dumps(d)])
        self.todo = [k for k in (('bore', 'trigger') if r.get('kind') == 'gun' else ()) if not given(r.get(k))]
        if given(r.get('straighten')):                            # the long axis of these pieces becomes the bore's direction
            p = self.raw[np.unique(self.tris[self.pick(r['straighten'])])] @ M.T
            long = np.linalg.svd(p - p.mean(0), full_matrices=False)[2][0]
            long *= np.sign(long[2])
            a, b = np.array([0, 1, 0]) - long * long[1], long
            a /= np.linalg.norm(a)
            turn = np.stack([np.cross(a, b), a, b])
            self.straightened = float(np.degrees(np.arccos(min(1, long[2]))))
            M = turn @ M
        if 'turn' in r: M = euler(r['turn']) @ M
        self.M = M
        self.pos, self.nor = self.raw @ M.T, self.raw_nor @ M.T
        lo, hi = self.bounds()
        size = hi - lo
        scale = r.get('scale', 1.0)
        for name, i in (('width', 0), ('height', 1), ('length', 2)):
            if name in r:
                want = r[name]
                if isinstance(want, dict): scale = want['metres'] / (np.ptp(np.array(self.bounds(self.pick(want))), 0)[i] if given(want) else size[i])
                else: scale = want / size[i]
        self.scale = scale
        self.pos = (self.pos - (lo + hi) / 2) * scale
        self.offset = np.zeros(3)
        at = r.get('origin', 'gun' if r.get('kind') == 'gun' else 'middle')
        lo, hi = self.bounds()
        if at == 'ground': self.offset[1] = lo[1]
        elif at == 'gun':
            b, t = r.get('bore'), r.get('trigger')
            if given(b):
                c = b if isinstance(b, list) and not isinstance(b[0], dict) else np.mean(self.bounds(self.pick(b)), 0)[:2]
                self.offset[:2] = [c[0], c[1] - BORE]
            if given(t): self.offset[2] = t if not isinstance(t, (dict, list)) else np.mean(self.bounds(self.pick(t)), 0)[2]
        elif at != 'middle' and given(at): self.offset = np.array(at, float) if not isinstance(at, dict) else np.mean(self.bounds(self.pick(at)), 0)
        self.pos = self.pos - self.offset
        self.keep &= ~self.pick(many(r['drop'])) if 'drop' in r else True
        for s in many(r.get('slice', [])): self.slice(s)
        return self

    def slice(self, s):
        """Cuts triangles in two along a plane, so that a box can take one side cleanly."""
        k, at = 'xyz'.index(s['axis']), s['at']
        m = self.keep & (self.pick(s) if set(s) & PICK else True)
        for _ in range(2):                               # a triangle cut once may still have two corners to cut between
            d = self.pos[self.tris][:, :, k] - at
            d[np.abs(d) < 1e-7] = 0
            todo = np.flatnonzero(m & (d.min(1) < 0) & (d.max(1) > 0))
            if not len(todo): break
            t, d = self.tris[todo], d[todo]
            # turn each so that corner 0 is alone on its side, or corner 1 lies on the plane
            sign = np.sign(d)
            alone = np.array([next((i for i in range(3) if a[i] and a[i] != a[(i + 1) % 3] and a[i] != a[(i + 2) % 3]), 0) for a in sign])
            roll = (alone[:, None] + np.arange(3)) % 3
            t, d = np.take_along_axis(t, roll, 1), np.take_along_axis(d, roll, 1)
            n = len(self.pos)
            new = []
            for j in (1, 2):
                w = (d[:, 0] / (d[:, 0] - d[:, j]))[:, None]
                new.append([a[t[:, 0]] * (1 - w) + a[t[:, j]] * w for a in (self.pos, self.nor, self.uv, self.colour)])
            self.pos, self.nor, self.uv, self.colour = [np.concatenate([a, new[0][i], new[1][i]]) for i, a in enumerate((self.pos, self.nor, self.uv, self.colour))]
            p, q = n + np.arange(len(t)), n + len(t) + np.arange(len(t))
            self.tris[todo] = np.stack([t[:, 0], p, q], 1)
            extra = np.concatenate([np.stack([p, t[:, 1], t[:, 2]], 1), np.stack([p, t[:, 2], q], 1)])
            self.tris = np.concatenate([self.tris, extra])
            for name in ('piece', 'lump', 'material', 'bone', 'keep'): setattr(self, name, np.concatenate([getattr(self, name), np.tile(getattr(self, name)[todo], 2)]))
            m = np.concatenate([m, np.tile(m[todo], 2)])
        c = self.pos[self.tris]                          # slivers
        self.keep &= np.linalg.norm(np.cross(c[:, 1] - c[:, 0], c[:, 2] - c[:, 0]), axis=1) > 1e-14

    def parts(self, r):
        """[(part line of the recipe, triangle mask)]. The first part that wants a triangle gets it; "copy" takes it without using it up."""
        left, out = self.keep.copy(), []
        for p in r.get('parts', []):
            m = self.pick(p)                             # nothing to pick: a part made of added shapes only
            m &= self.keep if p.get('copy') else left
            if not p.get('copy'): left &= ~m
            out.append((p, m))
        rest = r.get('rest', 'Body')
        if left.any() and rest != 'drop':
            same = next((i for i, (p, _) in enumerate(out) if p['name'] == rest), None)
            if same is None: out.insert(0, ({'name': rest}, left))
            else: out[same] = (out[same][0], out[same][1] | left)
        return out


def given(q):
    """False for a pick that is still an empty draft, like {"islands": []}."""
    if isinstance(q, dict): return any(v != [] for k, v in q.items() if k in PICK)
    return q is not None and q != []


def many(v): return v if isinstance(v, list) else [v]


def numbers(v):
    """[3, 5, "10-14"]"""
    o = []
    for x in many(v):
        if isinstance(x, str) and '-' in x: a, b = x.split('-'); o += range(int(a), int(b) + 1)
        else: o.append(int(x))
    return o
