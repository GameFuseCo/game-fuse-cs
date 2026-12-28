using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GameFuse
{
    /// <summary>The browser's RTCPeerConnection, for Unity WebGL builds (the com.unity.webrtc
    /// package does not run there). GameFuseP2PWebGL.jslib does the work; every call returns at
    /// once, and answers and events come back as JSON text through
    /// <see cref="GameFuseP2PBrowserPeers.Receive"/>, on Unity's main thread:
    ///   {"call":7,"ok":true,"value":"&lt;sdp&gt;"}   {"call":7,"ok":false,"error":"..."}
    ///   {"peer":3,"ev":"state","state":"open"}     {"peer":3,"ev":"message","text":"[...]"}
    /// </summary>
    public interface IGameFuseP2PBrowser
    {
        /// <summary>iceServersJson: [{ "urls": [...], "username"?, "credential"? }].</summary>
        void Create(int peerId, string iceServersJson);
        void Offer(int peerId, int callId);
        void Answer(int peerId, int callId, string offerSdp);
        void SetAnswer(int peerId, int callId, string answerSdp);
        void Send(int peerId, string text);
        void Close(int peerId);
    }

    /// <summary>Makes peer connections that live in the browser.</summary>
    public sealed class GameFuseP2PBrowserPeers : IGameFuseP2PPeerFactory
    {
        private static readonly object Lock = new object();
        private static readonly Dictionary<int, TaskCompletionSource<string>> Calls = new Dictionary<int, TaskCompletionSource<string>>();
        private static readonly Dictionary<int, Peer> Peers = new Dictionary<int, Peer>();
        private static int nextId;

        private readonly IGameFuseP2PBrowser browser;

        public GameFuseP2PBrowserPeers(IGameFuseP2PBrowser browser)
        {
            this.browser = browser;
        }

        public IGameFuseP2PPeer Create(IList<GameFuseP2PIceServer> iceServers)
        {
            var list = new List<object>();
            if (iceServers != null)
            {
                foreach (var server in iceServers)
                {
                    if (server == null || server.Urls == null) continue;
                    var entry = new Dictionary<string, object> { { "urls", new List<object>(server.Urls) } };
                    if (server.Username != null) entry["username"] = server.Username;
                    if (server.Credential != null) entry["credential"] = server.Credential;
                    list.Add(entry);
                }
            }
            var peer = new Peer(browser);
            lock (Lock)
            {
                peer.Id = ++nextId;
                Peers[peer.Id] = peer;
            }
            browser.Create(peer.Id, GameFuseMultiplayerJson.Serialize(list));
            return peer;
        }

        /// <summary>One answer or event from the browser, as JSON text. Unknown calls and peers are ignored.</summary>
        public static void Receive(string json)
        {
            var e = GameFuseMultiplayerJson.Parse(json) as IDictionary<string, object>;
            if (e == null) return;
            if (e.ContainsKey("call"))
            {
                int callId = (int)GameFuseRoomPlayer.ToLong(e["call"]);
                TaskCompletionSource<string> call;
                lock (Lock)
                {
                    if (!Calls.TryGetValue(callId, out call)) return;
                    Calls.Remove(callId);
                }
                if (GameFuseMultiplayerBridgeEvents.Get(e, "ok") is bool ok && ok) call.TrySetResult(GameFuseMultiplayerBridgeEvents.Get(e, "value") as string);
                else call.TrySetException(new InvalidOperationException(GameFuseMultiplayerBridgeEvents.Get(e, "error") as string ?? "The browser's peer connection failed."));
                return;
            }
            Peer peer;
            lock (Lock)
            {
                if (!Peers.TryGetValue((int)GameFuseRoomPlayer.ToLong(GameFuseMultiplayerBridgeEvents.Get(e, "peer")), out peer)) return;
            }
            var ev = GameFuseMultiplayerBridgeEvents.Get(e, "ev") as string;
            if (ev == "state")
            {
                var listener = peer.OnState;
                if (listener != null) listener(GameFuseMultiplayerBridgeEvents.Get(e, "state") as string);
            }
            else if (ev == "message")
            {
                var listener = peer.OnMessage;
                if (listener != null) listener(GameFuseMultiplayerBridgeEvents.Get(e, "text") as string);
            }
        }

        private sealed class Peer : IGameFuseP2PPeer
        {
            public int Id;
            private readonly IGameFuseP2PBrowser browser;
            private bool closed;

            public Peer(IGameFuseP2PBrowser browser)
            {
                this.browser = browser;
            }

            public Action<string> OnState { get; set; }
            public Action<string> OnMessage { get; set; }

            // Continuations run where Receive is called (WebGL has no thread pool).
            private Task<string> Expect(out int callId)
            {
                var call = new TaskCompletionSource<string>();
                lock (Lock)
                {
                    callId = ++nextId;
                    Calls[callId] = call;
                }
                return call.Task;
            }

            public Task<string> CreateOffer()
            {
                int callId;
                var answer = Expect(out callId);
                browser.Offer(Id, callId);
                return answer;
            }

            public Task<string> CreateAnswer(string offerSdp)
            {
                int callId;
                var answer = Expect(out callId);
                browser.Answer(Id, callId, offerSdp);
                return answer;
            }

            public Task SetAnswer(string answerSdp)
            {
                int callId;
                var answer = Expect(out callId);
                browser.SetAnswer(Id, callId, answerSdp);
                return answer;
            }

            public void Send(string text)
            {
                if (!closed) browser.Send(Id, text);
            }

            public void Close()
            {
                if (closed) return;
                closed = true;
                lock (Lock) Peers.Remove(Id);
                browser.Close(Id);
            }
        }
    }
}
