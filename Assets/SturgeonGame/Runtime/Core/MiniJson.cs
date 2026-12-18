using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SturgeonGame.Core
{
    /// <summary>작은 JSON 읽기·쓰기. Unity의 JsonUtility는 2차원 배열과 자유 형식 객체(params, legend)를 못 읽어서 직접 만든다.
    /// 객체 → Dictionary&lt;string, object&gt;, 배열 → List&lt;object&gt;, 숫자 → double, 그 밖은 string/bool/null.</summary>
    public static class MiniJson
    {
        public static object Parse(string text)
        {
            var parser = new Parser(text ?? "");
            parser.SkipSpace();
            var value = parser.ReadValue();
            parser.SkipSpace();
            if (!parser.AtEnd)
                throw parser.Error("JSON 뒤에 남는 글자가 있습니다");
            return value;
        }

        sealed class Parser
        {
            readonly string s;
            int i;

            public Parser(string text)
            {
                s = text;
                if (s.Length > 0 && s[0] == '\uFEFF') i = 1;
            }

            public bool AtEnd => i >= s.Length;

            public FormatException Error(string message) => new FormatException($"{message} (위치 {i})");

            public void SkipSpace()
            {
                while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
            }

            public object ReadValue()
            {
                if (AtEnd) throw Error("JSON이 중간에 끝났습니다");
                char ch = s[i];
                switch (ch)
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default:
                        if (ch == '-' || (ch >= '0' && ch <= '9')) return ReadNumber();
                        throw Error($"알 수 없는 글자 '{ch}'");
                }
            }

            void Expect(string word)
            {
                if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0) throw Error($"'{word}'가 와야 합니다");
                i += word.Length;
            }

            Dictionary<string, object> ReadObject()
            {
                var result = new Dictionary<string, object>();
                i++;
                SkipSpace();
                if (!AtEnd && s[i] == '}') { i++; return result; }
                while (true)
                {
                    SkipSpace();
                    if (AtEnd || s[i] != '"') throw Error("객체의 이름이 와야 합니다");
                    string key = ReadString();
                    SkipSpace();
                    if (AtEnd || s[i] != ':') throw Error("':'가 와야 합니다");
                    i++;
                    SkipSpace();
                    result[key] = ReadValue();
                    SkipSpace();
                    if (AtEnd) throw Error("객체가 닫히지 않았습니다");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == '}') { i++; return result; }
                    throw Error("',' 또는 '}'가 와야 합니다");
                }
            }

            List<object> ReadArray()
            {
                var result = new List<object>();
                i++;
                SkipSpace();
                if (!AtEnd && s[i] == ']') { i++; return result; }
                while (true)
                {
                    SkipSpace();
                    result.Add(ReadValue());
                    SkipSpace();
                    if (AtEnd) throw Error("배열이 닫히지 않았습니다");
                    if (s[i] == ',') { i++; continue; }
                    if (s[i] == ']') { i++; return result; }
                    throw Error("',' 또는 ']'가 와야 합니다");
                }
            }

            string ReadString()
            {
                var sb = new StringBuilder();
                i++;
                while (true)
                {
                    if (AtEnd) throw Error("문자열이 닫히지 않았습니다");
                    char ch = s[i++];
                    if (ch == '"') return sb.ToString();
                    if (ch != '\\') { sb.Append(ch); continue; }
                    if (AtEnd) throw Error("잘못된 이스케이프");
                    char esc = s[i++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (i + 4 > s.Length) throw Error("잘못된 \\u 이스케이프");
                            sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            i += 4;
                            break;
                        default: throw Error($"잘못된 이스케이프 '\\{esc}'");
                    }
                }
            }

            double ReadNumber()
            {
                int begin = i;
                if (s[i] == '-') i++;
                while (i < s.Length && "0123456789.eE+-".IndexOf(s[i]) >= 0) i++;
                if (!double.TryParse(s.Substring(begin, i - begin), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                    throw Error("잘못된 숫자");
                return value;
            }
        }

        // ---- 쓰기 (결과 기록용)

        public static string Serialize(object value)
        {
            var sb = new StringBuilder();
            Write(sb, value);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object value)
        {
            switch (value)
            {
                case null: sb.Append("null"); break;
                case string str: WriteString(sb, str); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case char ch: WriteString(sb, ch.ToString()); break;
                case int n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case long n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case float f: sb.Append(((double)f).ToString("R", CultureInfo.InvariantCulture)); break;
                case double d:
                    sb.Append(double.IsNaN(d) || double.IsInfinity(d) ? "null" : d.ToString("R", CultureInfo.InvariantCulture));
                    break;
                case IDictionary<string, object> dict:
                    sb.Append('{');
                    bool first = true;
                    foreach (var pair in dict)
                    {
                        if (!first) sb.Append(',');
                        first = false;
                        WriteString(sb, pair.Key);
                        sb.Append(':');
                        Write(sb, pair.Value);
                    }
                    sb.Append('}');
                    break;
                case System.Collections.IEnumerable list:
                    sb.Append('[');
                    bool firstItem = true;
                    foreach (var item in list)
                    {
                        if (!firstItem) sb.Append(',');
                        firstItem = false;
                        Write(sb, item);
                    }
                    sb.Append(']');
                    break;
                default:
                    WriteString(sb, Convert.ToString(value, CultureInfo.InvariantCulture));
                    break;
            }
        }

        static void WriteString(StringBuilder sb, string str)
        {
            sb.Append('"');
            foreach (char ch in str)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < ' ') sb.Append("\\u").Append(((int)ch).ToString("x4"));
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
