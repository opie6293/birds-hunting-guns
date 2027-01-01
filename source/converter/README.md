# Model converter

Turns a downloaded model (GLB, glTF, FBX, OBJ, BLEND) into the mod's `.gun` file, its pictures and its shop icon.

It needs nothing but Blender 5.2, for the Python inside it. Blender itself is only started for files it has to read or thin out.

```bash
PY="/c/Program Files/Blender Foundation/Blender 5.2/5.2/python/bin/python.exe"
export MODELS=C:/path/to/models        # downloads in glb/, results in out/, pictures to look at in look/. Default: the folder models beside source
```

Always start it with `-I`. `inspect.py` has the name of a module of Python's own; without `-I` other programs could pick it up.

## One model, step by step

1. Put the download in `$MODELS/glb/<id>.glb`. A draft recipe is in `recipes/<id>.json`.
2. `"$PY" -I inspect.py <id>` and look at `look/<id>_look.png`. Set `muzzle` and `up` until "left" shows the left side with the muzzle to the left. Run it again.
3. Look at `<id>_islands.png` (every connected piece has a number). Put the numbers into `bore`, `trigger` and the parts. Close-ups: `--islands 28,42`, `--pieces 3`, `--box=-0.1,-0.03,-0.13,0.1,0.12,0.16 --views right,top`.
4. `"$PY" -I convert.py <id>`. Lines with `!` need attention. Several ids at once run side by side; `--all` takes every recipe whose download is there.
5. `"$PY" -I preview.py <id> --json <gun.json>` and look at `look/<id>_preview.png`: beside the AKMN in the same light, the places from gun.json as crosses, and the view through the sights. `--beside r870` for another gun.
6. `"$PY" -I icon.py <id>` writes `icon.png` beside the .gun.
7. Show it in the game with the test harness: `bhtest.exe run ... --add <folder with .gun, pictures, icon.png, gun.json, options.json>`.

`recipes/ppsh.json` is a finished example. Results lie as in the plugin folder: `out/<id>/` for guns, `out/props/<id>/` for props. The PNG pictures are turned into `.bc` by the game (`bhtest.exe bake <folder>`).

| File | |
|---|---|
| `inspect.py`, `convert.py`, `preview.py`, `icon.py` | the steps above; `-h` shows their options |
| `export_glb.py` | the way back, .gun to GLB: `export_glb.py akmn.gun akmn.glb [parts]` |
| `fix_green.py` | turns upside-down normal maps of finished guns over, see "Green up" |
| `gunfile.py`, `glb.py`, `recipe.py`, `pack.py` | read and write .gun, .bc and PNG; read GLB; recipes; finished guns with their options |
| `draw.py`, `checks.py`, `thin.py`, `font.png` | the drawing; the checks; thinning out in Blender; letters for the drawings |

`icon.py` and `preview.py` compare with the guns of the installed mod. Another place: the variable `GAME`.

## Recipes

Space: +X right, +Y up, +Z muzzle, metres. With `bore` and `trigger` set, the bore lies at x 0, y 0.004 and the trigger at z 0. Until then 0 is the middle of the model. All numbers in a recipe are in this space.

| Line | |
|---|---|
| `id`, `kind` | `gun`, `prop` or `picture` (only for ammo pictures) |
| `glb` | another download's id or a path, when it is not `<id>.glb`; `null`: made of `add` only |
| `title`, `credit`, `notes` | for people |
| `muzzle`, `up` | where the muzzle (front) and the top point in the file: `"-x"` |
| `straighten` | pick: the long axis of these islands becomes the direction of the bore |
| `turn` | `[x, y, z]` degrees, Unity's order, after that |
| `length`, `height`, `width` | real size of the whole thing in metres, or `{"islands": [3], "metres": 0.26}` for a piece with a known size |
| `bore`, `trigger` | pick whose middle it is, or `[x, y]` and `z` |
| `origin` | for props: `middle`, `ground` (on the ground below the middle), `[x, y, z]` or a pick |
| `drop` | picks that are left out |
| `slice` | `[{"axis": "z", "at": 0.1, "islands": [4]}]` cuts triangles along a plane, so that a `box` can take one side |
| `parts` | `[{"name": "Bolt", "islands": [28, 42], "pivot": [0, 0, 0]}]`, see below |
| `rest` | name of the part that gets everything else (`Body`), or `"drop"` |
| `materials` | `{"name in the file*": "newName"}` or `{..: {"name", "size", "colour", "bright", "metal", "smooth", "smoothScale", "normal", "flipGreen", "plain", "keepSize", "paint"}}` |
| `paint` inside a material | `[{"box": [x0, y0, x1, y1]}, {"at": [x, y], "radius": r, "from": [x, y], "pictures": ["base", "normal"], "soft": 0.08}]`: hides an emblem in all its pictures. Places count from the top left corner, as shares or, above 1, as pixels of the source picture. Filled smoothly from the rim with the grain found there, or with what lies around `from` |
| `plain` inside a material | `true`: no picture, its colours go onto the small palette that such materials share. If it has a picture, each triangle takes the colour in its middle, unless `colour` names one |
| `pad`, `enlarge` inside a material | `"pad": true` fills what no triangle uses with the nearest used colours, so that the small copies of the picture do not turn dark; `"enlarge": 4` makes every pixel 4 x 4, so that small pixel pictures survive the packing (keeps the size) |
| `finishes` inside a material | `{"barrettTan": {"colour": [0.5, 0.4, 0.3], "level": 0.024, "detail": 0.6, "metal": 0, "smooth": 0.4}}`: writes `barrettTan_color.png` and `_mask.png` for a "Finish" option (`"swaps": [{"material": "barrettBody", "color": "barrettTan", "mask": "barrettTan"}]`). `level` is the plain surface's linear brightness; brighter scratches and coloured spots such as brass stay |
| `ownMaterial` | `{"pythonGrip": {pick}}`: these pieces get a material of their own with their own cut of the pictures, so that a finish which tints the steel leaves the wood alone. `materials` may say more about it under the new name |
| `add` | made shapes: `{"part", "lathe": [[z, radius], ...], "sides"}` or `{"part", "box": [x, y, z], "bevel": 0.002}` (broken edges), with `at`, `turn`, `colour`, `metal`, `smooth`. Instead of a colour `"like": {"material": "pythonSteel", "uv": [u, v], "spread": 0.3}` wears a spot of a picture that is there: u = uv[0] + (x + 0.618 z) spread, v = uv[1] + (y + 0.382 z) spread, v from the bottom; with `"of": "name in the file"` it is a copy under the new name, which `materials` may tint |
| `maxTexture`, `maskTexture`, `triangles` | upper limits. Pictures that hold no detail are made smaller by themselves |
| `pose` | `{"animation": "Fly", "time": 0.2}`; otherwise the rest pose |
| `icon` | `{"yaw", "pitch", "size"}` for the icon of a prop |
| `expect` | `{"length": 0.843}`: a warning when the result is off |

