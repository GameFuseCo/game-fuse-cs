#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;

namespace GameFuseCSharp
{
    /// <summary>The bridge GameFuseMultiplayerUnity.Create() uses in WebGL builds: the calls go to
    /// GameFuseMultiplayerWebGL.jslib, which runs GameFuse's browser client (the browser's own
    /// WebSocket and fetch). Answers come back through GameFuseMultiplayerDispatcher.OnBridgeEvent.</summary>
    internal sealed class GameFuseMultiplayerWebGL : IGameFuseMultiplayerBridge
    {
        [DllImport("__Internal")] private static extern void GameFuseMP_Create(int clientId, string optionsJson);
        [DllImport("__Internal")] private static extern void GameFuseMP_Call(int clientId, int callId, string method, string argsJson);
        [DllImport("__Internal")] private static extern void GameFuseMP_RoomSend(int roomId, string type, string dataJson);
        [DllImport("__Internal")] private static extern void GameFuseMP_RoomLeave(int roomId);

        public void Create(int clientId, string optionsJson) { GameFuseMP_Create(clientId, optionsJson); }
        public void Call(int clientId, int callId, string method, string argsJson) { GameFuseMP_Call(clientId, callId, method, argsJson); }
        public void RoomSend(int roomId, string type, string dataJson) { GameFuseMP_RoomSend(roomId, type, dataJson); }
        public void RoomLeave(int roomId) { GameFuseMP_RoomLeave(roomId); }
    }
}
#endif
