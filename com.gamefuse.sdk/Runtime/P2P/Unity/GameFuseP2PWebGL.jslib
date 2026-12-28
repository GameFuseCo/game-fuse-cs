// GameFuse P2P Multiplayer for Unity WebGL builds (GameFuseP2PWebGL.cs calls these).
//
// The com.unity.webrtc package does not run in WebGL builds, so the direct connections between
// players are made with the browser's own RTCPeerConnection. One data channel per connection,
// label "gf", reliable and ordered. There is no trickle: an offer or an answer is given when the
// addresses are gathered (at most 3 seconds, then what there is). Answers and events go back to C#
// as JSON through Unity's SendMessage, to GameFuseMultiplayerDispatcher.OnP2PPeerEvent.
var GameFuseP2PWebGL = {
  $GFP2P: {
    peers: {},

    send: function (event) {
      var text = JSON.stringify(event);
      if (typeof SendMessage === "function") SendMessage("GameFuseMultiplayerDispatcher", "OnP2PPeerEvent", text);
      else Module.SendMessage("GameFuseMultiplayerDispatcher", "OnP2PPeerEvent", text);
    },

    done: function (callId, promise) {
      promise.then(
        function (value) { GFP2P.send({ call: callId, ok: true, value: value === undefined ? null : value }); },
        function (error) { GFP2P.send({ call: callId, ok: false, error: String(error && error.message || error) }); }
      );
    },

    // The local description once the addresses are gathered, or after 3 seconds.
    gathered: function (pc) {
      return new Promise(function (resolve) {
        if (pc.iceGatheringState === "complete") { resolve(pc.localDescription.sdp); return; }
        var timer = null;
        var finish = function () {
          pc.removeEventListener("icegatheringstatechange", check);
          clearTimeout(timer);
          resolve(pc.localDescription ? pc.localDescription.sdp : "");
        };
        var check = function () { if (pc.iceGatheringState === "complete") finish(); };
        pc.addEventListener("icegatheringstatechange", check);
        timer = setTimeout(finish, 3000);
      });
    },

    channel: function (id, entry, channel) {
      entry.channel = channel;
      channel.onopen = function () { if (GFP2P.peers[id] === entry) GFP2P.send({ peer: id, ev: "state", state: "open" }); };
      channel.onclose = function () { if (GFP2P.peers[id] === entry) GFP2P.send({ peer: id, ev: "state", state: "closed" }); };
      channel.onmessage = function (message) {
        // a frame is at most 64 KB: a longer one is dropped here, before anything reads it
        if (GFP2P.peers[id] === entry && typeof message.data === "string" && message.data.length <= 65536) GFP2P.send({ peer: id, ev: "message", text: message.data });
      };
    },

    find: function (id) {
      var entry = GFP2P.peers[id];
      if (!entry) throw new Error("The peer connection was closed.");
      return entry;
    },
  },

  GameFuseP2P_Create: function (id, iceServersPtr) {
    var iceServers = JSON.parse(UTF8ToString(iceServersPtr));
    var pc = new RTCPeerConnection({ iceServers: iceServers });
    var entry = { pc: pc, channel: null };
    GFP2P.peers[id] = entry;
    pc.onconnectionstatechange = function () {
      var state = pc.connectionState;
      if (GFP2P.peers[id] === entry && (state === "connected" || state === "disconnected" || state === "failed")) GFP2P.send({ peer: id, ev: "state", state: state });
    };
    pc.ondatachannel = function (event) { GFP2P.channel(id, entry, event.channel); };
  },

  GameFuseP2P_Offer: function (id, callId) {
    GFP2P.done(callId, Promise.resolve().then(function () {
      var entry = GFP2P.find(id);
      GFP2P.channel(id, entry, entry.pc.createDataChannel("gf"));
      return entry.pc.createOffer()
        .then(function (offer) { return entry.pc.setLocalDescription(offer); })
        .then(function () { return GFP2P.gathered(entry.pc); });
    }));
  },

  GameFuseP2P_Answer: function (id, callId, sdpPtr) {
    var sdp = UTF8ToString(sdpPtr);
    GFP2P.done(callId, Promise.resolve().then(function () {
      var entry = GFP2P.find(id);
      return entry.pc.setRemoteDescription({ type: "offer", sdp: sdp })
        .then(function () { return entry.pc.createAnswer(); })
        .then(function (answer) { return entry.pc.setLocalDescription(answer); })
        .then(function () { return GFP2P.gathered(entry.pc); });
    }));
  },

  GameFuseP2P_SetAnswer: function (id, callId, sdpPtr) {
    var sdp = UTF8ToString(sdpPtr);
    GFP2P.done(callId, Promise.resolve().then(function () {
      return GFP2P.find(id).pc.setRemoteDescription({ type: "answer", sdp: sdp }).then(function () { return null; });
    }));
  },

  GameFuseP2P_Send: function (id, textPtr) {
    var entry = GFP2P.peers[id];
    if (entry && entry.channel && entry.channel.readyState === "open") entry.channel.send(UTF8ToString(textPtr));
  },

  GameFuseP2P_Close: function (id) {
    var entry = GFP2P.peers[id];
    if (!entry) return;
    delete GFP2P.peers[id];
    try { if (entry.channel) entry.channel.close(); } catch (e) {}
    try { entry.pc.close(); } catch (e) {}
  },
};

autoAddDeps(GameFuseP2PWebGL, "$GFP2P");
mergeInto(LibraryManager.library, GameFuseP2PWebGL);