A pick says which triangles: `islands` (`[3, "10-14"]`), `pieces`, `object`, `material`, `bone` (names with `*`), `box` (`[[x, y, z], [x, y, z]]`, `null` = open), `not`, `any`. Lines in one pick must all be true. A list of picks is any of them. An empty list is a draft: it is skipped with a warning.

Parts take triangles in the order they are written. Further lines: `pivot` (`null` = middle of the part, or a pick), `shift`, `turn`, `scale` (a number or [x, y, z]), `triangles`, `copy` (takes without using up), `wears` (another material), `hollow` (`[x, y, radius]`: nothing may stand in this tube along z, to look through a scope). For downloads that were drawn from both sides, which the game does not do: `flip` (the part is inside out), `flat` (its normals are no good, every triangle gets its own), `twoSided` (every triangle a second time from behind). Pivots as in the guns that are there: 0, 0, 0 for everything that slides or comes off, the pin for `Trigger` and `Hammer`.

## What was found out about the formats

**.gun**: exactly what `GunModel.Load` reads. Reading and writing all 13 files of 0.4.0 gives the same bytes.

**.bc**: `BCT1`, width, height, mips, Unity's format number, then the mips from the largest down, bottom row first.

| Picture | Format | Red | Green | Blue | Alpha |
|---|---|---|---|---|---|
| `_color` | DXT1 (10), sRGB | colour | colour | colour | none |
| `_mask` | DXT5 (12), linear | metal | occlusion | 0 | smoothness |
| `_normal.bc` | DXT5 (12), linear | 255 | y | 255 | x |
| `_normal.png` | as usual | x | y | z | 255 |

- Mask and normal PNGs need their fourth channel, otherwise Unity packs them as DXT1.
- From glTF: metal = blue, smoothness = 1 - green of metallicRoughness, occlusion = red of the occlusion picture.
- The fourth channel is not a transparency here. A PNG reader that multiplies colour by alpha spoils the mask; `gunfile.read_png` switches that off.
- Sizes in 0.4.0: 1024 or 2048 for gun bodies, 1024 or less for masks, 256 to 512 for small parts. 2000 to 5000 pixels per metre on what is seen up close.

**Left and right**: glTF is right-handed, Unity left-handed. The axes are mapped with right = forward x up in the file's numbers. That mirrors the numbers, not the thing, and the corners of each triangle are written in reverse order. UV: v = 1 - v of glTF.
Checked with AKMN, AR-15 and Desert Eagle turned into GLB and back from three directions (largest difference 0.0003), with the lettering of the Desert Eagle read in Blender, and with the PPSh-41 in the game: cocking handle on the right.

**Green up**: the game wants normal maps with green up (+v), like glTF. Checked in the game with a real bump and dent beside the same shapes as normal maps: green up matches, green down turns bumps into dents.
Downloads often have green down all the same. `checks.green` finds out: the slopes of a real surface have no curl, which is only true for the right direction. Above 0 is up, below 0 is down; +0.97 and -0.97 for a made bump, usually 0.1 to 0.7 for real maps. `convert.py` turns a map over below -0.05 and says so; `flipGreen` in the recipe overrules it.
Most guns of 0.4.0 have green down (56 of 79 maps). `fix_green.py <mod folder> <output folder>` writes corrected copies without loss.
