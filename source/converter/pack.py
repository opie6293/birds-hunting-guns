"""Finds guns and props, finished ones in the game's folder or new ones from convert.py, and says which parts they wear as they come."""
import json, os
import numpy as np
import gunfile as gf, recipe as rc

GAME = os.environ.get('GAME', 'C:/Program Files (x86)/Steam/steamapps/common/Birds Hunting')
FINISHED = os.path.join(GAME, 'BepInEx', 'plugins', 'BirdsHuntingRifles')
SETTINGS = os.path.join(os.path.dirname(rc.HERE), 'gun-settings')


def folder_of(id):
    """New results win over what is in the game."""
    if os.path.isdir(id): return os.path.abspath(id)
    for at in (os.path.join(rc.models(), 'out', id), os.path.join(rc.models(), 'out', 'props', id), os.path.join(rc.models(), 'out', 'pictures', id), os.path.join(FINISHED, id), os.path.join(FINISHED, 'props', id)):
        if os.path.isdir(at) and any(f.endswith('.gun') for f in os.listdir(at)): return at
    raise FileNotFoundError('no converted model for %s: run convert.py %s first' % (id, id))


def read(path):
    with open(path, encoding='utf-8-sig') as f: return json.load(f)


def settings(id, name, folder=None):
    """gun.json or options.json: from the source folder, else from beside the model."""
    for p in (os.path.join(SETTINGS, id, name), os.path.join(folder or '', name)):
        if os.path.exists(p): return read(p)
    return {}


class Pack:
    def __init__(self, id, choice=None):
        """choice: {slot: option id} for something else than the gun as it comes."""
        self.folder = folder_of(id)
        self.id = os.path.basename(self.folder)
        self.info, self.options = settings(self.id, 'gun.json', self.folder), settings(self.id, 'options.json', self.folder)
        self.guns, self.pieces, self.missing = {}, [], []
        o = self.options
        if o:
            hidden = []
            for name in o.get('always') or []: self.take(o.get('file'), name)
            slots = {}
            for x in o.get('options') or []: slots.setdefault(x['slot'], []).append(x)
            for slot, xs in slots.items():
                want = (choice or {}).get(slot)
                x = next((x for x in xs if x['id'] == want), None) or next((x for x in xs if x.get('isDefault')), xs[0])
                for name in x.get('parts') or []: self.take(x.get('file') or o.get('file'), name)
                hidden += x.get('hides') or []
            self.pieces = [p for p in self.pieces if p[1].name not in hidden]
        if not self.pieces:
            f = next(f for f in sorted(os.listdir(self.folder)) if f.endswith('.gun'))
            self.pieces = [(self.gun(os.path.join(self.folder, f)), p) for p in self.gun(os.path.join(self.folder, f))[0].parts]

    def gun(self, path):
        if path not in self.guns: self.guns[path] = (gf.read_gun(path), os.path.dirname(path))
        return self.guns[path]

    def take(self, file, name):
        here = os.path.join(self.folder, file)
        if not os.path.exists(here): here = os.path.join(os.path.dirname(self.folder), os.path.splitext(file)[0], file)
        if not os.path.exists(here): here = os.path.join(FINISHED, os.path.splitext(file)[0], file)
        p = self.gun(here)[0].find(name) if os.path.exists(here) else None
        if p is None: self.missing.append('%s in %s' % (name, file))
        else: self.pieces.append((self.gun(here), p))

    def into(self, scene, biggest=512, normals=False, sheets=None, **k):
        for (g, folder), p in self.pieces: scene.add_gun(gf.Gun(g.materials, [p]), folder, None, biggest, normals, sheets=sheets, **k)
        return scene

    def bounds(self):
        w = np.concatenate([p.pos + p.pivot for _, p in self.pieces])
        return w.min(0), w.max(0)
