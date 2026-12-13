using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UPP.Core
{
	/// <summary>
	/// モジュールの追加。Source(プロジェクトかプラグインの)の下に 名前\名前.Build.cs、名前\名前.h、名前\名前.cpp を作り、
	/// .uproject(プラグインなら .uplugin)の Modules に Name、Type、LoadingPhase を足す。
	/// </summary>
	static class NewModule
	{
		static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

		public static readonly IReadOnlyList<string> Types = new[]
		{
			"Runtime", "Editor", "Developer", "DeveloperTool", "UncookedOnly", "CookedOnly",
			"RuntimeNoCommandlet", "RuntimeAndProgram", "EditorNoCommandlet", "EditorAndProgram",
			"ServerOnly", "ClientOnly", "ClientOnlyNoCommandlet", "Program",
		};

		public static readonly IReadOnlyList<string> LoadingPhases = new[]
		{
			"Default", "PreDefault", "PostDefault", "PostEngineInit", "PostConfigInit",
			"PreEarlyLoadingScreen", "PreLoadingScreen", "PostSplashScreen", "EarliestPossible", "None",
		};

		/// <summary>dir がモジュールを追加できる Source か(プロジェクトの直下か、.uplugin のあるフォルダの直下)。</summary>
		public static bool IsSourceRoot(string projectDir, string dir)
		{
			if (!string.Equals(Path.GetFileName(dir.TrimEnd('\\')), "Source", StringComparison.OrdinalIgnoreCase))
			{
				return false;
			}
			var parent = Path.GetDirectoryName(dir.TrimEnd('\\'));
			if (parent == null)
			{
				return false;
			}
			if (string.Equals(parent, projectDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
			return PluginDescriptor(parent) != null;
		}

		/// <summary>Source に足すモジュールを書き込む .uproject か .uplugin。</summary>
		public static string DescriptorFor(string projectDir, string projectFile, string sourceDir)
		{
			var parent = Path.GetDirectoryName(sourceDir.TrimEnd('\\'));
			if (parent != null && string.Equals(parent, projectDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
			{
				return projectFile;
			}
			return PluginDescriptor(parent) ?? projectFile;
		}

		static string PluginDescriptor(string dir)
		{
			try
			{
				return Directory.EnumerateFiles(dir, "*.uplugin").FirstOrDefault();
			}
			catch (Exception)
			{
				return null;
			}
		}

		/// <summary>作るファイル(Source からの相対)。</summary>
		public static List<string> Files(string name)
		{
			return new List<string>
			{
				$"{name}\\{name}.Build.cs",
				$"{name}\\{name}.h",
				$"{name}\\{name}.cpp",
			};
		}

		/// <summary>作る。作ったモジュールのフォルダを返す。使えない名前などは例外(何も作らない)。</summary>
		public static string Create(string projectDir, string projectFile, string sourceDir, string name, string type, string loadingPhase)
		{
			var error = ModuleRename.CheckName(name);
			if (error != null)
			{
				throw new ArgumentException(error);
			}
			var moduleDir = Path.Combine(sourceDir, name);
			if (File.Exists(moduleDir) || Directory.Exists(moduleDir))
			{
				throw new IOException($"{name} はすでにあります。");
			}
			if (ModuleSearch.FindBelow(projectDir).Any(module => string.Equals(module.Name, name, StringComparison.OrdinalIgnoreCase)))
			{
				throw new ArgumentException($"{name} というモジュールはすでにあります。");
			}

			// 先に .uproject/.uplugin の書き換えを作っておき、だめならファイルを作らない。
			var descriptor = DescriptorFor(projectDir, projectFile, sourceDir);
			var file = TextFile.Load(descriptor);
			if (HasModule(file.Text, name))
			{
				throw new ArgumentException($"{Path.GetFileName(descriptor)} の Modules に {name} がすでにあります。");
			}
			var newText = AddModuleEntry(file.Text, name, type, loadingPhase);
			try
			{
				Json.Parse(newText);
			}
			catch (Exception parseError)
			{
				throw new InvalidDataException($"{Path.GetFileName(descriptor)} に Modules を追加できません: {parseError.Message}", parseError);
			}

			var contents = new[]
			{
				Expand(LoadTemplate("ModuleBuild.txt"), name),
				Expand(LoadTemplate("ModuleHeader.txt"), name),
				Expand(LoadTemplate("ModuleSource.txt"), name),
			};
			var paths = Files(name).Select(relative => Path.Combine(sourceDir, relative)).ToList();
			try
			{
				for (var i = 0; i < paths.Count; i++)
				{
					Directory.CreateDirectory(Path.GetDirectoryName(paths[i]));
					File.WriteAllText(paths[i], contents[i], Utf8NoBom);
				}
				File.WriteAllBytes(descriptor, file.ToBytes(newText));
			}
			catch (Exception writeError)
			{
				// 途中までできたものは消す(.uproject/.uplugin は最後に書くので、ここに来たときは変わっていない)。
				try
				{
					if (Directory.Exists(moduleDir))
					{
						Directory.Delete(moduleDir, true);
					}
				}
				catch (Exception)
				{
				}
				throw new IOException($"モジュールを作成できません: {writeError.Message}", writeError);
			}
			return moduleDir;
		}

		static bool HasModule(string text, string name)
		{
			try
			{
				if (Json.Parse(text) is IDictionary<string, object> root)
				{
					return Json.GetArray(root, "Modules").OfType<IDictionary<string, object>>()
						.Any(module => string.Equals(Json.GetString(module, "Name"), name, StringComparison.OrdinalIgnoreCase));
				}
			}
			catch (Exception)
			{
			}
			return false;
		}

		/// <summary>
		/// Modules の配列の最後に足す。字下げは "Modules" の行に合わせる。Modules がなければ、ルートの最後に作る。
		/// 改行はファイルに合わせる。ほかの所の書き方は変えない。
		/// </summary>
		static string AddModuleEntry(string text, string name, string type, string loadingPhase)
		{
			var newline = text.Contains("\r\n") ? "\r\n" : "\n";
			string Entry(string indent, string unit)
			{
				var child = indent + unit;
				return indent + "{" + newline
					+ child + $"\"Name\": \"{name}\"," + newline
					+ child + $"\"Type\": \"{type}\"," + newline
					+ child + $"\"LoadingPhase\": \"{loadingPhase}\"" + newline
					+ indent + "}";
			}

			var key = Regex.Match(text, "^([ \\t]*)\"Modules\"\\s*:\\s*\\[", RegexOptions.Multiline);
			if (key.Success && TextEdits.FindJsonArray(text, "Modules", out var start, out var end))
			{
				var indent = key.Groups[1].Value;
				var unit = indent.Length > 0 ? (indent[0] == '\t' ? "\t" : indent) : "\t";
				var entry = Entry(indent + unit, unit);
				var inner = text.Substring(start, end - start);
				if (inner.Trim().Length == 0)
				{
					return text.Substring(0, start) + newline + entry + newline + indent + text.Substring(end);
				}
				var last = start + inner.TrimEnd().Length;
				return text.Substring(0, last) + "," + newline + entry + text.Substring(last);
			}

			var close = text.LastIndexOf('}');
			if (close < 0)
			{
				throw new InvalidDataException("JSONのオブジェクトではありません。");
			}
			var before = text.Substring(0, close).TrimEnd();
			var separator = before.EndsWith("{") ? "" : ",";
			return before + separator + newline
				+ "\t\"Modules\": [" + newline
				+ Entry("\t\t", "\t") + newline
				+ "\t]" + newline
				+ text.Substring(close);
		}

		/// <summary>埋め込んだひな形を読む。改行は CRLF にそろえる。</summary>
		static string LoadTemplate(string file)
		{
			var assembly = typeof(NewModule).Assembly;
			var resource = "UPP.Templates.Module." + file;
			using (var stream = assembly.GetManifestResourceStream(resource))
			{
				if (stream == null)
				{
					throw new FileNotFoundException($"ひな形が見つかりません: {resource}");
				}
				using (var reader = new StreamReader(stream, Encoding.UTF8))
				{
					return reader.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n");
				}
			}
		}

		static string Expand(string text, string name)
		{
			return text.Replace("$(ModuleName)", name);
		}
	}
}
