using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace UPP.Core
{
	/// <summary>AngelScript に対応しているか。</summary>
	enum AngelScriptSupport
	{
		/// <summary>エンジンが見つからないなど、判定できない。</summary>
		Unknown,
		Supported,
		NotSupported,
	}

	/// <summary>
	/// .uproject の EngineAssociation から使うエンジンを探す。
	/// 名前(GUID など)で登録したエンジンは HKCU\Software\Epic Games\Unreal Engine\Builds、
	/// ランチャーで入れたエンジン(5.4 などの版)は HKLM\SOFTWARE\EpicGames\Unreal Engine\{版} の InstalledDirectory、
	/// 空ならプロジェクトから上のフォルダへたどって Engine\Build\Build.version があるフォルダ。
	/// </summary>
	static class EngineInfo
	{
		const string BuildsKey = @"Software\Epic Games\Unreal Engine\Builds";
		const string LauncherKey = @"SOFTWARE\EpicGames\Unreal Engine\";
		static readonly Regex LauncherVersion = new Regex(@"^\d+\.\d+$", RegexOptions.ECMAScript);

		/// <summary>.uproject の EngineAssociation。読めなければ null、キーがなければ空。</summary>
		public static string ReadAssociation(string uproject)
		{
			try
			{
				return Json.GetString(Json.ReadObjectFile(uproject), "EngineAssociation") ?? "";
			}
			catch (Exception)
			{
				return null;
			}
		}

		/// <summary>エンジンのフォルダ(Engine の1つ上)。見つからなければ null。</summary>
		public static string FindEngineRoot(string uproject)
		{
			var association = ReadAssociation(uproject);
			if (association == null)
			{
				return null;
			}
			try
			{
				if (association.Length == 0)
				{
					return FindEnclosingEngine(Path.GetDirectoryName(Path.GetFullPath(uproject)));
				}
				var registered = FindRegistered(association);
				if (registered != null)
				{
					return registered;
				}
				if (LauncherVersion.IsMatch(association))
				{
					return FindLauncher(association);
				}
			}
			catch (Exception)
			{
			}
			return null;
		}

		/// <summary>
		/// AngelScript に対応しているか。AngelScript は Hazelight の改造版エンジンにしかないので、
		/// エンジンの Engine\Plugins\Angelscript\Angelscript.uplugin(なければ Engine\Plugins の2階層下までの Angelscript*.uplugin)があるかで見る。
		/// ランチャーの版で、登録したエンジンにも同じ名前がなければ、本家なので対応していない。
		/// </summary>
		public static AngelScriptSupport GetAngelScriptSupport(string uproject)
		{
			var association = ReadAssociation(uproject);
			if (association == null)
			{
				return AngelScriptSupport.Unknown;
			}
			try
			{
				if (association.Length > 0 && LauncherVersion.IsMatch(association) && FindRegistered(association) == null)
				{
					return AngelScriptSupport.NotSupported;
				}
				var root = FindEngineRoot(uproject);
				if (root == null)
				{
					return AngelScriptSupport.Unknown;
				}
				var plugins = Path.Combine(root, "Engine", "Plugins");
				if (!Directory.Exists(plugins))
				{
					return AngelScriptSupport.Unknown;
				}
				if (File.Exists(Path.Combine(plugins, "Angelscript", "Angelscript.uplugin")))
				{
					return AngelScriptSupport.Supported;
				}
				return HasAngelScriptPlugin(plugins, 2) ? AngelScriptSupport.Supported : AngelScriptSupport.NotSupported;
			}
			catch (Exception)
			{
				return AngelScriptSupport.Unknown;
			}
		}

		/// <summary>dir の下 depth 階層までのフォルダに Angelscript*.uplugin があるか。読めないフォルダは飛ばす。</summary>
		static bool HasAngelScriptPlugin(string dir, int depth)
		{
			string[] children;
			try
			{
				children = Directory.GetDirectories(dir);
			}
			catch (Exception)
			{
				return false;
			}
			foreach (var child in children)
			{
				try
				{
					if (Directory.EnumerateFiles(child, "Angelscript*.uplugin").Any())
					{
						return true;
					}
				}
				catch (Exception)
				{
					continue;
				}
				if (depth > 1 && HasAngelScriptPlugin(child, depth - 1))
				{
					return true;
				}
			}
			return false;
		}

		/// <summary>Builds に name で登録したエンジン。大文字と小文字は区別しない。</summary>
		static string FindRegistered(string name)
		{
			using (var key = Registry.CurrentUser.OpenSubKey(BuildsKey))
			{
				if (key == null)
				{
					return null;
				}
				var valueName = key.GetValueNames().FirstOrDefault(item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase));
				return valueName == null ? null : ExistingDir(key.GetValue(valueName) as string);
			}
		}

		static string FindLauncher(string version)
		{
			using (var key = Registry.LocalMachine.OpenSubKey(LauncherKey + version))
			{
				return ExistingDir(key?.GetValue("InstalledDirectory") as string);
			}
		}

		/// <summary>dir から上へたどり、Engine\Build\Build.version があるフォルダ。</summary>
		static string FindEnclosingEngine(string dir)
		{
			for (var current = dir; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
			{
				if (File.Exists(Path.Combine(current, "Engine", "Build", "Build.version")))
				{
					return current;
				}
			}
			return null;
		}

		static string ExistingDir(string path)
		{
			if (string.IsNullOrWhiteSpace(path))
			{
				return null;
			}
			path = Path.GetFullPath(path.Trim().TrimEnd('\\', '/'));
			return Directory.Exists(path) ? path : null;
		}
	}
}
