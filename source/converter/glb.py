"""Reads a .glb or .gltf: shapes in the pose they are saved in, materials and pictures. Needs only numpy.
Other files (.fbx, .obj, .blend) and packed shapes (Draco, meshopt) are turned into a plain .glb by Blender first."""
import json, os, struct, subprocess, sys, tempfile, hashlib
import numpy as np
import gunfile as gf

KINDS = {5120: np.int8, 5121: np.uint8, 5122: np.int16, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
WIDTH = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT2': 4, 'MAT3': 9, 'MAT4': 16}


def blender():
    """blender.exe beside the Python this runs in, or from the variable BLENDER."""
    if os.environ.get('BLENDER'): return os.environ['BLENDER']
    at = os.path.abspath(sys.executable)
    for _ in range(6):
        at = os.path.dirname(at)
        for name in ('blender.exe', 'blender'):
            if os.path.isfile(os.path.join(at, name)): return os.path.join(at, name)
    return 'blender'


def python():
    """The Python that comes with Blender, also when this runs inside blender.exe."""
    if 'python' in os.path.basename(sys.executable).lower(): return sys.executable
    import glob
    hit = glob.glob(os.path.join(os.path.dirname(blender()), '*', 'python', 'bin', 'python*'))
    return next((h for h in hit if os.path.basename(h) in ('python.exe', 'python3', 'python')), sys.executable)


def quat(q):
    x, y, z, w = q / max(1e-12, np.linalg.norm(q))
    return np.array([[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)], [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)], [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]])


class Piece:
    """One object with one material. pos, nor: world space of the file (metres, y up, right-handed)."""
    def __init__(self, **k): self.__dict__.update(k)


