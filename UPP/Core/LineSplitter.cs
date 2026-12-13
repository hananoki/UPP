using System.Collections.Generic;
using System.IO;

namespace UPP.Core
{
	/// <summary>バイト列を行に分割する(Tauri版の lines.rs と同じ動き)。</summary>
	sealed class LineSplitter
	{
		const int MaxLineBytes = 64 * 1024;

		readonly MemoryStream buffer = new MemoryStream();
		bool pendingCr;

		/// <summary>
		/// LF、CRLF、CRCRLF、単独CR(進捗表示)を行末として扱う。
		/// 改行がチャンク境界をまたいでも1つの行末として数える。
		/// </summary>
		public List<byte[]> Feed(byte[] chunk, int count)
		{
			var lines = new List<byte[]>();
			for (var i = 0; i < count; i++)
			{
				var value = chunk[i];
				if (pendingCr)
				{
					if (value == (byte)'\n')
					{
						pendingCr = false;
						continue;
					}
					if (value == (byte)'\r')
					{
						continue;
					}
					pendingCr = false;
				}
				if (value == (byte)'\n')
				{
					lines.Add(Take());
				}
				else if (value == (byte)'\r')
				{
					lines.Add(Take());
					pendingCr = true;
				}
				else
				{
					buffer.WriteByte(value);
					if (buffer.Length >= MaxLineBytes)
					{
						lines.Add(Take());
					}
				}
			}
			return lines;
		}

		/// <summary>改行で終わらなかった最後の行を返す。なければ null。</summary>
		public byte[] Finish()
		{
			return buffer.Length > 0 ? Take() : null;
		}

		byte[] Take()
		{
			var line = buffer.ToArray();
			buffer.SetLength(0);
			return line;
		}
	}
}
