using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace GameFuseCSharp
{
    /// <summary>Where a GameFuseMultiplayer does its networking when it cannot use .NET's own sockets
    /// and HTTP. Unity WebGL builds have no threads, ClientWebSocket or HttpClient, so there
    /// GameFuseMultiplayerUnity.Create() sets a bridge to the browser's GameFuse client
    /// (Runtime/Multiplayer/Unity/GameFuseMultiplayerWebGL.jslib), which uses the browser's own WebSocket and fetch.
    ///
    /// Every call returns at once. Answers and room events come back as JSON text through
    /// <see cref="GameFuseMultiplayerBridgeEvents.Receive"/>, on the same thread (Unity's main thread on WebGL):
    ///   {"k":"done","call":7,"ok":true,"value":{...}}
    ///   {"k":"done","call":7,"ok":false,"error":{"message":"...","code":"no_match","status":408}}
    ///   {"k":"room","room":3,"ev":"message","type":"move","data":{...}}
    ///   ev: "message" (type, data) | "players" (players) | "reconnecting" | "reconnected" (me, code, reconnectSeconds) | "closed" (reason, detail)
    /// </summary>
    public interface IGameFuseMultiplayerBridge
    {
        /// <summary>Makes the browser client. options: { apiUrl, gameId, gameToken, autoReconnect }.</summary>
        void Create(int clientId, string optionsJson);

        /// <summary>methods: signInAsGuest, useToken [token], joinQueue [queue, options], createRoom [gameMode, options],
        /// joinRoom [code, options], resume, leaveQueue. A room answer is { room, code, me, reconnectSeconds, players }.</summary>
        void Call(int clientId, int callId, string method, string argsJson);

        void RoomSend(int roomId, string type, string dataJson);

        void RoomLeave(int roomId);
    }

    /// <summary>Takes a bridge's answers and events back to the GameFuseMultiplayer and GameFuseRoom they belong to.</summary>
    public static class GameFuseMultiplayerBridgeEvents
    {
        private static readonly object Lock = new object();
        private static readonly Dictionary<int, TaskCompletionSource<object>> Calls = new Dictionary<int, TaskCompletionSource<object>>();
        private static readonly Dictionary<int, GameFuseRoom> Rooms = new Dictionary<int, GameFuseRoom>();
        private static int nextId;

        internal static int NextId()
        {
            lock (Lock) return ++nextId;
        }

        // Continuations run where Receive is called (no thread pool: WebGL has none).
        internal static Task<object> Expect(int callId)
        {
            var tcs = new TaskCompletionSource<object>();
            lock (Lock) Calls[callId] = tcs;
            return tcs.Task;
        }

        internal static void Track(int roomId, GameFuseRoom room)
        {
            lock (Lock) Rooms[roomId] = room;
        }

        internal static void Forget(int roomId)
        {
            lock (Lock) Rooms.Remove(roomId);
        }

        /// <summary>One answer or event from the bridge, as JSON text. Unknown calls and rooms are ignored.</summary>
        public static void Receive(string json)
        {
            var e = GameFuseMultiplayerJson.Parse(json) as IDictionary<string, object>;
            if (e == null) return;
            var kind = Get(e, "k") as string;
            if (kind == "done")
            {
                int callId = (int)GameFuseRoomPlayer.ToLong(Get(e, "call"));
                TaskCompletionSource<object> tcs;
                lock (Lock)
                {
                    if (!Calls.TryGetValue(callId, out tcs)) return;
                    Calls.Remove(callId);
                }
                if (Get(e, "ok") is bool ok && ok)
                {
                    tcs.TrySetResult(Get(e, "value"));
                }
                else
                {
                    var error = Get(e, "error") as IDictionary<string, object> ?? new Dictionary<string, object>();
                    tcs.TrySetException(new GameFuseMultiplayerException(Get(error, "message") as string ?? "The multiplayer call failed.", Get(error, "code") as string)
                    {
                        Status = (int)GameFuseRoomPlayer.ToLong(Get(error, "status")),
                    });
                }
                return;
            }
            if (kind == "room")
            {
                GameFuseRoom room;
                lock (Lock)
                {
                    if (!Rooms.TryGetValue((int)GameFuseRoomPlayer.ToLong(Get(e, "room")), out room)) return;
                }
                room.BridgeEvent(Get(e, "ev") as string, e);
            }
        }

        internal static object Get(IDictionary<string, object> map, string key)
        {
            object value;
            return map != null && map.TryGetValue(key, out value) ? value : null;
        }
    }
}
