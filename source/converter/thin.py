"""Runs inside Blender for convert.py: thins out parts of a .gun file."""
import os, sys
sys.path.append(os.path.dirname(os.path.abspath(__file__)))
import json
import numpy as np
import bpy, bmesh
import gunfile as gf, glb

src, out, thin = sys.argv[sys.argv.index('--') + 1:]
gun, thin = gf.read_gun(src), json.loads(thin)
bpy.ops.wm.read_factory_settings(use_empty=True)


def mesh(p, name):
    """One vertex per place, so that the surface stays closed; UVs and normals stay with the corners."""
    at = glb.weld(p.pos, 1e-6)
    _, first = np.unique(at, return_index=True)
    t = np.concatenate([t.reshape(-1, 3) for _, t in p.subs])
    mat = np.concatenate([np.full(len(t) // 3, i) for i, (_, t) in enumerate(p.subs)])
    w = at[t]
    good = (w[:, 0] != w[:, 1]) & (w[:, 1] != w[:, 2]) & (w[:, 0] != w[:, 2])
    _, once = np.unique(np.sort(w, 1), axis=0, return_index=True)        # Blender allows no two faces on the same corners
    keep = np.zeros(len(t), bool)
    keep[once] = True
    good &= keep
    t, w, mat = t[good], w[good], mat[good]
    m = bpy.data.meshes.new(name)
    m.from_pydata(p.pos[first].tolist(), [], w.tolist())
    m.polygons.foreach_set('material_index', mat.astype(np.int32))
    for _ in p.subs: m.materials.append(None)
    m.uv_layers.new(name='UVMap').data.foreach_set('uv', p.uv[t.ravel()].ravel())
    m.polygons.foreach_set('use_smooth', np.ones(len(w), bool))
    m.normals_split_custom_set(p.nor[t.ravel()].tolist())
    o = bpy.data.objects.new(name, m)
    bpy.context.scene.collection.objects.link(o)
    return o


for i, p in enumerate(gun.parts):
    want = thin.get(p.name)
    if not want or p.triangles <= want: continue
    full, o = mesh(p, 'full'), mesh(p, 'thin')
    d = o.modifiers.new('thin', 'DECIMATE')
    d.ratio = want / p.triangles
    d.use_collapse_triangulate = True
    n = o.modifiers.new('normals', 'DATA_TRANSFER')
    n.object, n.use_loop_data, n.data_types_loops, n.loop_mapping = full, True, {'CUSTOM_NORMAL'}, 'POLYINTERP_NEAREST'
    m = o.evaluated_get(bpy.context.evaluated_depsgraph_get()).to_mesh()
    m.calc_loop_triangles()
    k = len(m.loop_triangles)
    corner, loop, face = np.empty(k * 3, np.int32), np.empty(k * 3, np.int32), np.empty(k, np.int32)
    m.loop_triangles.foreach_get('vertices', corner); m.loop_triangles.foreach_get('loops', loop); m.loop_triangles.foreach_get('material_index', face)
    pos, nor, uv = np.empty(len(m.vertices) * 3, np.float32), np.empty(len(m.loops) * 3, np.float32), np.empty(len(m.loops) * 2, np.float32)
    m.vertices.foreach_get('co', pos); m.corner_normals.foreach_get('vector', nor); m.uv_layers[0].data.foreach_get('uv', uv)
    v = np.concatenate([pos.reshape(-1, 3)[corner], nor.reshape(-1, 3)[loop], uv.reshape(-1, 2)[loop]], 1)
    _, first, back = np.unique(np.round(v * np.array([1e6] * 3 + [1e3] * 3 + [1e5] * 2)).astype(np.int64), axis=0, return_index=True, return_inverse=True)
    t, v = back.reshape(-1, 3), v[first]
    gun.parts[i] = gf.Part(p.name, p.pivot, v[:, :3], v[:, 3:6], v[:, 6:], [(s, t[face == j].ravel()) for j, (s, _) in enumerate(p.subs) if (face == j).any()])
    for x in (full, o): bpy.data.objects.remove(x)
gf.write_gun(out, gun)
