# make-zip.sh <mod folder> <BepInEx zip> <out folder> : puts the download for players together
#   <mod folder>  a finished BirdsHuntingRifles folder, as installed in the game
#   <BepInEx zip> BepInEx_win_x64_5.4.23.6.zip from https://github.com/BepInEx/BepInEx/releases
set -e
REPO="$(cd "$(dirname "$0")/.." && pwd)"; MOD="$1"; LOADER="$2"; OUT="$3"; T="$OUT/Birds Hunting Guns"
echo "6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755 *$LOADER" | sha256sum -c --quiet
rm -rf "$T" "$OUT/Birds-Hunting-Guns.zip"; mkdir -p "$T/mod files/BepInEx/plugins"
cp "$REPO/installer/Install.bat" "$REPO/installer/Uninstall.bat" "$REPO/installer/READ ME.txt" "$T/"
cp "$REPO/installer/setup.ps1" "$T/mod files/"
unzip -q "$LOADER" -d "$T/mod files"
cp -r "$MOD" "$T/mod files/BepInEx/plugins/BirdsHuntingRifles"
rm -f "$T/mod files/BepInEx/plugins/BirdsHuntingRifles/loader-came-with-this-mod.txt"
cp "$REPO/CREDITS.txt" "$T/mod files/BepInEx/plugins/BirdsHuntingRifles/CREDITS.txt"; cp "$REPO/CREDITS.txt" "$T/"
cp -r "$REPO/licenses" "$T/mod files/licenses"
( cd "$T/mod files" && find . -type f ! -name files.txt -printf '%s %P\n' | sort -k2 | sed 's|/|\\|g; s/$/\r/' > files.txt )
python -I - "$T" "$OUT/Birds-Hunting-Guns.zip" <<'P'
import os, sys, zipfile
top, out = sys.argv[1], sys.argv[2]; base = os.path.dirname(top)
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for d, _, names in os.walk(top):
        for n in sorted(names):
            p = os.path.join(d, n); z.write(p, os.path.relpath(p, base))
P
ls -la "$OUT/Birds-Hunting-Guns.zip"
