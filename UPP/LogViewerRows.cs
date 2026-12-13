using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace UPP
{
	/// <summary>ログビューアの1行。Level は ""、"error"、"warning"(LogItemStyle で色を付ける)。</summary>
	public sealed class LogFileRow
	{
		public string Number { get; }
		public string Text { get; }
		public string Level { get; }
		internal string Lower { get; }

		public LogFileRow(int number, string text, string level)
		{
			Number = number.ToString();
			Text = text;
			Level = level ?? "";
			Lower = text.ToLowerInvariant();
		}
	}

	/// <summary>Saved\Logs のファイル(選ぶ欄の1項目)。</summary>
	public sealed class LogFileEntry
	{
		public string Path { get; }
		public string Name { get; }
		public string Detail { get; }

		public LogFileEntry(FileInfo file)
		{
			Path = file.FullName;
			Name = file.Name;
			Detail = $"{file.LastWriteTime:yyyy/MM/dd HH:mm:ss}  {FormatSize(file.Length)}";
		}

		static string FormatSize(long size)
		{
			if (size < 1024)
			{
				return $"{size} B";
			}
			if (size < 1024 * 1024)
			{
				return $"{size / 1024.0:0.#} KB";
			}
			return $"{size / 1024.0 / 1024.0:0.#} MB";
		}
	}

	/// <summary>ログのファイルから読んだ分。読むのは裏のスレッド。</summary>
	sealed class LogChunk
	{
		/// <summary>1回に読む上限。大きいファイルは何回かに分けて読み、画面を止めない。</summary>
		const int MaxChunk = 8 * 1024 * 1024;
		/// <summary>改行で終わっていない最後の行は、ファイルがこの時間変わっていなければ出す(書き途中の行を出さないため)。</summary>
		static readonly TimeSpan TailQuiet = TimeSpan.FromSeconds(3);
		static readonly Encoding Utf8Strict = new UTF8Encoding(false, true);
		static readonly Encoding Cp932 = Encoding.GetEncoding(932);

		static readonly Regex ErrorLine = new Regex(@"\b(Error|Fatal)\s*:|Fatal error|Assertion failed|Unhandled Exception|Critical error", RegexOptions.Compiled | RegexOptions.ECMAScript);
		static readonly Regex WarningLine = new Regex(@"\bWarning\s*:", RegexOptions.Compiled | RegexOptions.ECMAScript);

		/// <summary>ファイルが前より短くなった(作り直された)。最初から読み直す。</summary>
		public bool Restart { get; private set; }
		/// <summary>まだ続きがある(上限で切った)。</summary>
		public bool More { get; private set; }
		public long NextOffset { get; private set; }
		public List<LogFileRow> Rows { get; } = new List<LogFileRow>();

		/// <summary>UE のログの行の種類。"LogTemp: Error: ..."、"LogTemp: Warning: ..." の形。</summary>
		static string Classify(string text)
		{
			if (ErrorLine.IsMatch(text))
			{
				return "error";
			}
			if (WarningLine.IsMatch(text))
			{
				return "warning";
			}
			return "";
		}

		static string Decode(byte[] buffer, int start, int count)
		{
			try
			{
				return Utf8Strict.GetString(buffer, start, count);
			}
			catch (DecoderFallbackException)
			{
				return Cp932.GetString(buffer, start, count);
			}
		}

		/// <summary>offset から後ろを読む。改行(0x0A)の所で切るので、UTF-8 の文字の途中では切れない。</summary>
		public static LogChunk Read(string path, long offset, int firstNumber)
		{
			var chunk = new LogChunk { NextOffset = offset };
			// UE は書き込み中もファイルを開いているので、共有を許して開く。
			using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
			{
				var length = stream.Length;
				if (length < offset)
				{
					chunk.Restart = true;
					return chunk;
				}
				if (length == offset)
				{
					return chunk;
				}
				var count = (int)Math.Min(length - offset, MaxChunk);
				var buffer = new byte[count];
				stream.Seek(offset, SeekOrigin.Begin);
				var read = 0;
				while (read < count)
				{
					var n = stream.Read(buffer, read, count - read);
					if (n <= 0)
					{
						break;
					}
					read += n;
				}
				if (read == 0)
				{
					return chunk;
				}
				var used = Array.LastIndexOf(buffer, (byte)0x0A, read - 1) + 1;
				var atEnd = offset + read >= length;
				if (atEnd && used < read && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > TailQuiet)
				{
					used = read;
				}
				else if (used == 0 && read == MaxChunk)
				{
					// 改行のない長すぎる行。ここで切る。
					used = read;
				}
				if (used == 0)
				{
					return chunk;
				}
				var start = 0;
				if (offset == 0 && used >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF)
				{
					start = 3;
				}
				var text = Decode(buffer, start, used - start);
				var lines = text.Split('\n');
				// 改行で終わっていれば、最後の要素は空。
				var lineCount = text.Length > 0 && text[text.Length - 1] == '\n' ? lines.Length - 1 : lines.Length;
				for (var i = 0; i < lineCount; i++)
				{
					var line = lines[i];
					if (line.Length > 0 && line[line.Length - 1] == '\r')
					{
						line = line.Substring(0, line.Length - 1);
					}
					chunk.Rows.Add(new LogFileRow(firstNumber + i, line, Classify(line)));
				}
				chunk.NextOffset = offset + used;
				chunk.More = chunk.NextOffset < length && count == MaxChunk;
			}
			return chunk;
		}
	}
}
