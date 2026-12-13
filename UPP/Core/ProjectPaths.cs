using System;
using System.Collections.Generic;
using System.IO;

namespace UPP.Core
{
	static class ProjectPaths
	{
		public static bool IsUproject(string path)
		{
			return path != null && path.EndsWith(".uproject", StringComparison.OrdinalIgnoreCase);
		}

		public static bool IsUpp(string path)
		{
			return path != null && path.EndsWith(".upp", StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>.uproject と .upp のどちらか。ドロップやダブルクリックで受け付けるもの。</summary>
		public static bool IsProjectFile(string path)
		{
			return IsUproject(path) || IsUpp(path);
		}

		/// <summary>AAA.upp が渡されたら、同じ場所の AAA.uproject を開く対象にする。</summary>
		public static string FromPath(string path)
		{
			return IsUpp(path) ? Path.ChangeExtension(path, ".uproject") : path;
		}

		/// <summary>コマンドライン引数から、開くプロジェクトを探す。ダブルクリック時はここにパスが入る。</summary>
		public static string FromArgs(IEnumerable<string> args)
		{
			foreach (var arg in args)
			{
				if (IsProjectFile(arg))
				{
					return FromPath(arg);
				}
			}
			return null;
		}

		/// <summary>AAA.uproject の設定は、同じ場所の AAA.upp に保存する。</summary>
		public static string UppPath(string project)
		{
			return Path.ChangeExtension(project, ".upp");
		}

		public static string Dir(string project)
		{
			return Path.GetDirectoryName(project) ?? "";
		}

		public static bool Same(string a, string b)
		{
			return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>.uproject と同じフォルダ配下のパスは相対にし、フォルダを移動しても使えるようにする。</summary>
		public static string ToRelative(string path, string projectDir)
		{
			if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(projectDir))
			{
				return path;
			}
			var dir = projectDir.Replace('/', '\\').TrimEnd('\\');
			var normalized = path.Replace('/', '\\').TrimEnd('\\');
			if (string.Equals(normalized, dir, StringComparison.OrdinalIgnoreCase))
			{
				return ".";
			}
			if (normalized.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase))
			{
				return normalized.Substring(dir.Length + 1);
			}
			return path;
		}

		/// <summary>相対パスは .uproject のあるフォルダを基準にする。絶対パスはそのまま。</summary>
		public static string Resolve(string projectDir, string path)
		{
			return Path.GetFullPath(Path.Combine(projectDir, path.Trim()));
		}
	}
}
