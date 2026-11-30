using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GameFuseCSharp
{
    /// <summary>Class <c>GameFuseMsgPack</c> reads and writes MessagePack, the
    /// format multiplayer messages travel in. Plain C#, no UnityEngine.
    ///
    /// Decoded values are: null, bool, long (ulong only above long.MaxValue),
    /// double, string, byte[], List&lt;object&gt; and Dictionary&lt;string, object&gt;.
    /// Encode takes those plus the other number types, float, any IDictionary,
    /// any IEnumerable (arrays, lists) and enums (sent as numbers).
    ///
    /// Integers beyond 32 bits are written as float64, as JavaScript's msgpackr does: the
    /// server's decoder turns uint64/int64 into BigInt, which room code cannot use. They are
    /// exact up to 2^53 (JavaScript's Number.MAX_SAFE_INTEGER).
    /// </summary>
    public static class GameFuseMsgPack
    {
        private const int MaxDepth = 64;

        #region encode
        public static byte[] Encode(object value)
        {
            using (var stream = new MemoryStream())
            {
                Write(stream, value, 0);
                return stream.ToArray();
            }
        }

        internal static void Write(Stream output, object value, int depth)
        {
            if (depth > MaxDepth) throw new ArgumentException("GameFuse multiplayer: the message is nested too deeply to send.");
            switch (value)
            {
                case null:
                    output.WriteByte(0xc0);
                    return;
                case bool b:
                    output.WriteByte(b ? (byte)0xc3 : (byte)0xc2);
                    return;
                case string s:
                    WriteString(output, s);
                    return;
                case byte[] bytes:
                    WriteBinary(output, bytes);
                    return;
                case float f:
                    if (IsWhole(f)) WriteInteger(output, (long)f);
                    else WriteFloat32(output, f);
                    return;
                case double d:
                    if (IsWhole(d)) WriteInteger(output, (long)d);
                    else WriteFloat64(output, d);
                    return;
                case decimal m:
                    if (m == Math.Truncate(m) && m >= long.MinValue && m <= long.MaxValue) WriteInteger(output, (long)m);
                    else WriteFloat64(output, (double)m);
                    return;
                case ulong ul:
                    if (ul <= long.MaxValue) WriteInteger(output, (long)ul);
                    else WriteFloat64(output, ul);
                    return;
                case sbyte _:
                case byte _:
                case short _:
                case ushort _:
                case int _:
                case uint _:
                case long _:
                    WriteInteger(output, Convert.ToInt64(value));
                    return;
                case char c:
                    WriteString(output, c.ToString());
                    return;
                case Enum e:
                    WriteInteger(output, Convert.ToInt64(e));
                    return;
                case IDictionary map:
                    WriteMapHeader(output, map.Count);
                    foreach (DictionaryEntry entry in map)
                    {
                        WriteString(output, Convert.ToString(entry.Key, System.Globalization.CultureInfo.InvariantCulture));
                        Write(output, entry.Value, depth + 1);
                    }
                    return;
                case IEnumerable list:
                    var items = new List<object>();
                    foreach (var item in list) items.Add(item);
                    WriteArrayHeader(output, items.Count);
                    foreach (var item in items) Write(output, item, depth + 1);
                    return;
            }
            throw new ArgumentException("GameFuse multiplayer cannot send a " + value.GetType().Name +
                ". Send numbers, strings, bools, null, lists/arrays and Dictionary<string, object>.");
        }

        // Whole numbers that fit a long go as integers, as JavaScript's msgpack does.
        private static bool IsWhole(double d)
        {
            return !double.IsNaN(d) && !double.IsInfinity(d) && Math.Floor(d) == d
                && d >= -9223372036854775808.0 && d < 9223372036854775808.0
                && !(d == 0 && BitConverter.DoubleToInt64Bits(d) < 0);
        }

        private static void WriteInteger(Stream output, long n)
        {
            if (n >= 0)
            {
                if (n < 0x80) output.WriteByte((byte)n);
                else if (n <= 0xff) { output.WriteByte(0xcc); output.WriteByte((byte)n); }
                else if (n <= 0xffff) { output.WriteByte(0xcd); WriteBigEndian(output, (ulong)n, 2); }
                else if (n <= 0xffffffffL) { output.WriteByte(0xce); WriteBigEndian(output, (ulong)n, 4); }
                else WriteFloat64(output, n);
            }
            else
            {
                if (n >= -32) output.WriteByte((byte)(sbyte)n);
                else if (n >= sbyte.MinValue) { output.WriteByte(0xd0); output.WriteByte((byte)(sbyte)n); }
                else if (n >= short.MinValue) { output.WriteByte(0xd1); WriteBigEndian(output, (ulong)n, 2); }
                else if (n >= int.MinValue) { output.WriteByte(0xd2); WriteBigEndian(output, (ulong)n, 4); }
                else WriteFloat64(output, n);
            }
        }

        private static void WriteFloat32(Stream output, float f)
        {
            output.WriteByte(0xca);
            var bytes = BitConverter.GetBytes(f);
            if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
            output.Write(bytes, 0, 4);
        }

        private static void WriteFloat64(Stream output, double d)
        {
            output.WriteByte(0xcb);
            WriteBigEndian(output, (ulong)BitConverter.DoubleToInt64Bits(d), 8);
        }

        private static void WriteString(Stream output, string s)
        {
            var bytes = Encoding.UTF8.GetBytes(s);
            var length = bytes.Length;
            if (length < 32) output.WriteByte((byte)(0xa0 | length));
            else if (length <= 0xff) { output.WriteByte(0xd9); output.WriteByte((byte)length); }
            else if (length <= 0xffff) { output.WriteByte(0xda); WriteBigEndian(output, (ulong)length, 2); }
            else { output.WriteByte(0xdb); WriteBigEndian(output, (ulong)length, 4); }
            output.Write(bytes, 0, length);
        }

        private static void WriteBinary(Stream output, byte[] bytes)
        {
            var length = bytes.Length;
            if (length <= 0xff) { output.WriteByte(0xc4); output.WriteByte((byte)length); }
            else if (length <= 0xffff) { output.WriteByte(0xc5); WriteBigEndian(output, (ulong)length, 2); }
            else { output.WriteByte(0xc6); WriteBigEndian(output, (ulong)length, 4); }
            output.Write(bytes, 0, length);
        }

        private static void WriteArrayHeader(Stream output, int count)
        {
            if (count < 16) output.WriteByte((byte)(0x90 | count));
            else if (count <= 0xffff) { output.WriteByte(0xdc); WriteBigEndian(output, (ulong)count, 2); }
            else { output.WriteByte(0xdd); WriteBigEndian(output, (ulong)count, 4); }
        }

        private static void WriteMapHeader(Stream output, int count)
        {
            if (count < 16) output.WriteByte((byte)(0x80 | count));
            else if (count <= 0xffff) { output.WriteByte(0xde); WriteBigEndian(output, (ulong)count, 2); }
            else { output.WriteByte(0xdf); WriteBigEndian(output, (ulong)count, 4); }
        }

        private static void WriteBigEndian(Stream output, ulong value, int size)
        {
            for (int i = size - 1; i >= 0; i--) output.WriteByte((byte)(value >> (8 * i)));
        }
        #endregion

        #region decode
        /// <summary>Decodes one value that fills the whole buffer.</summary>
        public static object Decode(byte[] bytes)
        {
            int offset = 0;
            var value = Decode(bytes, ref offset);
            if (offset != bytes.Length) throw new FormatException("GameFuse multiplayer: extra bytes after a MessagePack value.");
            return value;
        }

        /// <summary>Decodes one value starting at offset and moves offset past it.</summary>
        public static object Decode(byte[] bytes, ref int offset)
        {
            return Read(bytes, ref offset, 0);
        }

        private static object Read(byte[] b, ref int o, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("GameFuse multiplayer: a received message is nested too deeply.");
            byte prefix = Byte(b, ref o);
            if (prefix <= 0x7f) return (long)prefix;
            if (prefix >= 0xe0) return (long)(sbyte)prefix;
            if (prefix >= 0x80 && prefix <= 0x8f) return ReadMap(b, ref o, prefix & 0x0f, depth);
            if (prefix >= 0x90 && prefix <= 0x9f) return ReadArray(b, ref o, prefix & 0x0f, depth);
            if (prefix >= 0xa0 && prefix <= 0xbf) return ReadString(b, ref o, prefix & 0x1f);
            switch (prefix)
            {
                case 0xc0: return null;
                case 0xc2: return false;
                case 0xc3: return true;
                case 0xc4: return ReadBytes(b, ref o, (int)Unsigned(b, ref o, 1));
                case 0xc5: return ReadBytes(b, ref o, (int)Unsigned(b, ref o, 2));
                case 0xc6: return ReadBytes(b, ref o, Length32(b, ref o));
                case 0xc7: return ReadExtension(b, ref o, (int)Unsigned(b, ref o, 1));
                case 0xc8: return ReadExtension(b, ref o, (int)Unsigned(b, ref o, 2));
                case 0xc9: return ReadExtension(b, ref o, Length32(b, ref o));
                case 0xca:
                {
                    var bytes = ReadBytes(b, ref o, 4);
                    if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
                    return (double)BitConverter.ToSingle(bytes, 0);
                }
                case 0xcb: return BitConverter.Int64BitsToDouble((long)Unsigned(b, ref o, 8));
                case 0xcc: return (long)Unsigned(b, ref o, 1);
                case 0xcd: return (long)Unsigned(b, ref o, 2);
                case 0xce: return (long)Unsigned(b, ref o, 4);
                case 0xcf:
                {
                    ulong u = Unsigned(b, ref o, 8);
                    if (u <= long.MaxValue) return (long)u;
                    return u;
                }
                case 0xd0: return (long)(sbyte)Unsigned(b, ref o, 1);
                case 0xd1: return (long)(short)Unsigned(b, ref o, 2);
                case 0xd2: return (long)(int)Unsigned(b, ref o, 4);
                case 0xd3: return (long)Unsigned(b, ref o, 8);
                case 0xd4: return ReadExtension(b, ref o, 1);
                case 0xd5: return ReadExtension(b, ref o, 2);
                case 0xd6: return ReadExtension(b, ref o, 4);
                case 0xd7: return ReadExtension(b, ref o, 8);
                case 0xd8: return ReadExtension(b, ref o, 16);
                case 0xd9: return ReadString(b, ref o, (int)Unsigned(b, ref o, 1));
                case 0xda: return ReadString(b, ref o, (int)Unsigned(b, ref o, 2));
                case 0xdb: return ReadString(b, ref o, Length32(b, ref o));
                case 0xdc: return ReadArray(b, ref o, (int)Unsigned(b, ref o, 2), depth);
                case 0xdd: return ReadArray(b, ref o, Length32(b, ref o), depth);
                case 0xde: return ReadMap(b, ref o, (int)Unsigned(b, ref o, 2), depth);
                case 0xdf: return ReadMap(b, ref o, Length32(b, ref o), depth);
            }
            throw new FormatException("GameFuse multiplayer: unknown MessagePack byte 0x" + prefix.ToString("x2") + ".");
        }

        private static List<object> ReadArray(byte[] b, ref int o, int count, int depth)
        {
            if (count > b.Length - o) throw Truncated();
            var list = new List<object>(count);
            for (int i = 0; i < count; i++) list.Add(Read(b, ref o, depth + 1));
            return list;
        }

        private static Dictionary<string, object> ReadMap(byte[] b, ref int o, int count, int depth)
        {
            if (count > b.Length - o) throw Truncated();
            var map = new Dictionary<string, object>(count);
            for (int i = 0; i < count; i++)
            {
                var key = Read(b, ref o, depth + 1);
                var keyText = key as string ?? Convert.ToString(key, System.Globalization.CultureInfo.InvariantCulture) ?? "";
                map[keyText] = Read(b, ref o, depth + 1);
            }
            return map;
        }

        // JavaScript's msgpack writes `undefined` as extension type 0 with one zero byte: read it as null.
        // The timestamp extension (-1) becomes a DateTime (UTC). Anything else is returned as its raw bytes.
        private static object ReadExtension(byte[] b, ref int o, int length)
        {
            var type = (sbyte)Byte(b, ref o);
            var data = ReadBytes(b, ref o, length);
            if (type == 0 && length == 1 && data[0] == 0) return null;
            if (type == -1)
            {
                var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                int p = 0;
                if (length == 4) return epoch.AddSeconds(Unsigned(data, ref p, 4));
                if (length == 8)
                {
                    ulong both = Unsigned(data, ref p, 8);
                    long nanos = (long)(both >> 34);
                    long seconds = (long)(both & 0x3ffffffffUL);
                    return epoch.AddSeconds(seconds).AddTicks(nanos / 100);
                }
                if (length == 12)
                {
                    long nanos = (long)Unsigned(data, ref p, 4);
                    long seconds = (long)Unsigned(data, ref p, 8);
                    return epoch.AddSeconds(seconds).AddTicks(nanos / 100);
                }
            }
            return data;
        }

        private static string ReadString(byte[] b, ref int o, int length)
        {
            if (length < 0 || length > b.Length - o) throw Truncated();
            var s = Encoding.UTF8.GetString(b, o, length);
            o += length;
            return s;
        }

        private static byte[] ReadBytes(byte[] b, ref int o, int length)
        {
            if (length < 0 || length > b.Length - o) throw Truncated();
            var bytes = new byte[length];
            Buffer.BlockCopy(b, o, bytes, 0, length);
            o += length;
            return bytes;
        }

        private static int Length32(byte[] b, ref int o)
        {
            ulong length = Unsigned(b, ref o, 4);
            if (length > int.MaxValue) throw Truncated();
            return (int)length;
        }

        private static byte Byte(byte[] b, ref int o)
        {
            if (o >= b.Length) throw Truncated();
            return b[o++];
        }

        private static ulong Unsigned(byte[] b, ref int o, int size)
        {
            if (size > b.Length - o) throw Truncated();
            ulong value = 0;
            for (int i = 0; i < size; i++) value = (value << 8) | b[o++];
            return value;
        }

        private static FormatException Truncated()
        {
            return new FormatException("GameFuse multiplayer: a MessagePack value ends too early.");
        }
        #endregion
    }
}
