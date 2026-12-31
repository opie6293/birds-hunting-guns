# For tinkerers

- `mod/` is the C# code of the mod (BepInEx 5 plugin, Harmony patches). `bash build.sh` builds it.
- `gun-settings/` are the numbers of each gun: prices, magazine sizes, where the hands go, which parts exist. They sit in the mod's folder in the game; the game reads them at every start.
- `make-zip.sh` puts the download together from an installed mod folder and the BepInEx zip.

The models and textures are only in the download under **Releases**, not here. The game's own files are not included anywhere.
