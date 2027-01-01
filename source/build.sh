# build.sh [game folder] [output dll] : builds BirdsHuntingRifles.dll from mod/*.cs with the C# compiler that is part of Windows (C# 5).
# Run it in Git Bash. The game has to be installed, with BepInEx in it.
set -e
cd "$(dirname "$0")"; G="${1:-C:/Program Files (x86)/Steam/steamapps/common/Birds Hunting}"; M="$G/Birds Hunting_Data/Managed"; R="$(mktemp)"
{ echo '/nologo'; echo '/nostdlib'; echo '/target:library'; echo '/optimize+'; echo '/nowarn:1701,1702'; echo "/out:\"$(cygpath -w "${2:-BirdsHuntingRifles.dll}")\""
  for f in "$M"/{mscorlib,netstandard,System,System.Core,Assembly-CSharp,com.rlabrecque.steamworks.net,Unity.Netcode.Runtime,Unity.Collections,Unity.InputSystem}.dll "$M"/UnityEngine*.dll "$G"/BepInEx/core/{BepInEx,0Harmony}.dll; do echo "/r:\"$f\""; done
  for s in mod/*.cs; do echo "\"$(cygpath -w "$s")\""; done; } > "$R"
MSYS_NO_PATHCONV=1 /c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe /noconfig "@$(cygpath -w "$R")"
rm "$R"
