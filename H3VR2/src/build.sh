#!/bin/sh
# usage: build.sh <RETUBED>/recompdata  -> SpectatePlus2.dll
set -e
cd "$(dirname "$0")"
M="$1/game/RETUBED_Data/Managed"; C="$1/mods/BepInEx/core"
CSC=$(ls /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll | head -1)
refs=""; for f in "$M"/*.dll "$C/BepInEx.dll" "$C/0Harmony.dll"; do refs="$refs -r:$f"; done
dotnet "$CSC" -nologo -noconfig -nostdlib+ -target:library -optimize+ -langversion:9.0 -nowarn:CS1701,CS1702,CS0618 -resource:hotdog.png,hotdog.png -out:SpectatePlus2.dll $refs *.cs