class Model:
    def __init__(self, path, animation=None, time=0.0):
        self.path = path
        self.load(path)
        if {'KHR_draco_mesh_compression', 'EXT_meshopt_compression'} & set(self.json.get('extensionsRequired', [])): self.load(plain(path))
        self.pose(animation, time)
        self.read_materials()
        self.read_pieces()

    def load(self, path):
        if os.path.splitext(path)[1].lower() not in ('.glb', '.gltf'): path = plain(path)
        with open(path, 'rb') as f: b = f.read()
        self.folder, self.bin = os.path.dirname(path), None
        if b[:4] == b'glTF':
            at = 12
            while at + 8 <= len(b):
                n, kind = struct.unpack_from('<II', b, at)
                if kind == 0x4E4F534A: self.json = json.loads(b[at + 8:at + 8 + n])
                elif kind == 0x004E4942 and self.bin is None: self.bin = b[at + 8:at + 8 + n]
                at += 8 + n
        else: self.json = json.loads(b)
        self.nodes = self.json.get('nodes', [])
        self.buffers = {}

    def buffer(self, i):
        if i not in self.buffers:
            u = self.json['buffers'][i].get('uri')
            if u is None: self.buffers[i] = self.bin
            elif u.startswith('data:'):
                import base64
                self.buffers[i] = base64.b64decode(u.split(',', 1)[1])
            else:
                from urllib.parse import unquote
                with open(os.path.join(self.folder, unquote(u)), 'rb') as f: self.buffers[i] = f.read()
        return self.buffers[i]

    def view(self, i):
        v = self.json['bufferViews'][i]
        o = v.get('byteOffset', 0)
        return memoryview(self.buffer(v.get('buffer', 0)))[o:o + v['byteLength']], v.get('byteStride')

    def accessor(self, i, as_float=False):
        a = self.json['accessors'][i]
        kind, wide, n = np.dtype(KINDS[a['componentType']]), WIDTH[a['type']], a['count']

        def grab(view, offset, kind, wide, n):
            raw, stride = self.view(view)
            size = kind.itemsize * wide
            if stride and stride != size:
                r = np.frombuffer(raw, np.uint8)
                return r[(offset + np.arange(n)[:, None] * stride + np.arange(size)).ravel()].view(kind).reshape(n, wide)
            return np.frombuffer(raw, kind, n * wide, offset).reshape(n, wide)
        o = grab(a['bufferView'], a.get('byteOffset', 0), kind, wide, n) if 'bufferView' in a else np.zeros((n, wide), kind)
        if 'sparse' in a:
            s = a['sparse']
            o = o.copy()
            o[grab(s['indices']['bufferView'], s['indices'].get('byteOffset', 0), np.dtype(KINDS[s['indices']['componentType']]), 1, s['count'])[:, 0]] = grab(s['values']['bufferView'], s['values'].get('byteOffset', 0), kind, wide, s['count'])
        if as_float and kind != np.float32:
            o = o.astype(np.float32)
            if a.get('normalized'): o = np.maximum(o / np.iinfo(kind).max, -1)
        return o

    # ---- where everything is

    def pose(self, animation=None, time=0.0):
        n = len(self.nodes)
        local = [dict(t=np.array(x.get('translation', [0, 0, 0]), float), r=np.array(x.get('rotation', [0, 0, 0, 1]), float), s=np.array(x.get('scale', [1, 1, 1]), float)) for x in self.nodes]
        moved = set()
        if animation is not None:
            found = [a for i, a in enumerate(self.json.get('animations', [])) if animation in (i, a.get('name'))]
            if not found: raise ValueError('no animation %r; there are: %s' % (animation, [a.get('name') for a in self.json.get('animations', [])]))
            for c in found[0]['channels']:
                what = {'translation': 't', 'rotation': 'r', 'scale': 's'}.get(c['target']['path'])
                if what is None or 'node' not in c['target']: continue
                s = found[0]['samplers'][c['sampler']]
                at, v = self.accessor(s['input'], True)[:, 0], self.accessor(s['output'], True).astype(float)
                if s.get('interpolation') == 'CUBICSPLINE': v = v.reshape(len(at), 3, -1)[:, 1]
                i = int(np.clip(np.searchsorted(at, time, 'right') - 1, 0, len(at) - 1))
                j = min(i + 1, len(at) - 1)
                k = 0 if j == i or s.get('interpolation') == 'STEP' else float(np.clip((time - at[i]) / (at[j] - at[i]), 0, 1))
                b = -v[j] if what == 'r' and v[i] @ v[j] < 0 else v[j]
                local[c['target']['node']][what] = v[i] * (1 - k) + b * k
                moved.add(c['target']['node'])
        self.parent = {c: i for i, x in enumerate(self.nodes) for c in x.get('children', [])}
        self.world = [None] * n

        def place(i):
            if self.world[i] is None:
                if 'matrix' in self.nodes[i] and i not in moved: m = np.array(self.nodes[i]['matrix'], float).reshape(4, 4).T
                else:
                    m = np.eye(4)
                    m[:3, :3] = quat(local[i]['r']) * local[i]['s']
                    m[:3, 3] = local[i]['t']
                self.world[i] = place(self.parent[i]) @ m if i in self.parent else m
            return self.world[i]
        sys.setrecursionlimit(max(5000, n + 1000))
        for i in range(n): place(i)

    def name(self, i): return self.nodes[i].get('name') or 'node%d' % i

    def route(self, i):
        r = [self.name(i)]
        while i in self.parent:
            i = self.parent[i]
            r.append(self.name(i))
        return '/'.join(reversed(r))

    # ---- shapes

    def read_pieces(self):
        self.pieces = []
        scene = self.json.get('scenes', [{}])[self.json.get('scene', 0)]
        todo, seen = list(reversed(scene.get('nodes', range(len(self.nodes))))), set()
        while todo:
            i = todo.pop()
            if i in seen: continue
            seen.add(i)
            x = self.nodes[i]
            todo += reversed(x.get('children', []))
            if 'mesh' not in x: continue
            mesh = self.json['meshes'][x['mesh']]
            for k, prim in enumerate(mesh['primitives']):
                if prim.get('mode', 4) not in (4, 5, 6) or 'POSITION' not in prim['attributes']: continue
                p = self.piece(i, x, mesh, prim)
                if p is not None and len(p.tris):
                    p.number = len(self.pieces)
                    self.pieces.append(p)

    def piece(self, i, node, mesh, prim):
        at = prim['attributes']
        pos = self.accessor(at['POSITION'], True).astype(np.float64)
        nor = self.accessor(at['NORMAL'], True).astype(np.float64) if 'NORMAL' in at else None
        if node.get('weights') or mesh.get('weights'):
            for w, t in zip(node.get('weights') or mesh['weights'], prim.get('targets', [])):
                if w and 'POSITION' in t: pos = pos + w * self.accessor(t['POSITION'], True)
                if w and nor is not None and 'NORMAL' in t: nor = nor + w * self.accessor(t['NORMAL'], True)
        idx = self.accessor(prim['indices'])[:, 0].astype(np.int64) if 'indices' in prim else np.arange(len(pos))
        mode = prim.get('mode', 4)
        if mode == 5:
            t = np.stack([idx[:-2], idx[1:-1], idx[2:]], 1)
            t[1::2] = t[1::2, ::-1]
        elif mode == 6: t = np.stack([np.full(len(idx) - 2, idx[0]), idx[1:-1], idx[2:]], 1)
        else: t = idx[:len(idx) // 3 * 3].reshape(-1, 3)
        bones, bone = [], None
        if 'skin' in node and 'JOINTS_0' in at:
            s = self.json['skins'][node['skin']]
            bind = self.accessor(s['inverseBindMatrices'], True).reshape(-1, 4, 4).transpose(0, 2, 1).astype(float) if 'inverseBindMatrices' in s else np.tile(np.eye(4), (len(s['joints']), 1, 1))
            m = np.stack([self.world[j] @ b for j, b in zip(s['joints'], bind)])
            j, w = self.accessor(at['JOINTS_0']).astype(int), self.accessor(at['WEIGHTS_0'], True).astype(float)
            if 'JOINTS_1' in at: j, w = np.concatenate([j, self.accessor(at['JOINTS_1']).astype(int)], 1), np.concatenate([w, self.accessor(at['WEIGHTS_1'], True).astype(float)], 1)
            w = w / np.maximum(w.sum(1, keepdims=True), 1e-9)
            M = np.einsum('vj,vjab->vab', w, m[j])
            bones, bone = [self.name(k) for k in s['joints']], j[np.arange(len(j)), w.argmax(1)]
        else: M = np.broadcast_to(self.world[i], (len(pos), 4, 4))
        pos = np.einsum('vab,vb->va', M[:, :3, :3], pos) + M[:, :3, 3]
        if np.linalg.det(M[0, :3, :3]) < 0: t = t[:, ::-1]
        good = (t[:, 0] != t[:, 1]) & (t[:, 1] != t[:, 2]) & (t[:, 0] != t[:, 2])
        t = t[good]
        if nor is not None:
            try: nor = np.einsum('vba,vb->va', np.linalg.inv(M[:, :3, :3]), nor)
            except np.linalg.LinAlgError: nor = None
        if nor is None: nor, had = smooth(pos, t), False
        else:
            size, had = np.linalg.norm(nor, axis=1, keepdims=True), True
            if (size < 1e-9).any(): nor = np.where(size < 1e-9, smooth(pos, t), nor)
            nor = nor / np.maximum(np.linalg.norm(nor, axis=1, keepdims=True), 1e-20)
        mat = prim.get('material')
        m = self.materials[mat] if mat is not None else self.materials[-1]
        uv = None
        if m['uv'] is not None and 'TEXCOORD_%d' % m['uv'] in at:
            uv = self.accessor(at['TEXCOORD_%d' % m['uv']], True).astype(np.float64)
            if m['shift'] is not None:                   # KHR_texture_transform
                o, r, s = m['shift']
                c, n = np.cos(r), np.sin(r)
                uv = np.stack([uv[:, 0] * s[0] * c + uv[:, 1] * s[1] * n + o[0], -uv[:, 0] * s[0] * n + uv[:, 1] * s[1] * c + o[1]], 1)
            uv = np.stack([uv[:, 0], 1 - uv[:, 1]], 1)   # glTF counts v from the top, Unity from the bottom
        colour = self.accessor(at['COLOR_0'], True)[:, :3].astype(np.float64) if 'COLOR_0' in at else None
        if colour is not None and np.ptp(colour, 0).max() < 1e-3 and colour.min() > 0.999: colour = None
        return Piece(node=i, object=self.name(i), mesh=mesh.get('name', ''), route=self.route(i), material=m['index'], pos=pos, nor=nor, had_normals=had, uv=uv, colour=colour, tris=t, bones=bones, bone=bone)

    # ---- materials and pictures

    def read_materials(self):
        self.materials, self.images = [], {}
        for i, m in enumerate(self.json.get('materials', []) + [{'name': 'none'}]):
            p, ext = m.get('pbrMetallicRoughness', {}), m.get('extensions', {})
            old = ext.get('KHR_materials_pbrSpecularGlossiness')
            base = (old or p).get('diffuseTexture' if old else 'baseColorTexture')
            tex = [base, p.get('metallicRoughnessTexture') if not old else old.get('specularGlossinessTexture'), m.get('normalTexture'), m.get('occlusionTexture'), m.get('emissiveTexture')]
            lead = next((t for t in tex if t), None)
            moved = (lead or {}).get('extensions', {}).get('KHR_texture_transform')
            uv = None if lead is None else (moved or {}).get('texCoord', lead.get('texCoord', 0))

            def same(t):                                 # only pictures that lie like the first one can be used: a .gun has one set of UVs
                if not t: return False
                x = t.get('extensions', {}).get('KHR_texture_transform') or {}
                if {k: v for k, v in x.items() if k != 'texCoord'} != {k: v for k, v in (moved or {}).items() if k != 'texCoord'}: return False
                return self.equal_uv(i, uv, x.get('texCoord', t.get('texCoord', 0)))
            left = [n for n, t in zip(('colour', 'metal/rough', 'normal', 'occlusion', 'emissive'), tex) if t and not same(t)]
            b, mr, n, o, e = [self.source(t) if same(t) else None for t in tex]
            self.materials.append(dict(index=i, name=m.get('name') or 'material%d' % i, colour=np.array((old or p).get('diffuseFactor' if old else 'baseColorFactor', [1, 1, 1, 1]), float), metal=p.get('metallicFactor', 1.0) if not old else 0.0, rough=p.get('roughnessFactor', 1.0),
                                       specular=np.array(old.get('specularFactor', [1, 1, 1]), float) if old else None, gloss=old.get('glossinessFactor', 1.0) if old else None,
                                       base=b, mr=mr, normal=n, normal_scale=(m.get('normalTexture') or {}).get('scale', 1.0), occlusion=o, occlusion_strength=(m.get('occlusionTexture') or {}).get('strength', 1.0),
                                       emissive=e, glow=np.array(m.get('emissiveFactor', [0, 0, 0]), float) * ext.get('KHR_materials_emissive_strength', {}).get('emissiveStrength', 1.0), alpha=m.get('alphaMode', 'OPAQUE'), cutoff=m.get('alphaCutoff', 0.5), two_sided=m.get('doubleSided', False),
                                       uv=uv, shift=None if moved is None else (moved.get('offset', [0, 0]), moved.get('rotation', 0.0), moved.get('scale', [1, 1])), other_uv=left, see_through='KHR_materials_transmission' in ext))

    def equal_uv(self, material, a, b):
        """Sketchfab gives every picture a UV set of its own, mostly copies of one: those count as the same."""
        if a == b: return True
        for mesh in self.json['meshes']:
            for p in mesh['primitives']:
                if p.get('material') != material: continue
                x, y = p['attributes'].get('TEXCOORD_%d' % a), p['attributes'].get('TEXCOORD_%d' % b)
                if x is None or y is None or (x != y and np.abs(self.accessor(x, True) - self.accessor(y, True)).max() > 1e-4): return False
        return True

    def source(self, t):
        x = self.json['textures'][t['index']]
        for e in ('EXT_texture_webp', 'KHR_texture_basisu'):
            if e in x.get('extensions', {}) and 'source' not in x: return x['extensions'][e]['source']
        return x.get('source')

    def image_bytes(self, i):
        x = self.json['images'][i]
        if 'bufferView' in x: return bytes(self.view(x['bufferView'])[0]), {'image/jpeg': '.jpg', 'image/webp': '.webp'}.get(x.get('mimeType'), '.png')
        if x['uri'].startswith('data:'):
            import base64
            return base64.b64decode(x['uri'].split(',', 1)[1]), '.jpg' if 'jpeg' in x['uri'][:30] else '.png'
        from urllib.parse import unquote
        with open(os.path.join(self.folder, unquote(x['uri'])), 'rb') as f: return f.read(), os.path.splitext(x['uri'])[1]

    def image(self, i):
        """(h, w, 4) bytes, first row = top."""
        if i not in self.images: self.images[i] = gf.decode(*self.image_bytes(i))
        return self.images[i]


def smooth(pos, tris):
    """Normals for a file that has none: flat where vertices are split, round where they are shared."""
    n = np.cross(pos[tris[:, 1]] - pos[tris[:, 0]], pos[tris[:, 2]] - pos[tris[:, 0]])
    o = np.zeros_like(pos)
    for k in range(3):
        for c in range(3): o[:, c] += np.bincount(tris[:, k], n[:, c], len(pos))
    size = np.linalg.norm(o, axis=1, keepdims=True)
    return np.where(size > 1e-20, o / np.maximum(size, 1e-20), [0, 1, 0])


def weld(pos, step=None):
    """Number of the place each vertex is at; vertices closer than step share it."""
    if step is None: step = max(1e-9, np.ptp(pos, 0).max() * 2e-6)
    key = np.round((pos - pos.min(0)) / step).astype(np.int64)
    return np.unique(key, axis=0, return_inverse=True)[1].reshape(-1)


def islands(pos, tris):
    """Which connected lump every triangle belongs to, 0 = the one with the most triangles."""
    at = weld(pos)
    t = at[tris]
    label = np.arange(at.max() + 1)
    while True:                                          # every place takes the lowest number among its neighbours
        low = label[t].min(1)
        new = label.copy()
        for k in range(3): np.minimum.at(new, t[:, k], low)
        new = new[new]
        if (new == label).all(): break
        label = new
    _, lump, n = np.unique(label[t[:, 0]], return_inverse=True, return_counts=True)
    order = np.argsort(-n, kind='stable')
    rank = np.empty_like(order)
    rank[order] = np.arange(len(order))
    return rank[lump.reshape(-1)]


PLAIN = """
import bpy, sys, os
src, out = sys.argv[sys.argv.index('--') + 1:]
bpy.ops.wm.read_factory_settings(use_empty=True)
e = os.path.splitext(src)[1].lower()
if e in ('.glb', '.gltf'): bpy.ops.import_scene.gltf(filepath=src)
elif e == '.fbx': bpy.ops.import_scene.fbx(filepath=src) if hasattr(bpy.ops.import_scene, 'fbx') else bpy.ops.wm.fbx_import(filepath=src)
elif e == '.obj': bpy.ops.wm.obj_import(filepath=src)
elif e == '.blend': bpy.ops.wm.open_mainfile(filepath=src)
else: raise SystemExit('cannot read ' + e)
bpy.ops.export_scene.gltf(filepath=out, export_format='GLB', export_yup=True, export_animations=True, export_draco_mesh_compression_enable=False)
"""


def plain(path):
    """A plain .glb made from any file Blender reads. Kept in the temp folder until the file changes."""
    at = os.path.join(tempfile.gettempdir(), 'birdshunting-converter')
    os.makedirs(at, exist_ok=True)
    s = os.stat(path)
    out = os.path.join(at, hashlib.sha1(('%s %d %d' % (os.path.abspath(path), s.st_size, s.st_mtime_ns)).encode()).hexdigest()[:16] + '.glb')
    if not os.path.exists(out):
        script = os.path.join(at, 'plain.py')
        with open(script, 'w') as f: f.write(PLAIN)
        r = subprocess.run([blender(), '-b', '--factory-startup', '--python-exit-code', '1', '--python', script, '--', os.path.abspath(path), out], capture_output=True, text=True)
        if not os.path.exists(out): raise ValueError('Blender could not read %s:\n%s' % (path, (r.stdout + r.stderr)[-2000:]))
    return out
