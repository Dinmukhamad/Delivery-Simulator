using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DeliverySim
{
    /// <summary>
    /// Небольшой JSON-парсер и сериализатор. Объекты — Dictionary&lt;string, object&gt;,
    /// массивы — List&lt;object&gt;, числа — double, строки, bool и null.
    /// Нужен потому, что JsonUtility в Unity не умеет словари, а конфиги игры построены на них.
    /// </summary>
    public static class MiniJson
    {
        public static object Parse(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }
            try
            {
                var parser = new Parser(text);
                object value = parser.ParseValue();
                parser.SkipWhitespace();
                return parser.AtEnd ? value : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static Dictionary<string, object> ParseObject(string text)
        {
            return Parse(text) as Dictionary<string, object>;
        }

        public static string Serialize(object value, bool pretty = true)
        {
            var builder = new StringBuilder();
            Write(builder, value, pretty, 0);
            return builder.ToString();
        }

        sealed class Parser
        {
            readonly string _text;
            int _index;

            public Parser(string text)
            {
                _text = text;
                _index = 0;
            }

            public bool AtEnd { get { return _index >= _text.Length; } }

            public void SkipWhitespace()
            {
                while (_index < _text.Length && char.IsWhiteSpace(_text[_index]))
                {
                    _index++;
                }
            }

            public object ParseValue()
            {
                SkipWhitespace();
                if (AtEnd)
                {
                    throw new FormatException("Unexpected end");
                }
                char c = _text[_index];
                switch (c)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return ParseString();
                    case 't': Expect("true"); return true;
                    case 'f': Expect("false"); return false;
                    case 'n': Expect("null"); return null;
                    default: return ParseNumber();
                }
            }

            void Expect(string word)
            {
                if (string.CompareOrdinal(_text, _index, word, 0, word.Length) != 0)
                {
                    throw new FormatException("Unexpected token");
                }
                _index += word.Length;
            }

            Dictionary<string, object> ParseObject()
            {
                var result = new Dictionary<string, object>();
                _index++;
                SkipWhitespace();
                if (_index < _text.Length && _text[_index] == '}')
                {
                    _index++;
                    return result;
                }
                while (true)
                {
                    SkipWhitespace();
                    if (AtEnd || _text[_index] != '"')
                    {
                        throw new FormatException("Expected key");
                    }
                    string key = ParseString();
                    SkipWhitespace();
                    if (AtEnd || _text[_index] != ':')
                    {
                        throw new FormatException("Expected colon");
                    }
                    _index++;
                    result[key] = ParseValue();
                    SkipWhitespace();
                    if (AtEnd)
                    {
                        throw new FormatException("Unexpected end");
                    }
                    char c = _text[_index++];
                    if (c == '}')
                    {
                        return result;
                    }
                    if (c != ',')
                    {
                        throw new FormatException("Expected comma");
                    }
                }
            }

            List<object> ParseArray()
            {
                var result = new List<object>();
                _index++;
                SkipWhitespace();
                if (_index < _text.Length && _text[_index] == ']')
                {
                    _index++;
                    return result;
                }
                while (true)
                {
                    result.Add(ParseValue());
                    SkipWhitespace();
                    if (AtEnd)
                    {
                        throw new FormatException("Unexpected end");
                    }
                    char c = _text[_index++];
                    if (c == ']')
                    {
                        return result;
                    }
                    if (c != ',')
                    {
                        throw new FormatException("Expected comma");
                    }
                }
            }

            string ParseString()
            {
                var builder = new StringBuilder();
                _index++;
                while (true)
                {
                    if (AtEnd)
                    {
                        throw new FormatException("Unterminated string");
                    }
                    char c = _text[_index++];
                    if (c == '"')
                    {
                        return builder.ToString();
                    }
                    if (c != '\\')
                    {
                        builder.Append(c);
                        continue;
                    }
                    if (AtEnd)
                    {
                        throw new FormatException("Bad escape");
                    }
                    char e = _text[_index++];
                    switch (e)
                    {
                        case '"': builder.Append('"'); break;
                        case '\\': builder.Append('\\'); break;
                        case '/': builder.Append('/'); break;
                        case 'b': builder.Append('\b'); break;
                        case 'f': builder.Append('\f'); break;
                        case 'n': builder.Append('\n'); break;
                        case 'r': builder.Append('\r'); break;
                        case 't': builder.Append('\t'); break;
                        case 'u':
                            if (_index + 4 > _text.Length)
                            {
                                throw new FormatException("Bad unicode escape");
                            }
                            builder.Append((char)Convert.ToInt32(_text.Substring(_index, 4), 16));
                            _index += 4;
                            break;
                        default:
                            throw new FormatException("Bad escape");
                    }
                }
            }

            object ParseNumber()
            {
                int start = _index;
                while (_index < _text.Length && "+-0123456789.eE".IndexOf(_text[_index]) >= 0)
                {
                    _index++;
                }
                if (start == _index)
                {
                    throw new FormatException("Unexpected character");
                }
                return double.Parse(_text.Substring(start, _index - start), NumberStyles.Float, CultureInfo.InvariantCulture);
            }
        }

        static void Indent(StringBuilder builder, bool pretty, int depth)
        {
            if (!pretty)
            {
                return;
            }
            builder.Append('\n');
            builder.Append('\t', depth);
        }

        static void Write(StringBuilder builder, object value, bool pretty, int depth)
        {
            if (value == null)
            {
                builder.Append("null");
                return;
            }
            if (value is string)
            {
                WriteString(builder, (string)value);
                return;
            }
            if (value is bool)
            {
                builder.Append((bool)value ? "true" : "false");
                return;
            }
            if (value is IDictionary)
            {
                var dictionary = (IDictionary)value;
                builder.Append('{');
                bool first = true;
                foreach (DictionaryEntry entry in dictionary)
                {
                    if (!first)
                    {
                        builder.Append(',');
                    }
                    first = false;
                    Indent(builder, pretty, depth + 1);
                    WriteString(builder, entry.Key.ToString());
                    builder.Append(pretty ? ": " : ":");
                    Write(builder, entry.Value, pretty, depth + 1);
                }
                if (!first)
                {
                    Indent(builder, pretty, depth);
                }
                builder.Append('}');
                return;
            }
            if (value is IList)
            {
                var list = (IList)value;
                builder.Append('[');
                for (int i = 0; i < list.Count; i++)
                {
                    if (i > 0)
                    {
                        builder.Append(',');
                    }
                    Indent(builder, pretty, depth + 1);
                    Write(builder, list[i], pretty, depth + 1);
                }
                if (list.Count > 0)
                {
                    Indent(builder, pretty, depth);
                }
                builder.Append(']');
                return;
            }
            if (value is float || value is double || value is decimal)
            {
                double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (double.IsNaN(number) || double.IsInfinity(number))
                {
                    builder.Append('0');
                }
                else
                {
                    builder.Append(number.ToString("R", CultureInfo.InvariantCulture));
                }
                return;
            }
            if (value is int || value is long || value is short || value is byte || value is uint || value is ulong)
            {
                builder.Append(Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
                return;
            }
            WriteString(builder, value.ToString());
        }

        static void WriteString(StringBuilder builder, string value)
        {
            builder.Append('"');
            foreach (char c in value)
            {
                switch (c)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    case '\b': builder.Append("\\b"); break;
                    case '\f': builder.Append("\\f"); break;
                    default:
                        if (c < 32)
                        {
                            builder.Append("\\u").Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            builder.Append(c);
                        }
                        break;
                }
            }
            builder.Append('"');
        }
    }
}
