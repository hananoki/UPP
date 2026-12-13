using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace UPP.Core
{
	/// <summary>
	/// 設定ファイル用のJSON。書き出しはタブで字下げする(Tauri版と同じ形)。
	/// 読み取りはオブジェクトを Dictionary&lt;string, object&gt;、配列を List&lt;object&gt;、数値を double にする。
	/// System.Web.Extensions(JavaScriptSerializer)はWPFのXAMLのコンパイルで System.Web が見つからず失敗するので使わない。
	/// </summary>
	static class Json
	{
		static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

		public static object Parse(string text)
		{
			return new Parser(text).ParseDocument();
		}

		public static IDictionary<string, object> ReadObjectFile(string path)
		{
			var value = Parse(File.ReadAllText(path, Encoding.UTF8));
			if (value is IDictionary<string, object> obj)
			{
				return obj;
			}
			throw new InvalidDataException("JSONのオブジェクトではありません。");
		}

		/// <summary>途中で失敗しても元のファイルを壊さないよう、一時ファイルに書いてから置き換える。</summary>
		public static void WriteFile(string path, object value)
		{
			try
			{
				var dir = Path.GetDirectoryName(path);
				if (!string.IsNullOrEmpty(dir))
				{
					Directory.CreateDirectory(dir);
				}
				var temp = path + ".tmp";
				File.WriteAllText(temp, Stringify(value), Utf8NoBom);
				if (File.Exists(path))
				{
					try
					{
						File.Replace(temp, path, null);
					}
					catch (IOException)
					{
						File.Copy(temp, path, true);
						File.Delete(temp);
					}
				}
				else
				{
					File.Move(temp, path);
				}
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				throw new IOException($"{path} に保存できません: {e.Message}", e);
			}
		}

		public static string Stringify(object value)
		{
			var builder = new StringBuilder();
			Write(builder, value, 0);
			return builder.ToString();
		}

		static void Write(StringBuilder builder, object value, int depth)
		{
			switch (value)
			{
				case null:
					builder.Append("null");
					break;
				case string text:
					WriteString(builder, text);
					break;
				case bool flag:
					builder.Append(flag ? "true" : "false");
					break;
				case IEnumerable<KeyValuePair<string, object>> obj:
					WriteObject(builder, obj, depth);
					break;
				case IEnumerable list:
					WriteArray(builder, list, depth);
					break;
				case IFormattable number:
					builder.Append(number.ToString(null, CultureInfo.InvariantCulture));
					break;
				default:
					WriteString(builder, value.ToString());
					break;
			}
		}

		static void Indent(StringBuilder builder, int depth)
		{
			builder.Append('\t', depth);
		}

		static void WriteObject(StringBuilder builder, IEnumerable<KeyValuePair<string, object>> obj, int depth)
		{
			var first = true;
			builder.Append('{');
			foreach (var pair in obj)
			{
				builder.Append(first ? "\n" : ",\n");
				first = false;
				Indent(builder, depth + 1);
				WriteString(builder, pair.Key);
				builder.Append(": ");
				Write(builder, pair.Value, depth + 1);
			}
			if (!first)
			{
				builder.Append('\n');
				Indent(builder, depth);
			}
			builder.Append('}');
		}

		static void WriteArray(StringBuilder builder, IEnumerable list, int depth)
		{
			var first = true;
			builder.Append('[');
			foreach (var item in list)
			{
				builder.Append(first ? "\n" : ",\n");
				first = false;
				Indent(builder, depth + 1);
				Write(builder, item, depth + 1);
			}
			if (!first)
			{
				builder.Append('\n');
				Indent(builder, depth);
			}
			builder.Append(']');
		}

		static void WriteString(StringBuilder builder, string text)
		{
			builder.Append('"');
			foreach (var c in text)
			{
				switch (c)
				{
					case '"':
						builder.Append("\\\"");
						break;
					case '\\':
						builder.Append("\\\\");
						break;
					case '\n':
						builder.Append("\\n");
						break;
					case '\r':
						builder.Append("\\r");
						break;
					case '\t':
						builder.Append("\\t");
						break;
					case '\b':
						builder.Append("\\b");
						break;
					case '\f':
						builder.Append("\\f");
						break;
					default:
						if (c < 0x20)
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

		/* 読み取った値の取り出し。型が違えば既定値にする。 */

		public static string GetString(IDictionary<string, object> obj, string key)
		{
			return obj != null && obj.TryGetValue(key, out var value) && value is string text ? text : null;
		}

		public static bool GetBool(IDictionary<string, object> obj, string key)
		{
			return obj != null && obj.TryGetValue(key, out var value) && value is bool flag && flag;
		}

		public static double? GetNumber(IDictionary<string, object> obj, string key)
		{
			if (obj == null || !obj.TryGetValue(key, out var value) || value == null || value is string || value is bool)
			{
				return null;
			}
			try
			{
				return Convert.ToDouble(value, CultureInfo.InvariantCulture);
			}
			catch (Exception)
			{
				return null;
			}
		}

		public static IDictionary<string, object> GetObject(IDictionary<string, object> obj, string key)
		{
			return obj != null && obj.TryGetValue(key, out var value) ? value as IDictionary<string, object> : null;
		}

		public static List<object> GetArray(IDictionary<string, object> obj, string key)
		{
			var result = new List<object>();
			if (obj != null && obj.TryGetValue(key, out var value) && value is IEnumerable list && !(value is string) && !(value is IDictionary<string, object>))
			{
				foreach (var item in list)
				{
					result.Add(item);
				}
			}
			return result;
		}

		public static List<string> GetStrings(IDictionary<string, object> obj, string key)
		{
			var result = new List<string>();
			foreach (var item in GetArray(obj, key))
			{
				if (item is string text)
				{
					result.Add(text);
				}
			}
			return result;
		}
	}

	/// <summary>JSONの読み取り。設定ファイル程度の大きさを想定した、再帰下降の素直な実装。</summary>
	sealed class Parser
	{
		readonly string text;
		int position;

		public Parser(string text)
		{
			this.text = text ?? "";
		}

		public object ParseDocument()
		{
			// BOM は ReadAllText で外れるが、文字列で渡されたときのために飛ばす。
			if (position < text.Length && text[position] == '\uFEFF')
			{
				position++;
			}
			var value = ParseValue();
			SkipSpace();
			if (position < text.Length)
			{
				throw Error("値のあとに余分な文字があります");
			}
			return value;
		}

		FormatException Error(string message)
		{
			var line = 1;
			var column = 1;
			for (var i = 0; i < position && i < text.Length; i++)
			{
				if (text[i] == '\n')
				{
					line++;
					column = 1;
				}
				else
				{
					column++;
				}
			}
			return new FormatException($"{message}({line}行 {column}文字目)");
		}

		void SkipSpace()
		{
			while (position < text.Length && (text[position] == ' ' || text[position] == '\t' || text[position] == '\r' || text[position] == '\n'))
			{
				position++;
			}
		}

		object ParseValue()
		{
			SkipSpace();
			if (position >= text.Length)
			{
				throw Error("値がありません");
			}
			var c = text[position];
			switch (c)
			{
				case '{':
					return ParseObject();
				case '[':
					return ParseArray();
				case '"':
					return ParseString();
				case 't':
					Expect("true");
					return true;
				case 'f':
					Expect("false");
					return false;
				case 'n':
					Expect("null");
					return null;
				default:
					if (c == '-' || (c >= '0' && c <= '9'))
					{
						return ParseNumber();
					}
					throw Error($"予期しない文字 '{c}' があります");
			}
		}

		void Expect(string word)
		{
			if (string.CompareOrdinal(text, position, word, 0, word.Length) != 0)
			{
				throw Error($"{word} が正しくありません");
			}
			position += word.Length;
		}

		Dictionary<string, object> ParseObject()
		{
			var obj = new Dictionary<string, object>();
			position++;
			SkipSpace();
			if (position < text.Length && text[position] == '}')
			{
				position++;
				return obj;
			}
			while (true)
			{
				SkipSpace();
				if (position >= text.Length || text[position] != '"')
				{
					throw Error("キーの文字列がありません");
				}
				var key = ParseString();
				SkipSpace();
				if (position >= text.Length || text[position] != ':')
				{
					throw Error(": がありません");
				}
				position++;
				obj[key] = ParseValue();
				SkipSpace();
				if (position < text.Length && text[position] == ',')
				{
					position++;
					continue;
				}
				if (position < text.Length && text[position] == '}')
				{
					position++;
					return obj;
				}
				throw Error(", か } がありません");
			}
		}

		List<object> ParseArray()
		{
			var list = new List<object>();
			position++;
			SkipSpace();
			if (position < text.Length && text[position] == ']')
			{
				position++;
				return list;
			}
			while (true)
			{
				list.Add(ParseValue());
				SkipSpace();
				if (position < text.Length && text[position] == ',')
				{
					position++;
					continue;
				}
				if (position < text.Length && text[position] == ']')
				{
					position++;
					return list;
				}
				throw Error(", か ] がありません");
			}
		}

		string ParseString()
		{
			var builder = new StringBuilder();
			position++;
			while (true)
			{
				if (position >= text.Length)
				{
					throw Error("文字列が閉じていません");
				}
				var c = text[position++];
				if (c == '"')
				{
					return builder.ToString();
				}
				if (c != '\\')
				{
					builder.Append(c);
					continue;
				}
				if (position >= text.Length)
				{
					throw Error("文字列が閉じていません");
				}
				var escape = text[position++];
				switch (escape)
				{
					case '"':
					case '\\':
					case '/':
						builder.Append(escape);
						break;
					case 'b':
						builder.Append('\b');
						break;
					case 'f':
						builder.Append('\f');
						break;
					case 'n':
						builder.Append('\n');
						break;
					case 'r':
						builder.Append('\r');
						break;
					case 't':
						builder.Append('\t');
						break;
					case 'u':
						if (position + 4 > text.Length || !int.TryParse(text.Substring(position, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
						{
							throw Error("\\u のあとの16進数が正しくありません");
						}
						builder.Append((char)code);
						position += 4;
						break;
					default:
						throw Error($"\\{escape} は使えません");
				}
			}
		}

		double ParseNumber()
		{
			var start = position;
			while (position < text.Length && "+-0123456789.eE".IndexOf(text[position]) >= 0)
			{
				position++;
			}
			if (!double.TryParse(text.Substring(start, position - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
			{
				position = start;
				throw Error("数値が正しくありません");
			}
			return number;
		}
	}
}
