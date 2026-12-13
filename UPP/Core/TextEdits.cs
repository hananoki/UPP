using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UPP.Core
{
	/// <summary>文字コードと BOM を保ったまま読み書きするテキストファイル。</summary>
	sealed class TextFile
	{
		public string Path;
		/// <summary>先頭の BOM。なければ空。</summary>
		public byte[] Preamble;
		/// <summary>本文の文字コード(BOM なし)。</summary>
		public Encoding Encoding;
		public string Text;
		/// <summary>読んだときの更新日時。新しく作るファイルは null。</summary>
		public DateTime? Stamp;

		static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

		/// <summary>BOM があればそれに従い、なければ UTF-8、UTF-8 として読めなければ CP932。</summary>
		public static TextFile Load(string path)
		{
			var bytes = File.ReadAllBytes(path);
			var file = new TextFile { Path = path, Stamp = File.GetLastWriteTimeUtc(path) };
			var skip = 0;
			if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
			{
				skip = 3;
				file.Encoding = new UTF8Encoding(false);
			}
			else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
			{
				skip = 2;
				file.Encoding = new UnicodeEncoding(false, false);
			}
			else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
			{
				skip = 2;
				file.Encoding = new UnicodeEncoding(true, false);
			}
			file.Preamble = bytes.Take(skip).ToArray();
			if (file.Encoding != null)
			{
				file.Text = file.Encoding.GetString(bytes, skip, bytes.Length - skip);
				return file;
			}
			try
			{
				file.Text = StrictUtf8.GetString(bytes);
				file.Encoding = new UTF8Encoding(false);
			}
			catch (DecoderFallbackException)
			{
				file.Encoding = Encoding.GetEncoding(932);
				file.Text = file.Encoding.GetString(bytes);
			}
			return file;
		}

		public static TextFile CreateNew(string path)
		{
			return new TextFile { Path = path, Preamble = new byte[0], Encoding = new UTF8Encoding(false), Text = "" };
		}

		public byte[] ToBytes(string text)
		{
			var body = Encoding.GetBytes(text);
			var result = new byte[Preamble.Length + body.Length];
			Buffer.BlockCopy(Preamble, 0, result, 0, Preamble.Length);
			Buffer.BlockCopy(body, 0, result, Preamble.Length, body.Length);
			return result;
		}
	}

	/// <summary>書き換えるファイル1つ分。</summary>
	sealed class TextEdit
	{
		public TextFile File;
		public string NewText;
		/// <summary>確認の画面に出す、書き換えの内容(「OLD_API ×3」など)。</summary>
		public readonly List<string> Notes = new List<string>();
	}

	/// <summary>TextEdit を作る書き換えの部品。モジュール名変更、クラス名変更、ソースの移動、モジュール追加で使う。</summary>
	static class TextEdits
	{
		/// <summary>読めなければ、パスを付けた IOException にする。</summary>
		internal static TextFile Load(string path)
		{
			try
			{
				return TextFile.Load(path);
			}
			catch (Exception error)
			{
				throw new IOException($"{path} を読めません: {error.Message}", error);
			}
		}

		internal static TextEdit GetEdit(Dictionary<string, TextEdit> edits, string path)
		{
			if (!edits.TryGetValue(path, out var edit))
			{
				var file = Load(path);
				edit = new TextEdit { File = file, NewText = file.Text };
				edits[path] = edit;
			}
			return edit;
		}

		/// <summary>
		/// path に regex を当てる。読んだファイルは edits に残し(1回だけ読む)、書き換えのないもの(Notes が空)は最後に除く。
		/// </summary>
		internal static TextEdit Edit(Dictionary<string, TextEdit> edits, string path, Regex regex, string replacement, string label)
		{
			var edit = GetEdit(edits, path);
			var count = 0;
			var result = regex.Replace(edit.NewText, match =>
			{
				count++;
				return match.Result(replacement);
			});
			if (count > 0)
			{
				edit.NewText = result;
				edit.Notes.Add(count == 1 ? label : $"{label} ×{count}");
			}
			return edit;
		}

		/// <summary>JSON の key の配列の中だけに regex を当てる(.uproject の Plugins にある同じ名前を変えないように)。</summary>
		internal static TextEdit EditJsonArray(Dictionary<string, TextEdit> edits, string path, string key, Regex regex, string replacement, string label)
		{
			if (!File.Exists(path))
			{
				return null;
			}
			var edit = GetEdit(edits, path);
			var text = edit.NewText;
			if (!FindJsonArray(text, key, out var start, out var end))
			{
				return null;
			}
			var count = 0;
			var inner = regex.Replace(text.Substring(start, end - start), match =>
			{
				count++;
				return match.Result(replacement);
			});
			if (count == 0)
			{
				return null;
			}
			edit.NewText = text.Substring(0, start) + inner + text.Substring(end);
			edit.Notes.Add(count == 1 ? label : $"{label} ×{count}");
			return edit;
		}

		/// <summary>"key": [ ... ] の [ の次から ] の手前まで。</summary>
		internal static bool FindJsonArray(string text, string key, out int start, out int end)
		{
			start = 0;
			end = 0;
			var match = Regex.Match(text, $"\"{Regex.Escape(key)}\"\\s*:\\s*\\[");
			if (!match.Success)
			{
				return false;
			}
			start = match.Index + match.Length;
			var depth = 1;
			var inString = false;
			for (var i = start; i < text.Length; i++)
			{
				var c = text[i];
				if (inString)
				{
					if (c == '\\')
					{
						i++;
					}
					else if (c == '"')
					{
						inString = false;
					}
				}
				else if (c == '"')
				{
					inString = true;
				}
				else if (c == '[')
				{
					depth++;
				}
				else if (c == ']')
				{
					depth--;
					if (depth == 0)
					{
						end = i;
						return true;
					}
				}
			}
			return false;
		}

		/// <summary>[CoreRedirects] の最後に line を足す。節がなければ末尾に節を作る。改行はファイルに合わせる。</summary>
		internal static string AddRedirect(string text, string line)
		{
			var newline = text.Contains("\r\n") || text.Length == 0 ? "\r\n" : "\n";
			var section = Regex.Match(text, @"^[ \t]*\[CoreRedirects\][ \t]*\r?$", RegexOptions.Multiline);
			if (section.Success)
			{
				var bodyStart = section.Index + section.Length;
				var next = Regex.Match(text.Substring(bodyStart), @"^[ \t]*\[", RegexOptions.Multiline);
				var sectionEnd = next.Success ? bodyStart + next.Index : text.Length;
				var insertAt = bodyStart + text.Substring(bodyStart, sectionEnd - bodyStart).TrimEnd().Length;
				return text.Substring(0, insertAt) + newline + line + text.Substring(insertAt);
			}
			var head = text;
			if (head.Length > 0 && !head.EndsWith("\n"))
			{
				head += newline;
			}
			if (head.Length > 0)
			{
				head += newline;
			}
			return head + "[CoreRedirects]" + newline + line + newline;
		}
	}
}
