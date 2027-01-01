"""The way back: a .gun with its pictures as a .glb that Blender and every viewer opens. Also the converter's own test piece.

    python -I export_glb.py <folder>/<name>.gun out.glb [Part Part ...]
"""
import os, sys
_here = os.path.dirname(os.path.abspath(__file__))
sys.path[:] = [p for p in sys.path if os.path.abspath(p or '.') != _here] + [_here]
import json, struct, tempfile
import numpy as np
import checks, gunfile as gf, recipe as rc


def export(path, out, parts=None, muzzle='+z', up='+y', biggest=1024, fix_green=True):
    g, folder = gf.read_gun(path), os.path.dirname(path)
    f, u = rc.axis(muzzle), rc.axis(up)
    M = np.stack([np.cross(f, u), u, f])                 # rig = M @ glTF
    J = {'asset': {'version': '2.0', 'generator': 'birds hunting guns'}, 'scene': 0, 'scenes': [{'nodes': []}], 'nodes': [], 'meshes': [], 'materials': [], 'textures': [], 'images': [], 'samplers': [{}], 'accessors': [], 'bufferViews': [], 'buffers': []}
    blob = bytearray()

    def view(b, target=None):
        while len(blob) % 4: blob.append(0)
        J['bufferViews'].append({'buffer': 0, 'byteOffset': len(blob), 'byteLength': len(b), **({'target': target} if target else {})})
        blob.extend(b)
        return len(J['bufferViews']) - 1

    def accessor(a, kind, target, limits=False):
        x = {'bufferView': view(a.tobytes(), target), 'componentType': 5125 if a.dtype.kind in 'iu' else 5126, 'count': len(a), 'type': kind}
        if limits: x.update(min=a.min(0).tolist(), max=a.max(0).tolist())
        J['accessors'].append(x)
        return len(J['accessors']) - 1

    def texture(a):
        with tempfile.TemporaryDirectory() as t:
            gf.write_png(t + '/a.png', a)
            with open(t + '/a.png', 'rb') as f: b = f.read()
        J['images'].append({'bufferView': view(b), 'mimeType': 'image/png'})
        J['textures'].append({'source': len(J['images']) - 1, 'sampler': 0})
        return {'index': len(J['textures']) - 1}
    used = sorted({m for p in g.parts if parts is None or p.name in parts for m, _ in p.subs})
    number = {m: i for i, m in enumerate(used)}
    for m in used:
        c, k, n = [gf.picture(os.path.join(folder, g.materials[m] + e), biggest) for e in ('_color', '_mask', '_normal')]
        o = {'name': g.materials[m], 'pbrMetallicRoughness': {}}
        if c is not None: o['pbrMetallicRoughness']['baseColorTexture'] = texture(c[..., :3])
        if k is not None:
            t = texture(np.stack([k[..., 1], 255 - k[..., 3], k[..., 0]], -1))
            o['pbrMetallicRoughness']['metallicRoughnessTexture'] = t
            o['occlusionTexture'] = t
        if n is not None:
            if fix_green and checks.green(n) < -0.05: n[..., 1] = 255 - n[..., 1]
            x, y = n[..., 3] / 127.5 - 1, n[..., 1] / 127.5 - 1
            o['normalTexture'] = texture(np.stack([n[..., 3], n[..., 1], ((np.sqrt(np.maximum(0, 1 - x * x - y * y)) + 1) * 127.5 + 0.5).astype(np.uint8)], -1))
        J['materials'].append(o)
    for p in g.parts:
        if parts is not None and p.name not in parts: continue
        at = {'POSITION': accessor((p.pos @ M).astype('<f4'), 'VEC3', 34962, True), 'NORMAL': accessor((p.nor @ M).astype('<f4'), 'VEC3', 34962), 'TEXCOORD_0': accessor(np.stack([p.uv[:, 0], 1 - p.uv[:, 1]], 1).astype('<f4'), 'VEC2', 34962)}
        J['meshes'].append({'name': p.name, 'primitives': [{'attributes': at, 'indices': accessor(t.reshape(-1, 3)[:, ::-1].astype('<u4').reshape(-1, 1), 'SCALAR', 34963), 'material': number[m]} for m, t in p.subs]})
        J['scenes'][0]['nodes'].append(len(J['nodes']))
        J['nodes'].append({'name': p.name, 'mesh': len(J['meshes']) - 1, 'translation': [float(v) for v in p.pivot @ M]})
    J['buffers'] = [{'byteLength': len(blob)}]
    j = json.dumps(J).encode()
    j += b' ' * (-len(j) % 4)
    blob += b'\0' * (-len(blob) % 4)
    with open(out, 'wb') as f: f.write(struct.pack('<4sIIII', b'glTF', 2, 28 + len(j) + len(blob), len(j), 0x4E4F534A) + j + struct.pack('<II', len(blob), 0x004E4942) + blob)


if __name__ == '__main__':
    if len(sys.argv) < 3 or sys.argv[1].startswith('-'): raise SystemExit('export_glb.py <gun file> <out.glb> [part names]')
    export(sys.argv[1], sys.argv[2], sys.argv[3:] or None)
