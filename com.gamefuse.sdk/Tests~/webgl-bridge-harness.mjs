// Runs Runtime/Multiplayer/Unity/GameFuseMultiplayerWebGL.jslib in Node the way a Unity WebGL page would,
// for WebGLBridgeTests.cs. Unity's pieces are stood in for: strings are passed as-is (UTF8ToString),
// SendMessage writes the JSON event to stdout. The browser client is game-fuse-js/V3/gameFuseMultiplayer.js
// (GAMEFUSE_JS_DIR, else ../game-fuse-js next to this repository), the same file the .jslib loads from jsDelivr.
// stdin: one JSON line per call, { "fn": "GameFuseMP_Call", "args": [...] }.
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { createInterface } from 'node:readline';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

const here = path.dirname(fileURLToPath(import.meta.url));
const jsDir = process.env.GAMEFUSE_JS_DIR || path.resolve(here, '../../../game-fuse-js');
const require = createRequire(import.meta.url);
globalThis.window = globalThis;
globalThis.GameFuseMultiplayer = require(path.join(jsDir, 'V3/gameFuseMultiplayer.js')).GameFuseMultiplayer;

const library = {};
globalThis.LibraryManager = { library };
globalThis.mergeInto = (target, functions) => Object.assign(target, functions);
globalThis.autoAddDeps = () => {};
globalThis.UTF8ToString = (s) => s;
globalThis.SendMessage = (object, method, text) => process.stdout.write(text + '\n');
new Function(readFileSync(path.join(here, '../Runtime/Multiplayer/Unity/GameFuseMultiplayerWebGL.jslib'), 'utf8'))();
globalThis.GFMP = library.$GFMP;   // emscripten makes $GFMP the global GFMP

createInterface({ input: process.stdin }).on('line', (line) => {
  const { fn, args } = JSON.parse(line);
  library[fn](...args);
});
process.stdin.on('end', () => process.exit(0));
