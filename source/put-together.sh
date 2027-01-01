# put-together.sh <old mod folder> <models> <out folder> [bhtest.exe] : makes a finished BirdsHuntingRifles folder, ready for make-zip.sh
#   <old mod folder>  BirdsHuntingRifles as installed by the last version: the models that did not change come from there
#   <models>          what converter/ made: a folder per gun, props/<id>, and the ammo pictures
#   [bhtest.exe]      test-harness/, has the game turn the pictures into .bc. Without it the game does that at its first start, which takes long
set -e
HERE="$(cd "$(dirname "$0")" && pwd)"; OLD="$1"; MODELS="$2"; OUT="$3"; BH="$4"; M="$OUT/BirdsHuntingRifles"
[ -e "$M" ] && { echo "there is already a $M"; exit 1; }
mkdir -p "$M"; cp -r "$OLD/." "$M/"; rm -f "$M/loader-came-with-this-mod.txt"
( cd "$MODELS" && for d in */; do case "$d" in props/|pictures/) ;; *) cp -r "$d" "$M/";; esac; done; cp *.png "$M/"; mkdir -p "$M/props"; cp -r props/. "$M/props/" )
cp -r "$HERE"/gun-settings/. "$M/"
cp -r "$HERE"/prop-settings/. "$M/props/"
cp "$HERE"/sounds-new/*.wav "$M/sounds/"
cp "$HERE/../CREDITS.txt" "$M/"
bash "$HERE/build.sh" "${GAME:-C:/Program Files (x86)/Steam/steamapps/common/Birds Hunting}" "$M/BirdsHuntingRifles.dll"
if [ -n "$BH" ]; then
  # the game does it, in the sandbox; the folder has to lie beside the sandbox
  W="$(mktemp -d)"; printf 'bake %s\n' "$(cygpath -m "$M")" > "$W/bake.txt"
  "$BH" run "$(cygpath -w "$W/bake.txt")" --mod "$(cygpath -w "$M")" --out "$(cygpath -w "$W/run")" --limit 300 || { echo "the pictures were not turned into .bc, see $W/run"; exit 1; }
  rm -rf "$W"
  # a picture that is there as .bc is not needed twice, but the birds' pictures for the HUD are drawn from the .png, and icons are .png only
  find "$M" -name '*.bc' | while read -r f; do case "$f" in */props/seagull/*_color.bc|*/props/parrot/*_color.bc) ;; *_color.bc|*_mask.bc|*_normal.bc) rm -f "${f%.bc}.png";; *) rm -f "$f";; esac; done
fi
# every gun folder needs its model, its numbers and its icon
for f in "$M"/*/gun.json; do d="$(dirname "$f")"; i="$(basename "$d")"; for n in "$i.gun" options.json icon.png; do [ -e "$d/$n" ] || echo "! $i has no $n"; done; done
find "$M" \( -name '*_color.png' -o -name '*_mask.png' -o -name '*_normal.png' \) | while read -r f; do [ -e "${f%.png}.bc" ] || echo "! not turned into .bc: $f"; done
du -sh "$M"
