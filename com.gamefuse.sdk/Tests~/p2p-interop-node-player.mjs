#!/usr/bin/env node
// A P2P Multiplayer player made with the GameFuse JavaScript SDK, run in Node (direct connections with
// node-datachannel). The Unity tests in GameFuse.P2P.UnityTests/P2PInteropTests.cs start it to play in
// the same queue session as a Unity player.
//
//   node p2p-interop-node-player.mjs <gameFuseP2PMultiplayer.js> <api url> <game id> <game token> <queue>
//
// It writes one line per event, "GFI " and then JSON: joined, players, host, message, state, round, closed.
// What it does with a message it gets:
//   'ping'   sendTo(the sender, 'pong', data)
//   'shout'  broadcast('shouted', data)
//   'up'     send('upped', data)                 (to the host)
//   'set'    setState(data)       'patch'  updateState(data)       'end'  end({ results: data })   (when it is the host)
// It leaves when stdin closes.
import { pathToFileURL } from 'node:url';

const [sdk, apiUrl, gameId, gameToken, queue] = process.argv.slice(2);
const { GameFuseP2PMultiplayer } = await import(pathToFileURL(sdk).href);
const say = (ev, more = {}) => console.log('GFI ' + JSON.stringify({ ev, ...more }));

const p2p = new GameFuseP2PMultiplayer({ apiUrl, gameId: Number(gameId), gameToken, iceServers: [] });
await p2p.signInAsGuest();
const session = await p2p.joinQueue(queue, { maxPlayers: 2, clientVersion: '1', options: { from: 'node' } });
say('joined', { me: session.me.id, isHost: session.isHost, code: session.code, transport: session.transport });

session.on('players', (players) => say('players', { players }));
session.on('host', (host, isMe) => say('host', { host: host.id, isMe }));
session.on('state', (state, patch) => say('state', { state, patch }));
session.on('round', (round) => say('round', { round }));
session.on('message', (type, data, from) => {
  say('message', { type, data, from: from.id });
  if (type === 'ping') session.sendTo(from.id, 'pong', data);
  else if (type === 'shout') session.broadcast('shouted', data);
  else if (type === 'up') session.send('upped', data);
  else if (type === 'set') session.setState(data);
  else if (type === 'patch') session.updateState(data);
  else if (type === 'end') session.end({ results: data });
});
session.on('closed', (reason, detail) => {
  say('closed', { reason, detail: detail ?? null });
  setTimeout(() => process.exit(0), 800); // time for a last frame to go out
});
session.send('early', { n: 1 }); // sent before the connection to the host is open: the SDK keeps it until then

process.stdin.on('end', () => session.leave());
process.stdin.on('close', () => session.leave());
process.stdin.resume();
