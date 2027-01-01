# build.sh <sandbox folder> [game folder] : builds the test tools into the sandbox. Run it in Git Bash.
set -e
cd "$(dirname "$0")"; B="$1"; G="${2:-C:/Program Files (x86)/Steam/steamapps/common/Birds Hunting}"; M="$G/Birds Hunting_Data/Managed"
[ -d "$B" ] || { echo "no such folder: $B"; exit 1; }
CSC=/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe; W="$(cygpath -w "$B")"; R="$(mktemp)"; export MSYS_NO_PATHCONV=1
$CSC /nologo /optimize+ /target:library "/out:$W\\BHTestGuard.dll" "/r:$(cygpath -w "$G")\\BepInEx\\core\\Mono.Cecil.dll" Guard.cs
$CSC /nologo /optimize+ /platform:x64 "/out:$W\\bhtest.exe" /r:System.Drawing.dll Runner.cs
[ -f Harness.cs ] || exit 0
{ echo '/nologo'; echo '/nostdlib'; echo '/target:library'; echo '/optimize+'; echo '/nowarn:1701,1702,0618'; echo "/out:\"$W\\BHTestHarness.dll\""
  for f in "$M"/{mscorlib,netstandard,System,System.Core,Assembly-CSharp,Unity.InputSystem,Unity.Netcode.Runtime,Unity.Collections,Unity.Networking.Transport,Unity.Mathematics,Unity.Burst,Unity.RenderPipelines.Core.Runtime,Unity.RenderPipelines.Universal.Runtime}.dll "$M"/UnityEngine*.dll "$G"/BepInEx/core/{BepInEx,0Harmony}.dll; do echo "/r:\"$(cygpath -w "$f")\""; done
  for s in Harness*.cs; do echo "\"$(cygpath -w "$s")\""; done; } > "$R"
$CSC /noconfig "@$(cygpath -w "$R")"
rm "$R"
