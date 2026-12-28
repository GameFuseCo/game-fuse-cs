// GameFuse multiplayer for Unity WebGL builds (GameFuseMultiplayerWebGL.cs calls these).
//
// WebGL has no threads, ClientWebSocket or HttpClient, so the C# client hands its networking to
// GameFuse's browser client (gameFuseMultiplayer.js), which uses the browser's own WebSocket and fetch.
// The browser client is loaded from jsDelivr the first time it is needed, unless the page already has
// window.GameFuseMultiplayer. Answers and room events go back to C# as JSON through Unity's SendMessage,
// to GameFuseMultiplayerDispatcher.OnBridgeEvent.
var GameFuseMultiplayerWebGL = {
  $GFMP: {
    script: "https://cdn.jsdelivr.net/gh/GameFuseCo/game-fuse-js@de18168ac13a0c0d699cb1cba5f30e869d7ecd37/V3/gameFuseMultiplayer.js",
    loading: null,
    clients: {},
    rooms: {},
    nextRoom: 1,

    // The browser client's class. A class in a <script> tag is a global name but not a property of
    // window, so it is looked up by name first.
    client: function () {
      if (typeof GameFuseMultiplayer !== "undefined") return GameFuseMultiplayer;
      return typeof window !== "undefined" ? window.GameFuseMultiplayer : undefined;
    },

    load: function () {
      if (GFMP.client()) return Promise.resolve();
      if (!GFMP.loading) {
        GFMP.loading = new Promise(function (resolve, reject) {
          var tag = document.createElement("script");
          tag.src = GFMP.script;
          tag.onload = function () { resolve(); };
          tag.onerror = function () { GFMP.loading = null; reject(new Error("Could not load the GameFuse multiplayer client from " + GFMP.script + ".")); };
          document.head.appendChild(tag);
        });
      }
      return GFMP.loading;
    },

    send: function (event) {
      var text = JSON.stringify(event);
      if (typeof SendMessage === "function") SendMessage("GameFuseMultiplayerDispatcher", "OnBridgeEvent", text);
      else Module.SendMessage("GameFuseMultiplayerDispatcher", "OnBridgeEvent", text);
    },

    done: function (callId, value) { GFMP.send({ k: "done", call: callId, ok: true, value: value === undefined ? null : value }); },

    fail: function (callId, error) {
      GFMP.send({ k: "done", call: callId, ok: false, error: { message: String(error && error.message || error), code: error && error.code || null, status: error && error.status || 0 } });
    },

    roomEvent: function (id, ev, fields) {
      var event = { k: "room", room: id, ev: ev };
      for (var key in fields) event[key] = fields[key];
      GFMP.send(event);
    },

    track: function (room) {
      if (!room) return null;
      var id = GFMP.nextRoom++;
      GFMP.rooms[id] = room;
      room.on("message", function (type, data) { GFMP.roomEvent(id, "message", { type: type, data: data === undefined ? null : data }); });
      room.on("players", function (players) { GFMP.roomEvent(id, "players", { players: players }); });
      room.on("reconnecting", function () { GFMP.roomEvent(id, "reconnecting", {}); });
      room.on("reconnected", function () { GFMP.roomEvent(id, "reconnected", { me: room.me, code: room.code, reconnectSeconds: room.reconnectSeconds }); });
      room.on("closed", function (reason, detail) {
        delete GFMP.rooms[id];
        GFMP.roomEvent(id, "closed", { reason: reason, detail: detail || null });
      });
      return { room: id, code: room.code, me: room.me, reconnectSeconds: room.reconnectSeconds, players: room.players };
    },
  },

  GameFuseMP_Create: function (clientId, optionsPtr) {
    var options = JSON.parse(UTF8ToString(optionsPtr));
    GFMP.clients[clientId] = GFMP.load().then(function () {
      var Client = GFMP.client();
      if (!Client) throw new Error("The GameFuse multiplayer client was loaded from " + GFMP.script + " but did not define GameFuseMultiplayer.");
      return new Client({
        apiUrl: options.apiUrl, gameId: options.gameId, gameToken: options.gameToken, autoReconnect: options.autoReconnect,
      });
    });
  },

  GameFuseMP_Call: function (clientId, callId, methodPtr, argsPtr) {
    var method = UTF8ToString(methodPtr);
    var args = JSON.parse(UTF8ToString(argsPtr));
    var client = GFMP.clients[clientId];
    if (!client) { GFMP.fail(callId, new Error("The multiplayer client was not made.")); return; }
    client.then(function (mp) {
      switch (method) {
        case "signInAsGuest": return mp.signInAsGuest().then(function () { return { token: mp.token }; });
        case "useToken": mp.useToken(args[0]); return null;
        case "leaveQueue": mp.leaveQueue(); return null;
        case "joinQueue": return mp.joinQueue(args[0], args[1] || {}).then(GFMP.track);
        case "createRoom": return (args[0] ? mp.createRoom(args[0], args[1] || {}) : mp.createRoom(args[1] || {})).then(GFMP.track);
        case "joinRoom": return mp.joinRoom(args[0], args[1] || {}).then(GFMP.track);
        case "resume": return mp.resume().then(GFMP.track);
        default: throw new Error("Unknown multiplayer call: " + method);
      }
    }).then(function (value) { GFMP.done(callId, value); }, function (error) { GFMP.fail(callId, error); });
  },

  GameFuseMP_RoomSend: function (roomId, typePtr, dataPtr) {
    var room = GFMP.rooms[roomId];
    if (room) room.send(UTF8ToString(typePtr), JSON.parse(UTF8ToString(dataPtr)));
  },

  GameFuseMP_RoomLeave: function (roomId) {
    var room = GFMP.rooms[roomId];
    if (room) room.leave();
  },
};

autoAddDeps(GameFuseMultiplayerWebGL, "$GFMP");
mergeInto(LibraryManager.library, GameFuseMultiplayerWebGL);
