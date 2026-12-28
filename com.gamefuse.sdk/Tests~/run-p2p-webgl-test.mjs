#!/usr/bin/env node
// Runs the P2P Multiplayer WebGL test: a WebGL build of Tests~/GameFuse.P2P.WebGLTest (three players in
// one page, both transports) in headless Chrome, against the local test stack.
//
//   1. Make a Unity project with this package in Packages/manifest.json, copy Tests~/GameFuse.P2P.WebGLTest
//      into its Assets folder, and build it:
//        Unity -batchmode -projectPath <project> -buildTarget WebGL -executeMethod P2PWebGLBuild.Build
//   2. node Tests~/run-p2p-webgl-test.mjs <project>/Build/WebGL
//
// GAMEFUSE_MULTIPLAYER_DIR: the game-fuse-rails/multiplayer folder (default: next to this repository).
// GF_TEST_RAILS_PORT (3221), GF_TEST_HOST_PORT (2721), GF_TEST_PAGE_PORT (8721), GF_TEST_CHROME_PORT (9721).
// CHROME: the Chrome program (default: Google Chrome on a Mac). Exit code 0 when both transports passed.
// GF_TEST_VERBOSE=1: also says what each peer connection of the page does; GF_TEST_VERBOSE=all: every console line.
import { spawn } from 'node:child_process';
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const build = process.argv[2];
if (!build) { console.error('usage: run-p2p-webgl-test.mjs <WebGL build folder>'); process.exit(2); }
const multiplayerDir = process.env.GAMEFUSE_MULTIPLAYER_DIR || path.resolve(here, '../../../game-fuse-rails/multiplayer');
const railsPort = process.env.GF_TEST_RAILS_PORT || '3221';
const hostPort = process.env.GF_TEST_HOST_PORT || '2721';
const pagePort = Number(process.env.GF_TEST_PAGE_PORT || 8721);
const chromePort = process.env.GF_TEST_CHROME_PORT || '9721';
const chrome = process.env.CHROME || '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const types = { '.html': 'text/html', '.js': 'text/javascript', '.wasm': 'application/wasm', '.css': 'text/css', '.png': 'image/png', '.ico': 'image/x-icon' };
const pages = createServer(async (req, res) => {
  const file = path.join(build, decodeURIComponent(new URL(req.url, 'http://x').pathname).replace(/\/$/, '/index.html'));
  if (!file.startsWith(path.resolve(build))) { res.writeHead(403).end(); return; }
  try {
    const body = await readFile(file);
    res.writeHead(200, { 'Content-Type': types[path.extname(file)] || 'application/octet-stream' }).end(body);
  } catch { res.writeHead(404).end(); }
}).listen(pagePort);

const stack = spawn(process.env.NODE || 'node', [path.join(multiplayerDir, 'scripts/test-stack.mjs'), '--rails-port', railsPort, '--host-port', hostPort, '--p2p-fast', '--exit-with-stdin'], { cwd: multiplayerDir, stdio: ['pipe', 'pipe', 'inherit'] });
const ready = await new Promise((resolve, reject) => {
  let text = '';
  stack.stdout.on('data', (chunk) => { text += chunk; const at = text.indexOf('\n'); if (at >= 0) resolve(JSON.parse(text.slice(0, at))); });
  stack.on('exit', () => reject(new Error('The test stack stopped.')));
});

try {
  await fetch(`http://127.0.0.1:${chromePort}/json/version`);
  console.error(`Port ${chromePort} is in use (another Chrome with remote debugging?). Set GF_TEST_CHROME_PORT to a free port.`);
  stack.kill();
  process.exit(2);
} catch { /* free */ }
const profile = mkdtempSync(path.join(tmpdir(), 'gf-p2p-chrome-'));
const page = `http://localhost:${pagePort}/index.html?api=${encodeURIComponent(ready.apiUrl)}&direct=${ready.p2pGameId}:${ready.p2pGameToken}&relay=${ready.relayGameId}:${ready.relayGameToken}`;
const browser = spawn(chrome, ['--headless=new', `--remote-debugging-port=${chromePort}`, `--user-data-dir=${profile}`, '--no-first-run', '--no-default-browser-check',
  '--disable-features=WebRtcHideLocalIpsWithMdns', // headless Chrome cannot look up the .local names it would hide addresses behind
  '--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--autoplay-policy=no-user-gesture-required', 'about:blank'], { stdio: 'ignore' });

// whatever stops this script, the browser and the test stack stop too
process.on('exit', () => { try { browser.kill(); } catch { /* gone */ } try { stack.kill(); } catch { /* gone */ } });
for (const signal of ['SIGINT', 'SIGTERM', 'SIGHUP']) process.on(signal, () => process.exit(1));
process.stdout.on('error', () => process.exit(1));

