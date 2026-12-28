#if GAMEFUSE_UNITY_WEBRTC && !(UNITY_WEBGL && !UNITY_EDITOR)
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Unity.WebRTC;
using UnityEngine;

namespace GameFuse
{
    /// <summary>Makes peer connections with the com.unity.webrtc package. This file is compiled
    /// only when that package is installed (GAMEFUSE_UNITY_WEBRTC, set by the versionDefines of
    /// GameFuse.Runtime.asmdef). Use it on the main thread.</summary>
    internal sealed class GameFuseP2PUnityWebRtcPeers : IGameFuseP2PPeerFactory
    {
        public IGameFuseP2PPeer Create(IList<GameFuseP2PIceServer> iceServers)
        {
            return new GameFuseP2PUnityWebRtcPeer(iceServers);
        }
    }

    internal sealed class GameFuseP2PUnityWebRtcPeer : IGameFuseP2PPeer
    {
        private const float StepSeconds = 20;   // one step of making an offer or an answer
        private const float GatherSeconds = 3;  // then the offer or answer goes with the addresses found so far

        private readonly RTCPeerConnection connection;
        private RTCDataChannel channel;
        private bool closed;

        public Action<string> OnState { get; set; }
        public Action<string> OnMessage { get; set; }

        public GameFuseP2PUnityWebRtcPeer(IList<GameFuseP2PIceServer> iceServers)
        {
            var servers = new List<RTCIceServer>();
            if (iceServers != null)
            {
                foreach (var server in iceServers)
                {
                    if (server == null || server.Urls == null || server.Urls.Length == 0) continue;
                    servers.Add(new RTCIceServer { urls = server.Urls, username = server.Username, credential = server.Credential });
                }
            }
            var configuration = default(RTCConfiguration);
            configuration.iceServers = servers.ToArray();
            connection = new RTCPeerConnection(ref configuration);
            connection.OnConnectionStateChange = state =>
            {
                if (state == RTCPeerConnectionState.Connected) Tell("connected");
                else if (state == RTCPeerConnectionState.Disconnected) Tell("disconnected");
                else if (state == RTCPeerConnectionState.Failed) Tell("failed");
            };
            connection.OnDataChannel = Use; // the answering side gets the channel the other side made
        }

        private void Tell(string state)
        {
            var listener = OnState;
            if (!closed && listener != null) listener(state);
        }

        private void Use(RTCDataChannel dataChannel)
        {
            channel = dataChannel;
            dataChannel.OnOpen = () => Tell("open");
            dataChannel.OnClose = () => Tell("closed");
            dataChannel.OnMessage = bytes =>
            {
                var listener = OnMessage;
                if (!closed && listener != null) listener(Encoding.UTF8.GetString(bytes));
            };
            if (dataChannel.ReadyState == RTCDataChannelState.Open) Tell("open");
        }

        public Task<string> CreateOffer()
        {
            return Run(done => Offer(done));
        }

        public Task<string> CreateAnswer(string offerSdp)
        {
            return Run(done => Answer(offerSdp, done));
        }

        public Task SetAnswer(string answerSdp)
        {
            return Run(done => TakeAnswer(answerSdp, done));
        }

        private Task<string> Run(Func<TaskCompletionSource<string>, IEnumerator> steps)
        {
            var done = new TaskCompletionSource<string>();
            GameFuseMultiplayerDispatcher.Instance.StartCoroutine(Guard(steps(done), done));
            return done.Task;
        }

        // Runs the steps (and the steps they yield) one frame at a time. A step that throws ends the task with that error.
        private static IEnumerator Guard(IEnumerator steps, TaskCompletionSource<string> done)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(steps);
            while (stack.Count > 0)
            {
                object current;
                try
                {
                    if (!stack.Peek().MoveNext())
                    {
                        stack.Pop();
                        continue;
                    }
                    current = stack.Peek().Current;
                }
                catch (Exception error)
                {
                    done.TrySetException(error);
                    yield break;
                }
                var nested = current as IEnumerator;
                if (nested != null) stack.Push(nested);
                else yield return current;
            }
            done.TrySetException(new InvalidOperationException("The peer connection did not finish."));
        }

        private IEnumerator Offer(TaskCompletionSource<string> done)
        {
            Use(connection.CreateDataChannel("gf")); // reliable and ordered, the defaults
            var offer = connection.CreateOffer();
            yield return Wait(offer, "make an offer");
            var description = offer.Desc;
            yield return Wait(connection.SetLocalDescription(ref description), "set the offer");
            yield return Gathered();
            done.TrySetResult(connection.LocalDescription.sdp);
        }

        private IEnumerator Answer(string offerSdp, TaskCompletionSource<string> done)
        {
            var remote = new RTCSessionDescription { type = RTCSdpType.Offer, sdp = offerSdp };
            yield return Wait(connection.SetRemoteDescription(ref remote), "take the offer");
            var answer = connection.CreateAnswer();
            yield return Wait(answer, "make an answer");
            var description = answer.Desc;
            yield return Wait(connection.SetLocalDescription(ref description), "set the answer");
            yield return Gathered();
            done.TrySetResult(connection.LocalDescription.sdp);
        }

        private IEnumerator TakeAnswer(string answerSdp, TaskCompletionSource<string> done)
        {
            var remote = new RTCSessionDescription { type = RTCSdpType.Answer, sdp = answerSdp };
            yield return Wait(connection.SetRemoteDescription(ref remote), "take the answer");
            done.TrySetResult(null);
        }

        private IEnumerator Wait(AsyncOperationBase operation, string what)
        {
            float limit = Time.realtimeSinceStartup + StepSeconds;
            while (!operation.IsDone && !closed && Time.realtimeSinceStartup < limit) yield return null;
            if (closed) throw new InvalidOperationException("The peer connection was closed.");
            if (!operation.IsDone) throw new InvalidOperationException("The peer connection could not " + what + " in time.");
            if (operation.IsError) throw new InvalidOperationException("The peer connection could not " + what + ": " + operation.Error.message);
        }

        private IEnumerator Gathered()
        {
            float limit = Time.realtimeSinceStartup + GatherSeconds;
            while (!closed && connection.GatheringState != RTCIceGatheringState.Complete && Time.realtimeSinceStartup < limit) yield return null;
            if (closed) throw new InvalidOperationException("The peer connection was closed.");
        }

        public void Send(string text)
        {
            if (!closed && channel != null && channel.ReadyState == RTCDataChannelState.Open) channel.Send(text);
        }

        public void Close()
        {
            if (closed) return;
            closed = true;
            try { if (channel != null) channel.Close(); } catch (Exception) { }
            try { connection.Close(); } catch (Exception) { }
            try { if (channel != null) channel.Dispose(); } catch (Exception) { }
            try { connection.Dispose(); } catch (Exception) { }
        }
    }
}
#endif
