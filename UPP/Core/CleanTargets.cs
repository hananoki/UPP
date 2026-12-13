using System;
using System.Collections.Generic;
using System.IO;

namespace UPP.Core
{
	/// <summary>クリーンで削除するフォルダを探して消す(Tauri版の clean.rs と同じ対象)。</summary>
	static class CleanTargets
	{
		/// <summary>リンク先のフォルダを消さないよう、シンボリックリンクとジャンクションは対象外にする。</summary>
		static bool IsRealDir(string path)
		{
			try
			{
				var attributes = File.GetAttributes(path);
				return (attributes & FileAttributes.Directory) != 0 && (attributes & FileAttributes.ReparsePoint) == 0;
			}
			catch (Exception)
			{
				return false;
			}
		}

		/// <summary>Source のないプラグインは配布ビルドの可能性があり、消すと再ビルドできないので触らない。</summary>
		static void AddBuildOutputs(string root, List<string> targets)
		{
			if (!IsRealDir(Path.Combine(root, "Source")))
			{
				return;
			}
			foreach (var name in new[] { "Binaries", "Intermediate" })
			{
				var path = Path.Combine(root, name);
				if (IsRealDir(path))
				{
					targets.Add(path);
				}
			}
		}

		static void WalkPlugins(string dir, List<string> targets)
		{
			string[] entries;
			try
			{
				entries = Directory.GetFileSystemEntries(dir);
			}
			catch (Exception)
			{
				return;
			}
			foreach (var path in entries)
			{
				if (path.EndsWith(".uplugin", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
				{
					AddBuildOutputs(dir, targets);
					return;
				}
			}
			foreach (var path in entries)
			{
				if (IsRealDir(path))
				{
					WalkPlugins(path, targets);
				}
			}
		}

		/// <summary>プロジェクトと各プラグインの Binaries、Intermediate を返す。</summary>
		public static List<string> Find(string projectDir)
		{
			var targets = new List<string>();
			AddBuildOutputs(projectDir, targets);
			var plugins = Path.Combine(projectDir, "Plugins");
			if (IsRealDir(plugins))
			{
				WalkPlugins(plugins, targets);
			}
			targets.Sort(StringComparer.OrdinalIgnoreCase);
			return targets;
		}

		/// <summary>
		/// フォルダを中身ごと消す。読み取り専用のファイルも消し、リンクはリンク自体だけを消す(リンク先には入らない)。
		/// </summary>
		public static void DeleteTree(string dir)
		{
			foreach (var path in Directory.GetFileSystemEntries(dir))
			{
				var attributes = File.GetAttributes(path);
				if ((attributes & FileAttributes.Directory) != 0)
				{
					if ((attributes & FileAttributes.ReparsePoint) != 0)
					{
						Directory.Delete(path, false);
					}
					else
					{
						DeleteTree(path);
					}
				}
				else
				{
					if ((attributes & FileAttributes.ReadOnly) != 0)
					{
						File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
					}
					File.Delete(path);
				}
			}
			var self = File.GetAttributes(dir);
			if ((self & FileAttributes.ReadOnly) != 0)
			{
				File.SetAttributes(dir, self & ~FileAttributes.ReadOnly);
			}
			Directory.Delete(dir, false);
		}
	}
}