let code = 1;
const lines = [];
try {
  let target = null;
  for (let i = 0; i < 100 && !target; i++) {
    await sleep(200);
    try { target = (await (await fetch(`http://127.0.0.1:${chromePort}/json/list`)).json()).find((t) => t.type === 'page'); } catch { /* not up yet */ }
  }
  if (!target) throw new Error('Chrome did not start.');
  const socket = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => { socket.onopen = resolve; socket.onerror = () => reject(new Error('Could not connect to Chrome.')); });
  let id = 0;
  const send = (method, params = {}) => socket.send(JSON.stringify({ id: ++id, method, params }));
  const done = new Promise((resolve) => {
    socket.onmessage = (event) => {
      const message = JSON.parse(event.data);
      if (message.error && process.env.GF_TEST_VERBOSE) console.log('Chrome refused a command: ' + message.error.message);
      let text = null;
      if (message.method === 'Runtime.consoleAPICalled') text = message.params.args.map((a) => a.value ?? a.description ?? '').join(' ');
      if (message.method === 'Runtime.exceptionThrown') text = 'PAGE ERROR ' + (message.params.exceptionDetails.exception?.description || message.params.exceptionDetails.text);
      if (text === null) return;
      const line = text.split('\n')[0];
      if (line.startsWith('GFP2P') || line.startsWith('PAGE ERROR') || process.env.GF_TEST_VERBOSE === 'all') { console.log(line); lines.push(line); }
      if (line.startsWith('GFP2P-DONE')) resolve(line);
    };
  });
  // Chrome gives a page that may use the microphone every address of this machine to connect with, not only
  // the one of the default route (which cannot reach itself on some networks, a VPN for one).
  send('Browser.grantPermissions', { origin: `http://localhost:${pagePort}`, permissions: ['audioCapture', 'videoCapture'] });
  send('Runtime.enable');
  send('Page.enable');
  if (process.env.GF_TEST_VERBOSE) {
    // Says what each peer connection of the page does, as console lines that start with "GFP2P-RTC".
    send('Page.addScriptToEvaluateOnNewDocument', { source: `(() => {
      const Real = window.RTCPeerConnection;
      let count = 0;
      window.RTCPeerConnection = function (config) {
        const pc = new Real(config);
        const n = ++count;
        const say = (...words) => console.log('GFP2P-RTC ' + n + ' ' + words.join(' '));
        say('new', JSON.stringify(config));
        pc.addEventListener('connectionstatechange', () => say('connection', pc.connectionState));
        pc.addEventListener('iceconnectionstatechange', () => say('ice', pc.iceConnectionState));
        pc.addEventListener('icegatheringstatechange', () => say('gathering', pc.iceGatheringState, 'candidates', ((pc.localDescription && pc.localDescription.sdp) || '').split('a=candidate').length - 1));
        pc.addEventListener('icecandidate', (e) => { if (e.candidate) say('candidate', e.candidate.candidate.replace(/\\d+\\.\\d+\\.\\d+\\.\\d+/, 'x.x.x.x')); });
        pc.addEventListener('icecandidateerror', (e) => say('candidate error', e.errorCode, e.errorText));
        pc.addEventListener('datachannel', (e) => { say('got channel', e.channel.label); e.channel.addEventListener('open', () => say('channel open (answering side)')); });
        const create = pc.createDataChannel.bind(pc);
        pc.createDataChannel = (...args) => { const ch = create(...args); ch.addEventListener('open', () => say('channel open (offering side)')); ch.addEventListener('close', () => say('channel closed')); return ch; };
        const setRemote = pc.setRemoteDescription.bind(pc);
        pc.setRemoteDescription = (d) => { say('remote', d.type, 'candidates', (d.sdp || '').split('a=candidate').length - 1); return setRemote(d).catch((error) => { say('remote failed', error.message); throw error; }); };
        return pc;
      };
      window.RTCPeerConnection.prototype = Real.prototype;
    })();` });
  }
  send('Page.navigate', { url: page });
  const result = await Promise.race([done, sleep(240000).then(() => 'timeout')]);
  if (result === 'timeout') console.log('The page did not finish in 240 seconds.');
  code = result === 'GFP2P-DONE PASS' && lines.includes('GFP2P-RESULT direct PASS') && lines.includes('GFP2P-RESULT relay PASS') ? 0 : 1;
  socket.close();
} catch (error) {
  console.error(error.message);
} finally {
  browser.kill();
  stack.stdin.end();
  pages.close();
  await sleep(500);
  try { rmSync(profile, { recursive: true, force: true }); } catch { /* Chrome may still hold it */ }
}
console.log(code === 0 ? 'P2P WebGL test: PASS' : 'P2P WebGL test: FAIL');
process.exit(code);
