using System;
using System.Collections.Generic;
using System.IO;

namespace UPP.Core
{
	/// <summary>*.Build.cs のあるフォルダ(モジュール)。</summary>
	sealed class ModuleLocation
	{
		public string Name;
		/// <summary>モジュールのフォルダ(フルパス)。</summary>
		public string Dir;
		/// <summary>*.Build.cs のフルパス。</summary>
		public string BuildCs;
	}

	static class ModuleSearch
	{
		const string BuildCsSuffix = ".Build.cs";

		/// <summary>
		/// モジュールを探さないフォルダ。中身が多く、*.Build.cs を置く場所でもないもの。
		/// 名前が "." で始まるフォルダ(.git、.vs など)も見ない。
		/// </summary>
		internal static readonly HashSet<string> SkipDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{
			"Binaries", "Intermediate", "Saved", "Content", "DerivedDataCache", "Build",
		};

		/// <summary>dir とその下にあるモジュール。モジュールのフォルダの中はそれ以上探さない。リンクの先には入らない。</summary>
		public static List<ModuleLocation> FindBelow(string dir)
		{
			var result = new List<ModuleLocation>();
			Walk(dir, result);
			result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
			return result;
		}

		/// <summary>dir が入っているモジュール(dir 自身か親に *.Build.cs がある)。stopDir(プロジェクトのフォルダ)より上は見ない。</summary>
		public static ModuleLocation FindContaining(string dir, string stopDir)
		{
			var current = (dir ?? "").TrimEnd('\\');
			var stop = (stopDir ?? "").TrimEnd('\\');
			while (current.Length > 0 && FileOperations.IsSameOrInside(current, stop))
			{
				var module = BuildCsIn(current);
				if (module != null)
				{
					return module;
				}
				if (string.Equals(current, stop, StringComparison.OrdinalIgnoreCase))
				{
					break;
				}
				current = (Path.GetDirectoryName(current) ?? "").TrimEnd('\\');
			}
			return null;
		}

		static void Walk(string dir, List<ModuleLocation> result)
		{
			var module = BuildCsIn(dir);
			if (module != null)
			{
				result.Add(module);
				return;
			}
			IEnumerable<string> children;
			try
			{
				children = Directory.EnumerateDirectories(dir);
			}
			catch (Exception)
			{
				return;
			}
			foreach (var child in children)
			{
				var name = Path.GetFileName(child);
				if (name.StartsWith(".") || SkipDirs.Contains(name))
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
				Walk(child, result);
			}
		}

		static ModuleLocation BuildCsIn(string dir)
		{
			try
			{
				foreach (var path in Directory.EnumerateFiles(dir, "*" + BuildCsSuffix))
				{
					var name = Path.GetFileName(path);
					if (name.Length > BuildCsSuffix.Length && name.EndsWith(BuildCsSuffix, StringComparison.OrdinalIgnoreCase))
					{
						return new ModuleLocation
						{
							Name = name.Substring(0, name.Length - BuildCsSuffix.Length),
							Dir = dir,
							BuildCs = path,
						};
					}
				}
			}
			catch (Exception)
			{
			}
			return null;
		}
	}
}
