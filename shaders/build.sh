#!/usr/bin/env bash
# build.sh [unity version]: builds the mod's shader AssetBundle (dow4painter-shaders) from the shaders in this folder.
# The Unity project lives outside OneDrive (C:\Users\Andreas Lopez\dow4-shaders\<version>; its Library is large) and is made on
# the first run. Needs the game's Unity version (default 6000.3.23f1) under C:\Users\Andreas Lopez\Unity\Editors and a
# Unity license on this PC. Copies the bundle next to this script (bundles/) and into the game's DoW4Painter plugin
# folder.
set -e
HERE="$(cd "$(dirname "$0")" && pwd)"
VER="${1:-6000.3.23f1}"
UNITY="/c/Users/Andreas Lopez/Unity/Editors/$VER/Editor/Unity.exe"
# The 6000.3.23f1 installer put its files one folder deeper (Editor\Editor).
[ -f "$UNITY" ] || UNITY="/c/Users/Andreas Lopez/Unity/Editors/$VER/Editor/Editor/Unity.exe"
PROJ="/c/Users/Andreas Lopez/dow4-shaders/$VER"
GAME="/c/Program Files (x86)/Steam/steamapps/common/DawnOfWar4/DawnOfWar4/BepInEx/plugins/DoW4Painter"
[ -f "$UNITY" ] || { echo "no Unity $VER at $UNITY"; exit 1; }
if [ ! -d "$PROJ/Assets" ]; then
  echo "making the project ($VER)..."
  "$UNITY" -batchmode -quit -createProject "$(cygpath -w "$PROJ")" -logFile "$(cygpath -w "$HERE/unity-create.log")" || true
fi
mkdir -p "$PROJ/Packages" "$PROJ/Assets/Shaders" "$PROJ/Assets/BeamShaders" "$PROJ/Assets/Editor"
# HDRP is built into this Unity line (17.3.0 for 6000.3): the shaders include its custom pass library.
cat > "$PROJ/Packages/manifest.json" <<'JSON'
{
  "dependencies": {
    "com.unity.render-pipelines.high-definition": "17.3.0",
    "com.unity.modules.assetbundle": "1.0.0"
  }
}
JSON
cp -f "$HERE"/*.shader "$PROJ/Assets/Shaders/"
# Beam Colours' shaders (the Necron lightning arcs) go into their own bundle, dow4-beamcolours.
cp -f "$HERE"/../BeamColours/shaders/*.shader "$PROJ/Assets/BeamShaders/"
cp -f "$HERE/BuildBundles.cs" "$PROJ/Assets/Editor/"
echo "building..."
"$UNITY" -batchmode -quit -projectPath "$(cygpath -w "$PROJ")" -executeMethod BuildBundles.Build -logFile "$(cygpath -w "$HERE/unity-build.log")" || {
  echo "BUILD FAILED, see $HERE/unity-build.log:"; grep -E "error|Error|BuildBundles" "$HERE/unity-build.log" | head -20; exit 1; }
grep "BuildBundles" "$HERE/unity-build.log" | head
# Each shader pass must keep its variants (0 after scriptable stripping = nothing in the bundle that draws).
grep -A7 -E 'Compiling shader "(DoW4Painter|DoW4BeamColours)' "$HERE/unity-build.log" | grep -E "Compiling shader|Pass|scriptable stripping" | head -20
mkdir -p "$HERE/bundles"
cp -f "$PROJ/Bundles/dow4painter-shaders" "$PROJ/Bundles/dow4-beamcolours" "$HERE/bundles/"
# The standalone Beam Colours mod ships the beam bundle next to its DLL.
BEAMS="$HERE/../../../dow4-mods/Beams"
[ -d "$BEAMS" ] && mkdir -p "$BEAMS/bundles" && cp -f "$PROJ/Bundles/dow4-beamcolours" "$BEAMS/bundles/"
cp -f "$PROJ/Bundles/dow4painter-shaders" "$PROJ/Bundles/dow4-beamcolours" "$GAME/" 2>/dev/null && echo "installed into the game" || echo "game folder busy (game running?): copy bundles/ later"
STANDALONE="/c/Program Files (x86)/Steam/steamapps/common/DawnOfWar4/DawnOfWar4/BepInEx/plugins/DoW4.BeamColours"
[ -d "$STANDALONE" ] && cp -f "$PROJ/Bundles/dow4-beamcolours" "$STANDALONE/" 2>/dev/null && echo "installed next to the standalone Beam Colours"
ls -la "$HERE/bundles/"
