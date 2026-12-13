using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UPP.Core
{
	/// <summary>フォルダの中の1項目。</summary>
	sealed class FileEntry
	{
		public string Name;
		public bool IsDir;
		/// <summary>フォルダの中にフォルダがあるか。ツリーの開閉ボタンを出すかに使う。</summary>
		public bool HasChildren;
		public DateTime? Modified;
	}

	/// <summary>プロジェクトエクスプローラに表示するフォルダの中身を読む(Tauri版の tree.rs と同じ動き)。</summary>
	static class FileTree
	{
		/// <summary>
		/// 相対パス(区切りは \)をプロジェクトのフォルダ配下の絶対パスにする。
		/// 画面が渡すのは一覧で選んだ名前をつないだものだけなので、外へ出るパスは受け付けない。
		/// </summary>
		public static string Resolve(string projectDir, string relative)
		{
			var path = projectDir;
			foreach (var part in (relative ?? "").Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
			{
				if (part == "." || part == ".." || part.Contains(":"))
				{
					throw new InvalidOperationException($"プロジェクトの外は開けません: {relative}");
				}
				path = Path.Combine(path, part);
			}
			return path;
		}

		public static string Join(string dir, string name)
		{
			return dir.Length > 0 ? dir + "\\" + name : name;
		}

		public static string Parent(string path)
		{
			var index = path.LastIndexOf('\\');
			return index > 0 ? path.Substring(0, index) : "";
		}

		public static string BaseName(string path)
		{
			var index = path.LastIndexOfAny(new[] { '\\', '/' });
			return index >= 0 ? path.Substring(index + 1) : path;
		}

		static bool HasSubfolder(string dir)
		{
			try
			{
				return Directory.EnumerateDirectories(dir).Any();
			}
			catch (Exception)
			{
				return false;
			}
		}

		/// <summary>
		/// フォルダを先に、それぞれ名前順(大文字小文字を区別しない)で返す。
		/// リンクやジャンクションはフォルダとして辿れるようにする。
		/// </summary>
		public static List<FileEntry> List(string dir)
		{
			IEnumerable<FileSystemInfo> infos;
			try
			{
				infos = new DirectoryInfo(dir).GetFileSystemInfos();
			}
			catch (Exception e)
			{
				throw new IOException($"{dir} を開けません: {e.Message}", e);
			}
			var list = new List<FileEntry>();
			foreach (var info in infos)
			{
				var isDir = (info.Attributes & FileAttributes.Directory) != 0;
				DateTime? modified = null;
				try
				{
					modified = info.LastWriteTime;
				}
				catch (Exception)
				{
				}
				list.Add(new FileEntry
				{
					Name = info.Name,
					IsDir = isDir,
					HasChildren = isDir && HasSubfolder(info.FullName),
					Modified = modified,
				});
			}
			list.Sort((a, b) => a.IsDir != b.IsDir ? (a.IsDir ? -1 : 1) : StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
			return list;
		}
	}
}
