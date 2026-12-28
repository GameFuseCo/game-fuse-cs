#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;

namespace GameFuse
{
    /// <summary>The browser's RTCPeerConnection in WebGL builds: the calls go to GameFuseP2PWebGL.jslib,
    /// and the answers come back through GameFuseMultiplayerDispatcher.OnP2PPeerEvent.</summary>
    internal sealed class GameFuseP2PWebGL : IGameFuseP2PBrowser
    {
        [DllImport("__Internal")] private static extern void GameFuseP2P_Create(int id, string iceServersJson);
        [DllImport("__Internal")] private static extern void GameFuseP2P_Offer(int id, int callId);
        [DllImport("__Internal")] private static extern void GameFuseP2P_Answer(int id, int callId, string sdp);
        [DllImport("__Internal")] private static extern void GameFuseP2P_SetAnswer(int id, int callId, string sdp);
        [DllImport("__Internal")] private static extern void GameFuseP2P_Send(int id, string text);
        [DllImport("__Internal")] private static extern void GameFuseP2P_Close(int id);

        public void Create(int peerId, string iceServersJson) { GameFuseP2P_Create(peerId, iceServersJson); }
        public void Offer(int peerId, int callId) { GameFuseP2P_Offer(peerId, callId); }
        public void Answer(int peerId, int callId, string offerSdp) { GameFuseP2P_Answer(peerId, callId, offerSdp); }
        public void SetAnswer(int peerId, int callId, string answerSdp) { GameFuseP2P_SetAnswer(peerId, callId, answerSdp); }
        public void Send(int peerId, string text) { GameFuseP2P_Send(peerId, text); }
        public void Close(int peerId) { GameFuseP2P_Close(peerId); }
    }
}
#endif
