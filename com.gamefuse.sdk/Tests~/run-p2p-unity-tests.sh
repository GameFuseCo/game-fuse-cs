#!/bin/sh
# Runs the P2P Multiplayer tests (Tests~/GameFuse.P2P.UnityTests) in a Unity project, in batch mode.
#
#   Tests~/run-p2p-unity-tests.sh <unity project folder> [test name filter]
#
# The Unity project must have this package and com.unity.webrtc in Packages/manifest.json:
#   "com.gamefuse.sdk": "file:<path to>/com.gamefuse.sdk", "com.unity.webrtc": "3.0.0", "com.unity.test-framework": "1.6.0"
# The tests are copied into its Assets/GameFuseP2PTests folder. They start the test stack themselves:
#   GAMEFUSE_MULTIPLAYER_DIR  the game-fuse-rails/multiplayer folder (default: ../game-fuse-rails/multiplayer next to this repository)
#   GF_TEST_RAILS_PORT, GF_TEST_HOST_PORT  the ports (3221 and 2721)
#   GAMEFUSE_JS_P2P_SDK  game-fuse-js/V3/gameFuseP2PMultiplayer.js, for the test of a Unity player with a JavaScript player
#                        (default: ../game-fuse-js next to this repository; the test is skipped when it is not there)
#   UNITY  the Unity program (default: Unity 6000.3.29f1 in the Unity Hub folder on a Mac)
set -e
here="$(cd "$(dirname "$0")" && pwd)"
project="$1"
if [ -z "$project" ]; then echo "usage: $0 <unity project folder> [test name filter]"; exit 2; fi
unity="${UNITY:-/Applications/Unity/Hub/Editor/6000.3.29f1/Unity.app/Contents/MacOS/Unity}"
export GAMEFUSE_MULTIPLAYER_DIR="${GAMEFUSE_MULTIPLAYER_DIR:-$here/../../../game-fuse-rails/multiplayer}"
# The Unity and JavaScript test runs when the JavaScript SDK is found (with node-datachannel installed in it).
export GAMEFUSE_P2P_NODE_PLAYER="$here/p2p-interop-node-player.mjs"
export GAMEFUSE_JS_P2P_SDK="${GAMEFUSE_JS_P2P_SDK:-$here/../../../game-fuse-js/V3/gameFuseP2PMultiplayer.js}"
mkdir -p "$project/Assets/GameFuseP2PTests"
cp "$here"/GameFuse.P2P.UnityTests/*.cs "$here"/GameFuse.P2P.UnityTests/*.asmdef "$project/Assets/GameFuseP2PTests/"
rm -f "$project/p2p-test-results.xml"
set +e
if [ -n "$2" ]; then
  "$unity" -batchmode -projectPath "$project" -runTests -testPlatform PlayMode -testFilter "$2" -testResults "$project/p2p-test-results.xml" -logFile "$project/p2p-tests.log"
else
  "$unity" -batchmode -projectPath "$project" -runTests -testPlatform PlayMode -testResults "$project/p2p-test-results.xml" -logFile "$project/p2p-tests.log"
fi
code=$?
set -e
if [ -f "$project/p2p-test-results.xml" ]; then
  head -c 600 "$project/p2p-test-results.xml" | grep -o 'total="[0-9]*" passed="[0-9]*" failed="[0-9]*" inconclusive="[0-9]*" skipped="[0-9]*"' | head -1
else
  echo "No test results: see $project/p2p-tests.log (a compile error?)"
  if [ "$code" = 0 ]; then code=1; fi
  exit $code
fi
# A skipped test is fine only when this setup explains it:
#   - a test named Direct_... in the relay run (it tests direct connections only);
#   - the Unity and JavaScript tests, when the JavaScript SDK or the node player is not there;
#   - the direct tests, when the Unity project has no com.unity.webrtc package.
# Any other skipped test makes this script fail, so a test that quietly stopped running is seen.
js_ok=0
if [ -f "$GAMEFUSE_JS_P2P_SDK" ] && [ -f "$GAMEFUSE_P2P_NODE_PLAYER" ]; then js_ok=1; fi
webrtc_ok=0
if grep -q '"com.unity.webrtc"' "$project/Packages/manifest.json" 2>/dev/null; then webrtc_ok=1; fi
unexpected="$(awk -v js_ok="$js_ok" -v webrtc_ok="$webrtc_ok" '
  /<test-case / {
    current = $0
    skipped = ($0 ~ /result="Skipped"/)
    if (skipped) {
      name = $0; sub(/.* fullname="/, "", name); sub(/".*/, "", name)
      if (name ~ /P2PTests\((&quot;|")relay(&quot;|")\)\.Direct_/) skipped = 0
    }
  }
  skipped && /<message>/ {
    if (js_ok == 0 && $0 ~ /GAMEFUSE_JS_P2P_SDK/) { skipped = 0; next }
    if (webrtc_ok == 0 && $0 ~ /no com\.unity\.webrtc/) { skipped = 0; next }
    print "  " name ": " $0
    skipped = 0
  }
' "$project/p2p-test-results.xml")"
if [ -n "$unexpected" ]; then
  echo "Skipped tests that this setup does not explain:"
  echo "$unexpected"
  if [ "$code" = 0 ]; then code=1; fi
fi
exit $code
