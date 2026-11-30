using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace GameFuseCSharp.Tests
{
    public class MsgPackTests
    {
        private static byte[] Hex(string hex)
        {
            hex = hex.Replace(" ", "");
            return Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
        }

        private static string ToHex(byte[] bytes)
        {
            return string.Join(" ", bytes.Select(b => b.ToString("x2")));
        }

        [Theory]
        [InlineData(0L, "00")]
        [InlineData(127L, "7f")]
        [InlineData(128L, "cc 80")]
        [InlineData(255L, "cc ff")]
        [InlineData(256L, "cd 01 00")]
        [InlineData(65535L, "cd ff ff")]
        [InlineData(65536L, "ce 00 01 00 00")]
        [InlineData(4294967295L, "ce ff ff ff ff")]
        [InlineData(-1L, "ff")]
        [InlineData(-32L, "e0")]
        [InlineData(-33L, "d0 df")]
        [InlineData(-128L, "d0 80")]
        [InlineData(-129L, "d1 ff 7f")]
        [InlineData(-32768L, "d1 80 00")]
        [InlineData(-32769L, "d2 ff ff 7f ff")]
        public void IntegersUseTheSmallestForm(long value, string hex)
        {
            Assert.Equal(hex, ToHex(GameFuseMsgPack.Encode(value)));
            Assert.Equal(value, GameFuseMsgPack.Decode(Hex(hex)));
        }

        [Fact]
        public void IntegersBeyond32BitsGoAsFloat64LikeMsgpackr()
        {
            // The host's msgpackr would turn uint64/int64 into BigInt, which room code cannot use.
            Assert.Equal("cb 41 f0 00 00 00 00 00 00", ToHex(GameFuseMsgPack.Encode(4294967296L)));
            Assert.Equal("cb c1 e0 00 00 00 20 00 00", ToHex(GameFuseMsgPack.Encode(-2147483649L)));
            Assert.Equal(4294967296.0, GameFuseMsgPack.Decode(GameFuseMsgPack.Encode(4294967296L)));
            Assert.Equal(9007199254740991.0, GameFuseMsgPack.Decode(GameFuseMsgPack.Encode(9007199254740991L)));
            Assert.Equal("cb 43 f0 00 00 00 00 00 00", ToHex(GameFuseMsgPack.Encode(ulong.MaxValue)));
            // 64-bit integers from other encoders still decode.
            Assert.Equal(4294967296L, GameFuseMsgPack.Decode(Hex("cf 00 00 00 01 00 00 00 00")));
            Assert.Equal(-2147483649L, GameFuseMsgPack.Decode(Hex("d3 ff ff ff ff 7f ff ff ff")));
        }

        [Fact]
        public void ScalarsEncodeAsMsgpackDoes()
        {
            Assert.Equal("c0", ToHex(GameFuseMsgPack.Encode(null)));
            Assert.Equal("c2", ToHex(GameFuseMsgPack.Encode(false)));
            Assert.Equal("c3", ToHex(GameFuseMsgPack.Encode(true)));
            Assert.Equal("cb 3f f8 00 00 00 00 00 00", ToHex(GameFuseMsgPack.Encode(1.5)));
            Assert.Equal("ca 3f c0 00 00", ToHex(GameFuseMsgPack.Encode(1.5f)));
            Assert.Equal("02", ToHex(GameFuseMsgPack.Encode(2.0))); // whole numbers go as integers, as in JavaScript
            Assert.Equal("a3 61 62 63", ToHex(GameFuseMsgPack.Encode("abc")));
            Assert.Equal("a0", ToHex(GameFuseMsgPack.Encode("")));
            Assert.Equal("c4 02 01 02", ToHex(GameFuseMsgPack.Encode(new byte[] { 1, 2 })));
            Assert.Equal("cd 01 2c", ToHex(GameFuseMsgPack.Encode((ushort)300)));
            Assert.Equal(ulong.MaxValue, GameFuseMsgPack.Decode(Hex("cf ff ff ff ff ff ff ff ff")));
        }

        [Fact]
        public void DecodesEveryScalarForm()
        {
            Assert.Null(GameFuseMsgPack.Decode(Hex("c0")));
            Assert.Equal(false, GameFuseMsgPack.Decode(Hex("c2")));
            Assert.Equal(true, GameFuseMsgPack.Decode(Hex("c3")));
            Assert.Equal(1.5, GameFuseMsgPack.Decode(Hex("ca 3f c0 00 00")));
            Assert.Equal(-0.1, GameFuseMsgPack.Decode(Hex("cb bf b9 99 99 99 99 99 9a")));
            Assert.Equal(200L, GameFuseMsgPack.Decode(Hex("cc c8")));
            Assert.Equal(-2L, GameFuseMsgPack.Decode(Hex("d0 fe")));
            Assert.Equal(-2L, GameFuseMsgPack.Decode(Hex("d1 ff fe")));
            Assert.Equal(-2L, GameFuseMsgPack.Decode(Hex("d2 ff ff ff fe")));
            Assert.Equal(-2L, GameFuseMsgPack.Decode(Hex("d3 ff ff ff ff ff ff ff fe")));
            Assert.Equal(7L, GameFuseMsgPack.Decode(Hex("cf 00 00 00 00 00 00 00 07")));
            Assert.Equal("hi", GameFuseMsgPack.Decode(Hex("d9 02 68 69")));
            Assert.Equal("hi", GameFuseMsgPack.Decode(Hex("da 00 02 68 69")));
            Assert.Equal("hi", GameFuseMsgPack.Decode(Hex("db 00 00 00 02 68 69")));
            Assert.Equal(new byte[] { 9 }, GameFuseMsgPack.Decode(Hex("c5 00 01 09")));
            Assert.Equal(new byte[] { 9 }, GameFuseMsgPack.Decode(Hex("c6 00 00 00 01 09")));
            // msgpackr writes JavaScript's undefined as fixext 1, type 0, data 0.
            Assert.Null(GameFuseMsgPack.Decode(Hex("d4 00 00")));
            // The timestamp extension (-1) becomes a UTC DateTime.
            Assert.Equal(new DateTime(1970, 1, 1, 0, 0, 10, DateTimeKind.Utc), GameFuseMsgPack.Decode(Hex("d6 ff 00 00 00 0a")));
            // Other extensions come back as their bytes.
            Assert.Equal(new byte[] { 1, 2 }, GameFuseMsgPack.Decode(Hex("d5 05 01 02")));
            Assert.Equal(new byte[] { 1, 2, 3 }, GameFuseMsgPack.Decode(Hex("c7 03 05 01 02 03")));
        }

        [Fact]
        public void StringsUseTheRightLengthForm()
        {
            Assert.Equal("d9 20", ToHex(GameFuseMsgPack.Encode(new string('a', 32)).Take(2).ToArray()));
            Assert.Equal("da 01 00", ToHex(GameFuseMsgPack.Encode(new string('a', 256)).Take(3).ToArray()));
            Assert.Equal("db 00 01 00 00", ToHex(GameFuseMsgPack.Encode(new string('a', 65536)).Take(5).ToArray()));
            foreach (var length in new[] { 0, 31, 32, 255, 256, 65535, 65536 })
            {
                var s = new string('z', length);
                Assert.Equal(s, GameFuseMsgPack.Decode(GameFuseMsgPack.Encode(s)));
            }
            var unicode = "héllo ✓ 😀";
            Assert.Equal(unicode, GameFuseMsgPack.Decode(GameFuseMsgPack.Encode(unicode)));
            Assert.Equal(Encoding.UTF8.GetByteCount(unicode) + 1, GameFuseMsgPack.Encode(unicode).Length);
        }

        [Fact]
        public void ArraysAndMapsUseTheRightHeaderAndRoundTrip()
        {
            Assert.Equal("93 01 a1 32 c0", ToHex(GameFuseMsgPack.Encode(new object[] { 1, "2", null })));
            Assert.Equal("dc 00 10", ToHex(GameFuseMsgPack.Encode(Enumerable.Range(0, 16).ToArray()).Take(3).ToArray()));
            Assert.Equal("dd 00 01 00 00", ToHex(GameFuseMsgPack.Encode(new int[65536]).Take(5).ToArray()));
            Assert.Equal("81 a1 61 01", ToHex(GameFuseMsgPack.Encode(new Dictionary<string, object> { { "a", 1 } })));
            var big = Enumerable.Range(0, 16).ToDictionary(i => "k" + i, i => (object)i);
            Assert.Equal("de 00 10", ToHex(GameFuseMsgPack.Encode(big).Take(3).ToArray()));
            Assert.True(Values.DeepEqual(big, GameFuseMsgPack.Decode(GameFuseMsgPack.Encode(big))));
            var huge = Enumerable.Range(0, 70000).ToDictionary(i => "k" + i, i => (object)i);
            Assert.Equal("df 00 01 11 70", ToHex(GameFuseMsgPack.Encode(huge).Take(5).ToArray()));
            Assert.True(Values.DeepEqual(huge, GameFuseMsgPack.Decode(GameFuseMsgPack.Encode(huge))));
            Assert.Equal(new List<object> { 1L, 2L }, GameFuseMsgPack.Decode(Hex("dc 00 02 01 02")));
            Assert.Equal(new List<object> { 1L }, GameFuseMsgPack.Decode(Hex("dd 00 00 00 01 01")));
        }

        [Fact]
        public void JsonLikeValuesRoundTrip()
        {
            var value = new Dictionary<string, object>
            {
                { "s", "text" }, { "i", 12 }, { "neg", -40000 }, { "l", 9007199254740991L }, { "min", -9007199254740991L },
                { "d", 3.25 }, { "tiny", 1e-300 }, { "t", true }, { "f", false }, { "n", null },
                { "arr", new List<object> { 1, new List<object> { 2, new List<object> { 3 } }, new Dictionary<string, object> { { "x", "y" } } } },
                { "obj", new Dictionary<string, object> { { "deep", new Dictionary<string, object> { { "deeper", new object[0] } } } } },
            };
            var decoded = GameFuseMsgPack.Decode(GameFuseMsgPack.Encode(value));
            Assert.True(Values.DeepEqual(value, decoded));
            var map = (Dictionary<string, object>)decoded;
            Assert.IsType<long>(map["i"]);
            Assert.IsType<double>(map["d"]);
            Assert.IsType<List<object>>(map["arr"]);
            Assert.Equal(-9007199254740991.0, map["min"]);
        }

        [Fact]
        public void OtherDictionaryKeyTypesBecomeStrings()
        {
            var decoded = (Dictionary<string, object>)GameFuseMsgPack.Decode(GameFuseMsgPack.Encode(new Dictionary<int, string> { { 5, "five" } }));
            Assert.Equal("five", decoded["5"]);
            // and integer keys on the wire too
            Assert.Equal("v", ((Dictionary<string, object>)GameFuseMsgPack.Decode(Hex("81 07 a1 76")))["7"]);
        }

        [Fact]
        public void BadInputIsAFormatException()
        {
            Assert.Throws<FormatException>(() => GameFuseMsgPack.Decode(new byte[0]));
            Assert.Throws<FormatException>(() => GameFuseMsgPack.Decode(Hex("cd 01")));
            Assert.Throws<FormatException>(() => GameFuseMsgPack.Decode(Hex("a5 61 62")));
            Assert.Throws<FormatException>(() => GameFuseMsgPack.Decode(Hex("92 01")));
            Assert.Throws<FormatException>(() => GameFuseMsgPack.Decode(Hex("c1")));
            Assert.Throws<FormatException>(() => GameFuseMsgPack.Decode(Hex("01 02"))); // extra bytes
            Assert.Throws<FormatException>(() => GameFuseMsgPack.Decode(Hex("dd ff ff ff ff")));
            Assert.Throws<ArgumentException>(() => GameFuseMsgPack.Encode(new object()));
        }

        [Fact]
        public void DecodeWithOffsetReadsOneValueAtATime()
        {
            var bytes = Hex("01 a1 61 c3");
            int offset = 0;
            Assert.Equal(1L, GameFuseMsgPack.Decode(bytes, ref offset));
            Assert.Equal("a", GameFuseMsgPack.Decode(bytes, ref offset));
            Assert.Equal(true, GameFuseMsgPack.Decode(bytes, ref offset));
            Assert.Equal(4, offset);
        }
    }

    public class FrameTests
    {
        private static string ToHex(byte[] bytes)
        {
            return string.Join(" ", bytes.Select(b => b.ToString("x2")));
        }

        [Fact]
        public void RoomDataFrameIsCodeTypeAndPayload()
        {
            var frame = GameFuseColyseusProtocol.EncodeRoomData("m", new List<object> { "move", new Dictionary<string, object> { { "x", 1 } } });
            Assert.Equal("0d a1 6d 92 a4 6d 6f 76 65 81 a1 78 01", ToHex(frame));
            Assert.Equal("0d a1 6d", ToHex(GameFuseColyseusProtocol.EncodeRoomData("m", null, false)));
            Assert.Equal("0d 07 c0", ToHex(GameFuseColyseusProtocol.EncodeRoomData(7, null)));
        }

        [Fact]
        public void LongTypeNamesUseSchemasLittleEndianLengths()
        {
            var name = new string('t', 300); // 0x012c
            var frame = GameFuseColyseusProtocol.EncodeRoomData(name, null, false);
            Assert.Equal("0d da 2c 01", ToHex(frame.Take(4).ToArray()));
            object type, payload;
            bool hasPayload;
            GameFuseColyseusProtocol.DecodeRoomData(frame, out type, out payload, out hasPayload);
            Assert.Equal(name, type);
            Assert.False(hasPayload);

            var mid = GameFuseColyseusProtocol.EncodeRoomData(new string('u', 40), 5);
            Assert.Equal("0d d9 28", ToHex(mid.Take(3).ToArray()));
            GameFuseColyseusProtocol.DecodeRoomData(mid, out type, out payload, out hasPayload);
            Assert.Equal(new string('u', 40), type);
            Assert.Equal(5L, payload);
        }

        [Fact]
        public void DecodesServerRoomDataWithStringOrNumberTypes()
        {
            object type, payload;
            bool hasPayload;
            // [13, "hello", { code: "ABCDEF" }]
            var hello = new byte[] { 13, 0xa5 }.Concat(Encoding.UTF8.GetBytes("hello"))
                .Concat(GameFuseMsgPack.Encode(new Dictionary<string, object> { { "code", "ABCDEF" } })).ToArray();
            GameFuseColyseusProtocol.DecodeRoomData(hello, out type, out payload, out hasPayload);
            Assert.Equal("hello", type);
            Assert.True(hasPayload);
            Assert.Equal("ABCDEF", ((IDictionary<string, object>)payload)["code"]);

            GameFuseColyseusProtocol.DecodeRoomData(new byte[] { 13, 0xcd, 0x2c, 0x01, 0xc3 }, out type, out payload, out hasPayload);
            Assert.Equal(300L, type); // schema numbers are little-endian
            Assert.Equal(true, payload);

            GameFuseColyseusProtocol.DecodeRoomData(new byte[] { 13, 0x05 }, out type, out payload, out hasPayload);
            Assert.Equal(5L, type);
            Assert.False(hasPayload);
        }

        [Fact]
        public void ReadsJoinRoomAndErrorFields()
        {
            // [10, len, token, len, serializerId]
            var join = new List<byte> { 10, 3 };
            join.AddRange(Encoding.UTF8.GetBytes("tok"));
            join.Add(4);
            join.AddRange(Encoding.UTF8.GetBytes("none"));
            var bytes = join.ToArray();
            int o = 1;
            Assert.Equal("tok", GameFuseColyseusProtocol.ReadShortUtf8(bytes, ref o));
            Assert.Equal("none", GameFuseColyseusProtocol.ReadShortUtf8(bytes, ref o));
            Assert.Equal(bytes.Length, o);

            // [11, 4212 as schema uint16 (little-endian), "gone"]
            var error = new byte[] { 11, 0xcd, 0x74, 0x10, 0xa4, (byte)'g', (byte)'o', (byte)'n', (byte)'e' };
            o = 1;
            Assert.Equal(4212L, GameFuseColyseusProtocol.ReadSchemaNumber(error, ref o));
            Assert.Equal("gone", GameFuseColyseusProtocol.ReadSchemaString(error, ref o));

            o = 0;
            Assert.Equal(-3L, GameFuseColyseusProtocol.ReadSchemaNumber(new byte[] { 0xfd }, ref o));
            var stream = new MemoryStream();
            GameFuseColyseusProtocol.WriteSchemaNumber(stream, 4212);
            Assert.Equal("cd 74 10", ToHex(stream.ToArray()));
        }

        [Fact]
        public void CloseCodesMapToReasons()
        {
            Assert.Equal("ended", GameFuseColyseusProtocol.CloseReason(4100));
            Assert.Equal("kicked", GameFuseColyseusProtocol.CloseReason(4101));
            Assert.Equal("error", GameFuseColyseusProtocol.CloseReason(4102));
            Assert.Equal("no_match", GameFuseColyseusProtocol.CloseReason(4103));
            Assert.Null(GameFuseColyseusProtocol.CloseReason(1006));
            Assert.Null(GameFuseColyseusProtocol.CloseReason(4000)); // left is handled on its own
        }

        [Fact]
        public void BuildsTheSocketAddressLikeColyseusJs()
        {
            var reservation = new Dictionary<string, object>
            {
                { "sessionId", "s1" },
                { "room", new Dictionary<string, object> { { "processId", "p1" }, { "roomId", "r1" } } },
            };
            Assert.Equal("ws://localhost:2692/p1/r1?sessionId=s1",
                GameFuseColyseusConnection.BuildEndpoint("ws://localhost:2692", reservation, null).ToString());
            Assert.Equal("wss://mp.gamefuse.co/p1/r1?sessionId=s1&reconnectionToken=tok",
                GameFuseColyseusConnection.BuildEndpoint("wss://mp.gamefuse.co", reservation, "tok").ToString());
            Assert.Equal("wss://mp.gamefuse.co/base/p1/r1?sessionId=s1",
                GameFuseColyseusConnection.BuildEndpoint("https://mp.gamefuse.co/base/", reservation, null).ToString());
            ((Dictionary<string, object>)reservation["room"])["publicAddress"] = "node-2.gamefuse.co";
            Assert.Equal("ws://node-2.gamefuse.co/p1/r1?sessionId=s1",
                GameFuseColyseusConnection.BuildEndpoint("ws://localhost:2692", reservation, null).ToString());
        }
    }

    public class JsonTests
    {
        [Fact]
        public void WritesAndReadsJson()
        {
            var value = new Dictionary<string, object>
            {
                { "s", "a \"quoted\" \\ line\nnext\ttab \u0001" }, { "i", 5 }, { "d", 2.5 }, { "t", true }, { "n", null },
                { "list", new object[] { 1, "x", new Dictionary<string, object>() } },
            };
            var text = GameFuseMultiplayerJson.Serialize(value);
            Assert.Equal("{\"s\":\"a \\\"quoted\\\" \\\\ line\\nnext\\ttab \\u0001\",\"i\":5,\"d\":2.5,\"t\":true,\"n\":null,\"list\":[1,\"x\",{}]}", text);
            Assert.True(Values.DeepEqual(value, GameFuseMultiplayerJson.Parse(text)));
        }

        [Fact]
        public void ParsesWhatServersSend()
        {
            var parsed = (Dictionary<string, object>)GameFuseMultiplayerJson.Parse(
                " { \"id\" : 12, \"big\": 12345678901234, \"f\": -1.5e2, \"u\": \"\\u00e9\\/\", \"a\": [ ], \"o\": {\"x\": [null, false]} } ");
            Assert.Equal(12L, parsed["id"]);
            Assert.Equal(12345678901234L, parsed["big"]);
            Assert.Equal(-150.0, parsed["f"]);
            Assert.Equal("é/", parsed["u"]);
            Assert.Empty((List<object>)parsed["a"]);
            Assert.Throws<FormatException>(() => GameFuseMultiplayerJson.Parse("{\"a\":"));
            Assert.Throws<FormatException>(() => GameFuseMultiplayerJson.Parse("nope"));
            Assert.Throws<FormatException>(() => GameFuseMultiplayerJson.Parse("{} x"));
        }

        [Fact]
        public void NumbersIgnoreTheCurrentCulture()
        {
            var before = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                Assert.Equal("[1.25]", GameFuseMultiplayerJson.Serialize(new[] { 1.25 }));
                Assert.Equal(1.25, ((List<object>)GameFuseMultiplayerJson.Parse("[1.25]"))[0]);
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = before;
            }
        }
    }

    public class ClientWithoutServerTests
    {
        [Fact]
        public void NeedsAGameId()
        {
            Assert.Throws<ArgumentException>(() => new GameFuseMultiplayer(new GameFuseMultiplayerOptions()));
            Assert.Throws<ArgumentException>(() => new GameFuseMultiplayer("", "token"));
        }

        [Fact]
        public void UseTokenSignsIn()
        {
            var mp = new GameFuseMultiplayer("1", "token");
            Assert.False(mp.IsSignedIn);
            mp.UseToken("abc");
            Assert.True(mp.IsSignedIn);
            Assert.False(mp.IsGuest);
            Assert.Equal("abc", mp.Token);
            Assert.Equal("https://gamefuse.co", mp.ApiUrl);
        }

        [Fact]
        public async System.Threading.Tasks.Task ResumeWithNothingSavedIsNull()
        {
            var storage = new GameFuseMemoryStorage();
            var mp = new GameFuseMultiplayer(new GameFuseMultiplayerOptions { GameId = "1", GameToken = "t", Storage = storage });
            Assert.Null(await mp.Resume());
            storage.SetItem("gamefuse.room.1", "not json");
            Assert.Null(await mp.Resume());
        }

        [Fact]
        public void LeaveQueueWithNothingWaitingDoesNothing()
        {
            new GameFuseMultiplayer("1", "token").LeaveQueue();
        }
    }
}
