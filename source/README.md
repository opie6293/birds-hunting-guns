# For tinkerers

- `mod/` is the C# code of the mod (BepInEx 5 plugin, Harmony patches). `bash build.sh` builds it.
- `gun-settings/` are the numbers of each gun: prices, magazine sizes, where the hands go, which parts exist. They sit in the mod's folder in the game; the game reads them at every start.
- `prop-settings/` are the numbers of birds and things that are no guns, `sounds-new/` the sounds added in 0.5.0 and the scripts that made them.
- `converter/` turns a downloaded 3D model into the mod's own format. `test-harness/` runs the mod in a separate copy of the game and takes pictures. Each has its own README.
- `put-together.sh` makes a finished mod folder from the last version, the converted models and everything above. `make-zip.sh` makes the download from that folder and the BepInEx zip.

The models and textures are only in the download under **Releases**, not here. The game's own files are not included anywhere.
