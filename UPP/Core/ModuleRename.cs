using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace UPP.Core
{
	/// <summary>モジュール名の変更で行うこと。Plan で作り、確認のあと Apply で行う。</summary>
	sealed class ModuleRenamePlan
	{
		public string ProjectDir;
		public string ProjectName;
		public ModuleLocation Module;
		public string OldName;
		public string NewName;
		/// <summary>メインモジュール(プロジェクトと同じ名前か、IMPLEMENT_PRIMARY_GAME_MODULE がある)。</summary>
		public bool IsPrimary;
		/// <summary>名前を変えたあとのモジュールのフォルダ。フォルダ名がモジュール名と違うときは null(フォルダは変えない)。</summary>
		public string NewDir;
		/// <summary>名前を変えるファイル(変える前のフルパス、新しいファイル名)。</summary>
		public readonly List<KeyValuePair<string, string>> FileRenames = new List<KeyValuePair<string, string>>();
		public readonly List<TextEdit> Edits = new List<TextEdit>();
		/// <summary>確認の画面に出す注意。</summary>
		public readonly List<string> Warnings = new List<string>();
		public string RedirectLine;

		/// <summary>確認の画面に出す一覧。パスはプロジェクトからの相対(変える前)。</summary>
		public List<string> Describe()
		{
			var lines = new List<string>();
			if (NewDir != null)
			{
				lines.Add($"フォルダ: {Relative(Module.Dir)} → {Path.GetFileName(NewDir)}");
			}
			foreach (var rename in FileRenames)
			{
				lines.Add($"名前: {Relative(rename.Key)} → {rename.Value}");
			}
			foreach (var edit in Edits)
			{
				var verb = edit.File.Stamp == null ? "作成" : "書き換え";
				lines.Add($"{verb}: {Relative(edit.File.Path)}({string.Join("、", edit.Notes)})");
			}
			return lines;
		}

		public string Relative(string path)
		{
			var root = ProjectDir.TrimEnd('\\');
			return path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase) ? path.Substring(root.Length + 1) : path;
		}
	}

	/// <summary>
	/// モジュール名の変更。フォルダ、Build.cs、モジュールの本体のファイル(Old.h/Old.cpp)の名前と、
	/// API マクロ、IMPLEMENT_*MODULE、FOldModule、#include "Old.h"、.uproject/.uplugin、Target.cs、
	/// ほかの Build.cs の依存、Config の /Script/Old を書き換え、DefaultEngine.ini に CoreRedirects を足す。
	/// Binaries/Intermediate の削除と VS プロジェクトの更新は行わない(案内だけ)。
	/// </summary>
	static class ModuleRename
	{
		static readonly string[] SourceExtensions = { ".h", ".hpp", ".cpp", ".inl" };

		public static string CheckName(string name)
		{
			var valid = !string.IsNullOrEmpty(name)
				&& (char.IsLetter(name[0]) && name[0] < 128 || name[0] == '_')
				&& name.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '_'));
			return valid ? null : "モジュール名は英字か _ で始まり、英数字と _ だけにしてください。";
		}

		/// <summary>行うことをまとめる。ファイルはまだ変えない。名前が使えなければ例外。</summary>
		public static ModuleRenamePlan Plan(string projectDir, string projectFile, ModuleLocation module, string newName)
		{
			// パスの書き方をそろえる(同じファイルを別のパスとして二重に書き換えないように)。
			projectDir = Path.GetFullPath(projectDir).TrimEnd('\\');
			module = new ModuleLocation
			{
				Name = module.Name,
				Dir = Path.GetFullPath(module.Dir).TrimEnd('\\'),
				BuildCs = Path.GetFullPath(module.BuildCs),
			};
			var oldName = module.Name;
			var error = CheckName(newName);
			if (error != null)
			{
				throw new ArgumentException(error);
			}
			if (newName == oldName)
			{
				throw new ArgumentException("今と同じ名前です。");
			}
			if (string.Equals(newName, oldName, StringComparison.OrdinalIgnoreCase))
			{
				throw new ArgumentException("大文字と小文字だけの変更はできません。");
			}
			if (ModuleSearch.FindBelow(projectDir).Any(other => string.Equals(other.Name, newName, StringComparison.OrdinalIgnoreCase)))
			{
				throw new ArgumentException($"{newName} というモジュールはすでにあります。");
			}

			var plan = new ModuleRenamePlan
			{
				ProjectDir = projectDir,
				ProjectName = Path.GetFileNameWithoutExtension(projectFile),
				Module = module,
				OldName = oldName,
				NewName = newName,
			};
			var edits = new Dictionary<string, TextEdit>(StringComparer.OrdinalIgnoreCase);

			// フォルダ。フォルダ名がモジュール名と同じときだけ変える。
			if (string.Equals(Path.GetFileName(module.Dir), oldName, StringComparison.OrdinalIgnoreCase))
			{
				plan.NewDir = Path.Combine(Path.GetDirectoryName(module.Dir), newName);
				ProjectFiles.EnsureAbsent(plan.NewDir);
			}
			else
			{
				plan.Warnings.Add($"フォルダの名前({Path.GetFileName(module.Dir)})がモジュール名と違うので、フォルダの名前は変えません。");
			}

			// Build.cs と、モジュールの本体のファイル(Old.h/Old.cpp)の名前。
			plan.FileRenames.Add(new KeyValuePair<string, string>(module.BuildCs, newName + ".Build.cs"));
			var moduleSources = ProjectFiles.EnumerateFiles(module.Dir, SourceExtensions).ToList();
			var mainHeaderRenamed = false;
			foreach (var path in moduleSources)
			{
				var extension = Path.GetExtension(path);
				if (!string.Equals(Path.GetFileNameWithoutExtension(path), oldName, StringComparison.OrdinalIgnoreCase)
					|| !(ProjectFiles.IsExtension(extension, ".h") || ProjectFiles.IsExtension(extension, ".cpp")))
				{
					continue;
				}
				plan.FileRenames.Add(new KeyValuePair<string, string>(path, newName + extension));
				if (ProjectFiles.IsExtension(extension, ".h"))
				{
					mainHeaderRenamed = true;
				}
			}
			foreach (var rename in plan.FileRenames)
			{
				ProjectFiles.EnsureAbsent(Path.Combine(Path.GetDirectoryName(rename.Key), rename.Value));
			}

			var oldWord = Regex.Escape(oldName);
			var oldApi = Regex.Escape(oldName.ToUpperInvariant() + "_API");

			// 自分の Build.cs: クラス名とコンストラクタ。
			TextEdits.Edit(edits, module.BuildCs, new Regex($@"\b{oldWord}\b"), newName, "モジュール名");

			// モジュールの中のソース。
			var implement = new Regex($@"(IMPLEMENT_(?:PRIMARY_GAME_|GAME_)?MODULE\s*\(\s*[A-Za-z_][A-Za-z0-9_:]*\s*,\s*){oldWord}\b");
			var primary = new Regex(@"IMPLEMENT_PRIMARY_GAME_MODULE\s*\(");
			foreach (var path in moduleSources)
			{
				TextEdits.Edit(edits, path, new Regex($@"\b{oldApi}\b"), newName.ToUpperInvariant() + "_API", oldName.ToUpperInvariant() + "_API");
				TextEdits.Edit(edits, path, implement, "${1}" + newName, "IMPLEMENT_MODULE");
				var edit = TextEdits.Edit(edits, path, new Regex($@"\bF{oldWord}Module\b"), "F" + newName + "Module", $"F{oldName}Module");
				if (primary.IsMatch(edit.NewText))
				{
					plan.IsPrimary = true;
				}
			}
			if (string.Equals(oldName, plan.ProjectName, StringComparison.OrdinalIgnoreCase))
			{
				plan.IsPrimary = true;
			}

			// プロジェクトのソースとプラグイン。#include "Old.h"、Target.cs、ほかの Build.cs の依存。
			var include = new Regex($@"(#\s*include\s*[""<](?:[^"">\r\n]*/)?){oldWord}\.h(?=["">])");
			var literal = new Regex($"\"{oldWord}\"");
			var roots = new[] { Path.Combine(projectDir, "Source"), Path.Combine(projectDir, "Plugins") };
			var pluginDirs = new List<string>();
			foreach (var root in roots)
			{
				foreach (var path in ProjectFiles.EnumerateFiles(root, SourceExtensions.Concat(new[] { ".cs", ".uplugin" }).ToArray()))
				{
					var name = Path.GetFileName(path);
					if (name.EndsWith(".uplugin", StringComparison.OrdinalIgnoreCase))
					{
						pluginDirs.Add(Path.GetDirectoryName(path));
						continue;
					}
					if (name.EndsWith(".Build.cs", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".Target.cs", StringComparison.OrdinalIgnoreCase))
					{
						if (!string.Equals(path, module.BuildCs, StringComparison.OrdinalIgnoreCase))
						{
							TextEdits.Edit(edits, path, literal, $"\"{newName}\"", $"\"{oldName}\"");
						}
						continue;
					}
					if (mainHeaderRenamed && !name.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
					{
						TextEdits.Edit(edits, path, include, "${1}" + newName + ".h", $"#include \"{oldName}.h\"");
					}
				}
			}

			// .uproject か、プラグインのモジュールなら .uplugin の Modules。
			var descriptor = FindPluginDescriptor(projectDir, module.Dir) ?? projectFile;
			var descriptorEdit = TextEdits.EditJsonArray(edits, descriptor, "Modules", literal, $"\"{newName}\"", $"Modules の \"{oldName}\"");
			if (descriptorEdit == null)
			{
				plan.Warnings.Add($"{Path.GetFileName(descriptor)} の Modules に {oldName} が見つかりません。");
			}

			// Config の /Script/Old。すでにある OldName="/Script/..." (リダイレクトの元の名前)は変えない。
			var script = new Regex($@"(?<!OldName="")/Script/{oldWord}\b");
			var configDirs = new List<string> { Path.Combine(projectDir, "Config") };
			configDirs.AddRange(pluginDirs.Select(dir => Path.Combine(dir, "Config")));
			foreach (var dir in configDirs)
			{
				foreach (var path in ProjectFiles.EnumerateFiles(dir, new[] { ".ini" }))
				{
					TextEdits.Edit(edits, path, script, "/Script/" + newName, $"/Script/{oldName}");
				}
			}

			// CoreRedirects。BP やアセットが参照している C++クラスを新しい名前で見つけられるように。
			plan.RedirectLine = $"+PackageRedirects=(OldName=\"/Script/{oldName}\",NewName=\"/Script/{newName}\")";
			var engineIni = Path.Combine(projectDir, "Config", "DefaultEngine.ini");
			TextEdit engineEdit;
			if (File.Exists(engineIni))
			{
				engineEdit = TextEdits.GetEdit(edits, engineIni);
			}
			else
			{
				var file = TextFile.CreateNew(engineIni);
				engineEdit = new TextEdit { File = file, NewText = file.Text };
				edits[engineIni] = engineEdit;
			}
			if (engineEdit.NewText.IndexOf(plan.RedirectLine, StringComparison.OrdinalIgnoreCase) < 0)
			{
				engineEdit.NewText = TextEdits.AddRedirect(engineEdit.NewText, plan.RedirectLine);
				engineEdit.Notes.Add("[CoreRedirects] に PackageRedirects を追加");
			}

			if (plan.IsPrimary)
			{
				plan.Warnings.Insert(0, "プロジェクトのメインモジュールです。.uproject の名前(プロジェクト名)は変わりません。BP やアセットからの参照は CoreRedirects で保たれます。IMPLEMENT_PRIMARY_GAME_MODULE の3つ目の引数(ゲームの名前)は変えません。");
			}

			plan.Edits.AddRange(edits.Values.Where(edit => edit.Notes.Count > 0).OrderBy(edit => edit.File.Path, StringComparer.OrdinalIgnoreCase));
			return plan;
		}

		/// <summary>
		/// 行う。先にフォルダとファイルの名前を変え(開いているなどで失敗しやすいので、ここで止まれば何も変わらない)、
		/// そのあとテキストを書き換える。行ったことを log に足す。途中で失敗したら例外。
		/// </summary>
		public static void Apply(ModuleRenamePlan plan, List<string> log)
		{
			// 確認のあとでファイルが変わっていないか、書き込めるか。
			foreach (var edit in plan.Edits)
			{
				var file = edit.File;
				if (file.Stamp == null)
				{
					ProjectFiles.EnsureAbsent(file.Path);
					continue;
				}
				if (!File.Exists(file.Path) || File.GetLastWriteTimeUtc(file.Path) != file.Stamp.Value)
				{
					throw new IOException($"確認のあとで {plan.Relative(file.Path)} が変わりました。もう一度やり直してください。");
				}
				try
				{
					using (new FileStream(file.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
					{
					}
				}
				catch (Exception error)
				{
					throw new IOException($"{plan.Relative(file.Path)} に書き込めません。Unreal Editor や Visual Studio を閉じてください: {error.Message}", error);
				}
			}

			if (plan.NewDir != null)
			{
				try
				{
					Directory.Move(plan.Module.Dir, plan.NewDir);
				}
				catch (Exception error)
				{
					throw new IOException($"フォルダの名前を変えられません。Unreal Editor や Visual Studio を閉じてください: {error.Message}", error);
				}
				log.Add($"フォルダ: {plan.Relative(plan.Module.Dir)} → {plan.Relative(plan.NewDir)}");
			}
			foreach (var rename in plan.FileRenames)
			{
				var source = MapDir(plan, rename.Key);
				var target = Path.Combine(Path.GetDirectoryName(source), rename.Value);
				File.Move(source, target);
				log.Add($"名前: {plan.Relative(source)} → {rename.Value}");
			}
			foreach (var edit in plan.Edits)
			{
				var path = MapPath(plan, edit.File.Path);
				if (edit.File.Stamp == null)
				{
					Directory.CreateDirectory(Path.GetDirectoryName(path));
				}
				File.WriteAllBytes(path, edit.File.ToBytes(edit.NewText));
				log.Add($"{(edit.File.Stamp == null ? "作成" : "書き換え")}: {plan.Relative(path)}({string.Join("、", edit.Notes)})");
			}
		}

		/// <summary>変える前のパスを、フォルダとファイルの名前を変えたあとのパスにする。</summary>
		static string MapPath(ModuleRenamePlan plan, string path)
		{
			foreach (var rename in plan.FileRenames)
			{
				if (string.Equals(rename.Key, path, StringComparison.OrdinalIgnoreCase))
				{
					path = Path.Combine(Path.GetDirectoryName(path), rename.Value);
					break;
				}
			}
			return MapDir(plan, path);
		}

		static string MapDir(ModuleRenamePlan plan, string path)
		{
			if (plan.NewDir == null)
			{
				return path;
			}
			var oldDir = plan.Module.Dir.TrimEnd('\\');
			return path.StartsWith(oldDir + "\\", StringComparison.OrdinalIgnoreCase) ? plan.NewDir + path.Substring(oldDir.Length) : path;
		}

		/* ファイルを探す */

		/// <summary>moduleDir からプロジェクトのフォルダまで上へたどり、*.uplugin があればそのパス。</summary>
		static string FindPluginDescriptor(string projectDir, string moduleDir)
		{
			var root = projectDir.TrimEnd('\\');
			var dir = Path.GetDirectoryName(moduleDir);
			while (dir != null && dir.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
			{
				try
				{
					var descriptor = Directory.EnumerateFiles(dir, "*.uplugin").FirstOrDefault();
					if (descriptor != null)
					{
						return descriptor;
					}
				}
				catch (Exception)
				{
				}
				dir = Path.GetDirectoryName(dir);
			}
			return null;
		}
	}
}
