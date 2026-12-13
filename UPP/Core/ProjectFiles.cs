using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UPP.Core
{
	/// <summary>プロジェクトの中のファイルを探す部品。</summary>
	static class ProjectFiles
	{
		internal static bool IsExtension(string extension, string expected)
		{
			return string.Equals(extension, expected, StringComparison.OrdinalIgnoreCase);
		}

		internal static void EnsureAbsent(string path)
		{
			if (File.Exists(path) || Directory.Exists(path))
			{
				throw new IOException($"{path} はすでにあります。");
			}
		}

		/// <summary>root の下の、拡張子が extensions のファイル。モジュールを探すときと同じフォルダは見ない。</summary>
		internal static IEnumerable<string> EnumerateFiles(string root, string[] extensions)
		{
			if (!Directory.Exists(root))
			{
				yield break;
			}
			var pending = new Stack<string>();
			pending.Push(root);
			while (pending.Count > 0)
			{
				var dir = pending.Pop();
				string[] files;
				string[] children;
				try
				{
					files = Directory.GetFiles(dir);
					children = Directory.GetDirectories(dir);
				}
				catch (Exception)
				{
					continue;
				}
				foreach (var file in files)
				{
					var extension = Path.GetExtension(file);
					if (extensions.Any(item => IsExtension(extension, item)))
					{
						yield return file;
					}
				}
				foreach (var child in children)
				{
					var name = Path.GetFileName(child);
					if (name.StartsWith(".") || ModuleSearch.SkipDirs.Contains(name))
					{
						continue;
					}
					try
					{
						if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
						{
							continue;
						}
					}
					catch (Exception)
					{
						continue;
					}
					pending.Push(child);
				}
			}
		}
	}
}
