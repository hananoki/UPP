using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Windows;

namespace UPP.Core
{
	/// <summary>
	/// ファイルのコピーと切り取り。エクスプローラと同じ形式(ファイルの一覧と "Preferred DropEffect")で
	/// クリップボードに置くので、エクスプローラとの間でも貼り付けられる。
	/// </summary>
	static class FileClipboard
	{
		const string PreferredDropEffect = "Preferred DropEffect";
		const int DropEffectCopy = 1;
		const int DropEffectMove = 2;

		public static void Set(string[] paths, bool cut)
		{
			var files = new StringCollection();
			files.AddRange(paths);
			var data = new DataObject();
			data.SetFileDropList(files);
			data.SetData(PreferredDropEffect, new MemoryStream(BitConverter.GetBytes(cut ? DropEffectMove : DropEffectCopy)));
			Clipboard.SetDataObject(data, true);
		}

		/// <summary>貼り付けられるファイルがあるか。クリップボードを開けなければ false。</summary>
		public static bool HasFiles()
		{
			try
			{
				return Clipboard.ContainsFileDropList();
			}
			catch (Exception)
			{
				return false;
			}
		}

		/// <summary>ファイルがなければ null。cut は切り取りか。</summary>
		public static string[] Get(out bool cut)
		{
			cut = false;
			var data = Clipboard.GetDataObject();
			if (data == null || !data.GetDataPresent(DataFormats.FileDrop))
			{
				return null;
			}
			var paths = data.GetData(DataFormats.FileDrop) as string[];
			if (paths == null || paths.Length == 0)
			{
				return null;
			}
			if (data.GetDataPresent(PreferredDropEffect) && data.GetData(PreferredDropEffect) is MemoryStream stream)
			{
				var bytes = stream.ToArray();
				cut = bytes.Length >= 4 && (BitConverter.ToInt32(bytes, 0) & DropEffectMove) != 0;
			}
			return paths.Where(path => !string.IsNullOrEmpty(path)).ToArray();
		}

		/// <summary>切り取ったものを貼り付けたら、二度目の貼り付けで動かさないよう空にする。</summary>
		public static void Clear()
		{
			try
			{
				Clipboard.Clear();
			}
			catch (Exception)
			{
			}
		}
	}
}
