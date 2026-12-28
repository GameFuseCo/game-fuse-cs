using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameFuse
{
    /// <summary>Class <c>GameFuseMultiplayerJson</c> is the small JSON reader and
    /// writer the multiplayer client uses for its HTTP calls. It uses the same value
    /// types as <c>GameFuseMsgPack</c> (null, bool, long, double, string,
    /// List&lt;object&gt;, Dictionary&lt;string, object&gt;), which the package's
    /// Boomlagoon JSONObject cannot write, and it has no UnityEngine dependency.
    /// </summary>
    /// <summary>A value that is already written as JSON. Serialize puts the text in as it is, so
    /// a value that was written once (to measure it) is not written again when it is sent.</summary>
    internal sealed class GameFuseMultiplayerJsonText
    {
        public readonly string Json;
        private object value;
        private bool parsed;

        public GameFuseMultiplayerJsonText(string json)
        {
            Json = json;
        }

        public GameFuseMultiplayerJsonText(string json, object value)
        {
            Json = json;
            this.value = value;
            parsed = true;
        }

        /// <summary>The value read back from the text (read once, then kept).</summary>
        public object Value
        {
            get
            {
                if (!parsed)
                {
                    value = GameFuseMultiplayerJson.Parse(Json);
                    parsed = true;
                }
                return value;
            }
        }

        public static object Plain(object value)
        {
            var text = value as GameFuseMultiplayerJsonText;
            return text != null ? text.Value : value;
        }
    }

    public static class GameFuseMultiplayerJson
    {
        #region write
        public static string Serialize(object value)
        {
            var output = new StringBuilder();
            Write(output, value, 0);
            return output.ToString();
        }

        private static void Write(StringBuilder output, object value, int depth)
        {
            if (depth > 64) throw new ArgumentException("GameFuse multiplayer: the value is nested too deeply to write as JSON.");
            switch (value)
            {
                case null:
                    output.Append("null");
                    return;
                case GameFuseMultiplayerJsonText text:
                    output.Append(text.Json); // already JSON: written as it is
                    return;
                case bool b:
                    output.Append(b ? "true" : "false");
                    return;
                case string s:
                    WriteString(output, s);
                    return;
                case char c:
                    WriteString(output, c.ToString());
                    return;
                case float f:
                    WriteDouble(output, f);
                    return;
                case double d:
                    WriteDouble(output, d);
                    return;
                case decimal m:
                    output.Append(m.ToString(CultureInfo.InvariantCulture));
                    return;
                case Enum e:
                    output.Append(Convert.ToInt64(e).ToString(CultureInfo.InvariantCulture));
                    return;
                case sbyte _:
                case byte _:
                case short _:
                case ushort _:
                case int _:
                case uint _:
                case long _:
                case ulong _:
                    output.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                    return;
                case IDictionary map:
                {
                    output.Append('{');
                    bool first = true;
                    foreach (DictionaryEntry entry in map)
                    {
                        if (!first) output.Append(',');
                        first = false;
                        WriteString(output, Convert.ToString(entry.Key, CultureInfo.InvariantCulture));
                        output.Append(':');
                        Write(output, entry.Value, depth + 1);
                    }
                    output.Append('}');
                    return;
                }
                case IEnumerable list:
                {
                    output.Append('[');
                    bool first = true;
                    foreach (var item in list)
                    {
                        if (!first) output.Append(',');
                        first = false;
                        Write(output, item, depth + 1);
                    }
                    output.Append(']');
                    return;
                }
            }
            throw new ArgumentException("GameFuse multiplayer cannot write a " + value.GetType().Name + " as JSON.");
        }

        private static void WriteDouble(StringBuilder output, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) output.Append("null");
            else output.Append(d.ToString("R", CultureInfo.InvariantCulture));
        }

        private static void WriteString(StringBuilder output, string s)
        {
            output.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': output.Append("\\\""); break;
                    case '\\': output.Append("\\\\"); break;
                    case '\n': output.Append("\\n"); break;
                    case '\r': output.Append("\\r"); break;
                    case '\t': output.Append("\\t"); break;
                    case '\b': output.Append("\\b"); break;
                    case '\f': output.Append("\\f"); break;
                    default:
                        if (c < 0x20) output.Append("\\u").Append(((int)c).ToString("x4"));
                        else output.Append(c);
                        break;
                }
            }
            output.Append('"');
        }
        #endregion

        #region read
        /// <summary>Parses JSON text. Throws FormatException if it is not JSON.</summary>
        public static object Parse(string text)
        {
            var reader = new Reader(text ?? "");
            reader.SkipSpace();
            var value = reader.ReadValue(0);
            reader.SkipSpace();
            if (!reader.AtEnd) throw new FormatException("GameFuse multiplayer: extra text after the JSON value.");
            return value;
        }

        private class Reader
        {
            private readonly string text;
            private int at;

            public Reader(string text) { this.text = text; }

            public bool AtEnd { get { return at >= text.Length; } }

            public void SkipSpace()
            {
                while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
            }

            private FormatException Bad(string what)
            {
                return new FormatException("GameFuse multiplayer: bad JSON (" + what + ") at character " + at + ".");
            }

            public object ReadValue(int depth)
            {
                if (depth > 64) throw Bad("nested too deeply");
                if (AtEnd) throw Bad("it ends too early");
                char c = text[at];
                if (c == '{') return ReadObject(depth);
                if (c == '[') return ReadArray(depth);
                if (c == '"') return ReadString();
                if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                if (Matches("true")) return true;
                if (Matches("false")) return false;
                if (Matches("null")) return null;
                throw Bad("unexpected '" + c + "'");
            }

            private bool Matches(string word)
            {
                if (string.CompareOrdinal(text, at, word, 0, word.Length) != 0) return false;
                at += word.Length;
                return true;
            }

            private Dictionary<string, object> ReadObject(int depth)
            {
                var map = new Dictionary<string, object>();
                at++; // {
                SkipSpace();
                if (!AtEnd && text[at] == '}') { at++; return map; }
                while (true)
                {
                    SkipSpace();
                    if (AtEnd || text[at] != '"') throw Bad("expected a key");
                    var key = ReadString();
                    SkipSpace();
                    if (AtEnd || text[at] != ':') throw Bad("expected ':'");
                    at++;
                    SkipSpace();
                    map[key] = ReadValue(depth + 1);
                    SkipSpace();
                    if (AtEnd) throw Bad("it ends too early");
                    if (text[at] == ',') { at++; continue; }
                    if (text[at] == '}') { at++; return map; }
                    throw Bad("expected ',' or '}'");
                }
            }

            private List<object> ReadArray(int depth)
            {
                var list = new List<object>();
                at++; // [
                SkipSpace();
                if (!AtEnd && text[at] == ']') { at++; return list; }
                while (true)
                {
                    SkipSpace();
                    list.Add(ReadValue(depth + 1));
                    SkipSpace();
                    if (AtEnd) throw Bad("it ends too early");
                    if (text[at] == ',') { at++; continue; }
                    if (text[at] == ']') { at++; return list; }
                    throw Bad("expected ',' or ']'");
                }
            }

            private string ReadString()
            {
                at++; // "
                var output = new StringBuilder();
                while (true)
                {
                    if (AtEnd) throw Bad("a string does not end");
                    char c = text[at++];
                    if (c == '"') return output.ToString();
                    if (c != '\\') { output.Append(c); continue; }
                    if (AtEnd) throw Bad("a string does not end");
                    char e = text[at++];
                    switch (e)
                    {
                        case '"': output.Append('"'); break;
                        case '\\': output.Append('\\'); break;
                        case '/': output.Append('/'); break;
                        case 'b': output.Append('\b'); break;
                        case 'f': output.Append('\f'); break;
                        case 'n': output.Append('\n'); break;
                        case 'r': output.Append('\r'); break;
                        case 't': output.Append('\t'); break;
                        case 'u':
                            if (at + 4 > text.Length) throw Bad("a \\u escape is cut short");
                            output.Append((char)int.Parse(text.Substring(at, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            at += 4;
                            break;
                        default: throw Bad("unknown escape \\" + e);
                    }
                }
            }

            private object ReadNumber()
            {
                int start = at;
                bool whole = true;
                if (text[at] == '-') at++;
                while (!AtEnd)
                {
                    char c = text[at];
                    if (c >= '0' && c <= '9') { at++; continue; }
                    if (c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') { whole = false; at++; continue; }
                    break;
                }
                var number = text.Substring(start, at - start);
                long n;
                if (whole && long.TryParse(number, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n)) return n;
                double d;
                if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
                throw Bad("bad number '" + number + "'");
            }
        }
        #endregion
    }
}
