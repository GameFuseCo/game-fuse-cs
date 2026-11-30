using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GameFuseCSharp
{
    /// <summary>The binary frames a Colyseus 0.16 room speaks (the first byte is the
    /// protocol code). Type names use @colyseus/schema's string encoding, whose 16/32-bit
    /// lengths are little-endian; payloads are ordinary MessagePack.</summary>
    internal static class GameFuseColyseusProtocol
    {
        public const byte JoinRoom = 10;
        public const byte Error = 11;
        public const byte LeaveRoom = 12;
        public const byte RoomData = 13;
        public const byte RoomState = 14;
        public const byte RoomStatePatch = 15;
        public const byte RoomDataSchema = 16;
        public const byte RoomDataBytes = 17;

        // Close codes: the gf room's (host/limits.js) and Colyseus's "room is gone".
        public const int CloseLeft = 4000;
        public const int RoomGone = 4212;

        public static string CloseReason(int code)
        {
            switch (code)
            {
                case 4100: return "ended";
                case 4101: return "kicked";
                case 4102: return "error";
                case 4103: return "no_match";
                default: return null;
            }
        }

        /// <summary>[13, type, payload]. With hasPayload false the payload is left out (JavaScript's undefined).</summary>
        public static byte[] EncodeRoomData(string type, object payload, bool hasPayload = true)
        {
            using (var stream = new MemoryStream())
            {
                stream.WriteByte(RoomData);
                WriteSchemaString(stream, type);
                if (hasPayload) GameFuseMsgPack.Write(stream, payload, 0);
                return stream.ToArray();
            }
        }

        public static byte[] EncodeRoomData(long type, object payload, bool hasPayload = true)
        {
            using (var stream = new MemoryStream())
            {
                stream.WriteByte(RoomData);
                WriteSchemaNumber(stream, type);
                if (hasPayload) GameFuseMsgPack.Write(stream, payload, 0);
                return stream.ToArray();
            }
        }

        public static void WriteSchemaString(Stream output, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value ?? "");
            int length = bytes.Length;
            if (length < 0x20) output.WriteByte((byte)(0xa0 | length));
            else if (length < 0x100) { output.WriteByte(0xd9); output.WriteByte((byte)length); }
            else if (length < 0x10000) { output.WriteByte(0xda); WriteLittleEndian(output, (ulong)length, 2); }
            else { output.WriteByte(0xdb); WriteLittleEndian(output, (ulong)length, 4); }
            output.Write(bytes, 0, length);
        }

        public static void WriteSchemaNumber(Stream output, long n)
        {
            if (n >= 0 && n < 0x80) output.WriteByte((byte)n);
            else if (n >= 0 && n <= 0xff) { output.WriteByte(0xcc); output.WriteByte((byte)n); }
            else if (n >= 0 && n <= 0xffff) { output.WriteByte(0xcd); WriteLittleEndian(output, (ulong)n, 2); }
            else if (n >= 0 && n <= 0xffffffffL) { output.WriteByte(0xce); WriteLittleEndian(output, (ulong)n, 4); }
            else if (n < 0 && n >= -32) output.WriteByte((byte)(sbyte)n);
            else if (n < 0 && n >= int.MinValue) { output.WriteByte(0xd2); WriteLittleEndian(output, (ulong)n, 4); }
            else { output.WriteByte(0xd3); WriteLittleEndian(output, (ulong)n, 8); }
        }

        private static void WriteLittleEndian(Stream output, ulong value, int size)
        {
            for (int i = 0; i < size; i++) output.WriteByte((byte)(value >> (8 * i)));
        }

        /// <summary>@colyseus/schema decode.stringCheck: is the next value a string?</summary>
        public static bool IsSchemaString(byte[] b, int o)
        {
            if (o >= b.Length) return false;
            byte prefix = b[o];
            return (prefix < 0xc0 && prefix > 0xa0) || prefix == 0xd9 || prefix == 0xda || prefix == 0xdb;
        }

        public static string ReadSchemaString(byte[] b, ref int o)
        {
            byte prefix = Byte(b, ref o);
            int length;
            if (prefix < 0xc0) length = prefix & 0x1f;
            else if (prefix == 0xd9) length = Byte(b, ref o);
            else if (prefix == 0xda) length = (int)LittleEndian(b, ref o, 2);
            else if (prefix == 0xdb) length = (int)LittleEndian(b, ref o, 4);
            else throw new FormatException("GameFuse multiplayer: expected a string in a frame.");
            if (length > b.Length - o) length = b.Length - o; // as @colyseus/schema does
            var s = Encoding.UTF8.GetString(b, o, length);
            o += length;
            return s;
        }

        /// <summary>@colyseus/schema decode.number (little-endian).</summary>
        public static object ReadSchemaNumber(byte[] b, ref int o)
        {
            byte prefix = Byte(b, ref o);
            if (prefix < 0x80) return (long)prefix;
            switch (prefix)
            {
                case 0xca:
                {
                    var bytes = new byte[4];
                    for (int i = 0; i < 4; i++) bytes[i] = Byte(b, ref o);
                    if (!BitConverter.IsLittleEndian) Array.Reverse(bytes);
                    return (double)BitConverter.ToSingle(bytes, 0);
                }
                case 0xcb: return BitConverter.Int64BitsToDouble((long)LittleEndian(b, ref o, 8));
                case 0xcc: return (long)LittleEndian(b, ref o, 1);
                case 0xcd: return (long)LittleEndian(b, ref o, 2);
                case 0xce: return (long)LittleEndian(b, ref o, 4);
                case 0xcf: return (long)LittleEndian(b, ref o, 8);
                case 0xd0: return (long)(sbyte)LittleEndian(b, ref o, 1);
                case 0xd1: return (long)(short)LittleEndian(b, ref o, 2);
                case 0xd2: return (long)(int)LittleEndian(b, ref o, 4);
                case 0xd3: return (long)LittleEndian(b, ref o, 8);
            }
            if (prefix > 0xdf) return (long)(sbyte)prefix; // negative fixint
            throw new FormatException("GameFuse multiplayer: expected a number in a frame.");
        }

        private static ulong LittleEndian(byte[] b, ref int o, int size)
        {
            ulong value = 0;
            for (int i = 0; i < size; i++) value |= (ulong)Byte(b, ref o) << (8 * i);
            return value;
        }

        private static byte Byte(byte[] b, ref int o)
        {
            if (o >= b.Length) throw new FormatException("GameFuse multiplayer: a frame ends too early.");
            return b[o++];
        }

        /// <summary>Reads the length-prefixed utf8 the JOIN_ROOM frame uses (one length byte).</summary>
        public static string ReadShortUtf8(byte[] b, ref int o)
        {
            int length = Byte(b, ref o);
            if (length > b.Length - o) length = b.Length - o;
            var s = Encoding.UTF8.GetString(b, o, length);
            o += length;
            return s;
        }

        /// <summary>A ROOM_DATA frame: its type (string or long) and payload (HasPayload false = undefined).</summary>
        public static void DecodeRoomData(byte[] frame, out object type, out object payload, out bool hasPayload)
        {
            int o = 1;
            type = IsSchemaString(frame, o) ? (object)ReadSchemaString(frame, ref o) : ReadSchemaNumber(frame, ref o);
            hasPayload = frame.Length > o;
            payload = hasPayload ? GameFuseMsgPack.Decode(frame, ref o) : null;
        }
    }

    /// <summary>Whoever owns a connection: told when it has joined, what arrives, and when it closes.</summary>
    internal interface IGameFuseConnectionListener
    {
        void ConnectionJoined(GameFuseColyseusConnection connection);
        void ConnectionData(GameFuseColyseusConnection connection, object type, object payload);
        void ConnectionClosed(GameFuseColyseusConnection connection, int code);
    }

    /// <summary>One WebSocket to one Colyseus room (what colyseus.js calls a Room).
    /// A GameFuseRoom uses a new one after each reconnect.</summary>
    internal sealed class GameFuseColyseusConnection
    {
        private const int ConnectTimeoutMs = 15000;
        private const int AbnormalClosure = 1006;

        public string RoomId { get; private set; }
        public string SessionId { get; private set; }
        /// <summary>roomId:token, what /matchmake/reconnect needs. Set once the room has said JOIN_ROOM.</summary>
        public string ReconnectionToken { get; private set; }
        public string SerializerId { get; private set; }

        private readonly IGameFuseConnectionListener listener;
        private readonly ClientWebSocket socket = new ClientWebSocket();
        private readonly TaskCompletionSource<bool> joined = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly object sendLock = new object();
        private readonly Queue<byte[]> outgoing = new Queue<byte[]>();
        private bool sending;
        private int closedReported;

        internal GameFuseColyseusConnection(IGameFuseConnectionListener listener)
        {
            this.listener = listener;
        }

        /// <summary>The socket address for a seat reservation, as colyseus.js buildEndpoint makes it.</summary>
        public static Uri BuildEndpoint(string hostUrl, IDictionary<string, object> reservation, string reconnectionToken)
        {
            var room = reservation.ContainsKey("room") ? reservation["room"] as IDictionary<string, object> : null;
            if (room == null) throw new GameFuseMultiplayerException("The multiplayer server sent a seat reservation without a room.");
            var host = new Uri(hostUrl);
            bool secure = host.Scheme == "wss" || host.Scheme == "https";
            string address;
            if (room.ContainsKey("publicAddress") && room["publicAddress"] is string publicAddress && publicAddress != "")
            {
                address = publicAddress;
            }
            else
            {
                address = host.Host + (host.IsDefaultPort ? "" : ":" + host.Port) + host.AbsolutePath.TrimEnd('/');
            }
            var query = "sessionId=" + Uri.EscapeDataString(Convert.ToString(reservation["sessionId"]));
            if (!string.IsNullOrEmpty(reconnectionToken)) query += "&reconnectionToken=" + Uri.EscapeDataString(reconnectionToken);
            return new Uri((secure ? "wss://" : "ws://") + address + "/" + room["processId"] + "/" + room["roomId"] + "?" + query);
        }

        /// <summary>Connects with a seat reservation and waits for the room's JOIN_ROOM.
        /// reconnectionToken is the bare token (no roomId) when coming back to a held seat.</summary>
        public async Task ConnectAsync(string hostUrl, IDictionary<string, object> reservation, string reconnectionToken)
        {
            var uri = BuildEndpoint(hostUrl, reservation, reconnectionToken);
            var room = (IDictionary<string, object>)reservation["room"];
            RoomId = Convert.ToString(room["roomId"]);
            SessionId = Convert.ToString(reservation["sessionId"]);

            using (var timeout = new CancellationTokenSource(ConnectTimeoutMs))
            {
                try
                {
                    await socket.ConnectAsync(uri, timeout.Token).ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    socket.Dispose();
                    throw new GameFuseMultiplayerException("Could not connect to the room at " + uri.GetLeftPart(UriPartial.Authority) + ". " + error.Message, error);
                }
                var receiving = Task.Run(ReceiveLoop);
                var finished = await Task.WhenAny(joined.Task, Task.Delay(ConnectTimeoutMs)).ConfigureAwait(false);
                if (finished != joined.Task)
                {
                    Abort();
                    throw new GameFuseMultiplayerException("Connected to the room at " + uri.GetLeftPart(UriPartial.Authority) + ", but it did not let us in. Try joining again.");
                }
                await joined.Task.ConfigureAwait(false); // throws if the room refused
            }
        }

        /// <summary>Sends a frame. Frames go out in order, one at a time.</summary>
        public void Send(byte[] frame)
        {
            lock (sendLock)
            {
                outgoing.Enqueue(frame);
                if (sending) return;
                sending = true;
            }
            Task.Run(DrainOutgoing);
        }

        /// <summary>Leaving on purpose: the server answers by closing with 4000.</summary>
        public void Leave()
        {
            Send(new[] { GameFuseColyseusProtocol.LeaveRoom });
        }

        /// <summary>Drops the socket without a goodbye, as a lost connection would.</summary>
        public void Abort()
        {
            try { socket.Abort(); } catch (Exception) { }
        }

        private async Task DrainOutgoing()
        {
            while (true)
            {
                byte[] next;
                lock (sendLock)
                {
                    if (outgoing.Count == 0) { sending = false; return; }
                    next = outgoing.Dequeue();
                }
                try
                {
                    await socket.SendAsync(new ArraySegment<byte>(next), WebSocketMessageType.Binary, true, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // The socket is gone; the receive loop reports the close.
                    lock (sendLock) { outgoing.Clear(); sending = false; }
                    return;
                }
            }
        }

        private async Task ReceiveLoop()
        {
            var buffer = new byte[16 * 1024];
            int closeCode = AbnormalClosure;
            string closeText = null;
            try
            {
                var message = new MemoryStream();
                while (true)
                {
                    var result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        closeCode = result.CloseStatus.HasValue ? (int)result.CloseStatus.Value : AbnormalClosure;
                        closeText = result.CloseStatusDescription;
                        try
                        {
                            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).ConfigureAwait(false);
                        }
                        catch (Exception) { }
                        break;
                    }
                    message.Write(buffer, 0, result.Count);
                    if (!result.EndOfMessage) continue;
                    var frame = message.ToArray();
                    message.SetLength(0);
                    if (frame.Length > 0) HandleFrame(frame);
                }
            }
            catch (Exception)
            {
                // A dropped connection (or Abort()): reported as an abnormal close below.
            }
            finally
            {
                socket.Dispose();
            }

            if (!joined.Task.IsCompleted)
            {
                joined.TrySetException(new GameFuseMultiplayerException(
                    "The room closed the connection before letting us in (" + closeCode + (string.IsNullOrEmpty(closeText) ? "" : ": " + closeText) + ")."));
                return;
            }
            if (Interlocked.Exchange(ref closedReported, 1) == 0) listener.ConnectionClosed(this, closeCode);
        }

        private void HandleFrame(byte[] frame)
        {
            int o = 1;
            switch (frame[0])
            {
                case GameFuseColyseusProtocol.JoinRoom:
                {
                    var token = GameFuseColyseusProtocol.ReadShortUtf8(frame, ref o);
                    SerializerId = GameFuseColyseusProtocol.ReadShortUtf8(frame, ref o);
                    // (gf rooms keep no shared state, so any serializer handshake after this is ignored)
                    ReconnectionToken = RoomId + ":" + token;
                    Send(new[] { GameFuseColyseusProtocol.JoinRoom }); // acknowledge, as colyseus.js does
                    listener.ConnectionJoined(this);
                    joined.TrySetResult(true);
                    return;
                }
                case GameFuseColyseusProtocol.Error:
                {
                    var code = GameFuseColyseusProtocol.ReadSchemaNumber(frame, ref o);
                    var text = o < frame.Length ? GameFuseColyseusProtocol.ReadSchemaString(frame, ref o) : "";
                    if (!joined.Task.IsCompleted)
                    {
                        joined.TrySetException(new GameFuseMultiplayerException("The room refused the connection: " + text) { ServerCode = Convert.ToInt32(code) });
                    }
                    return; // after joining, an error is always followed by a close, which is what counts
                }
                case GameFuseColyseusProtocol.LeaveRoom:
                    Leave();
                    return;
                case GameFuseColyseusProtocol.RoomData:
                {
                    if (!joined.Task.IsCompleted) return;
                    object type, payload;
                    bool hasPayload;
                    try
                    {
                        GameFuseColyseusProtocol.DecodeRoomData(frame, out type, out payload, out hasPayload);
                    }
                    catch (FormatException)
                    {
                        return; // not something a gf room sends; skip it
                    }
                    listener.ConnectionData(this, type, payload);
                    return;
                }
                default:
                    // 14/15 state frames, 16/17 schema and raw bytes: gf rooms do not use them.
                    return;
            }
        }
    }
}
