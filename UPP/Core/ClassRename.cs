using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace UPP.Core
{
	/// <summary>クラス名変更の対象(ヘッダーで宣言している型1つ)。</summary>
	sealed class ClassRenameTarget
	{
		/// <summary>型を宣言しているヘッダー(フルパス)。</summary>
		public string Header;
		/// <summary>ヘッダーが入っているモジュール。</summary>
		public ModuleLocation Module;
		public DeclaredType Type;
	}

	/// <summary>クラス名の変更で行うこと。Plan で作り、確認のあと Apply で行う。</summary>
	sealed class ClassRenamePlan
	{
		public string ProjectDir;
		public ClassRenameTarget Target;
		public string OldName;
		public string NewName;
		/// <summary>プラグインの中のクラス(Source と Plugins の両方を書き換える)。</summary>
		public bool InPlugin;
		/// <summary>名前を変えるファイル(変える前のフルパス、新しいファイル名)。</summary>
		public readonly List<KeyValuePair<string, string>> FileRenames = new List<KeyValuePair<string, string>>();
		public readonly List<TextEdit> Edits = new List<TextEdit>();
		/// <summary>確認の画面に出す注意。</summary>
		public readonly List<string> Warnings = new List<string>();

		/// <summary>確認の画面に出す一覧。パスはプロジェクトからの相対(変える前)。</summary>
		public List<string> Describe()
		{
			var lines = new List<string>();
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

		/// <summary>変える前のパスを、ファイルの名前を変えたあとのパスにする。</summary>
		public string MapPath(string path)
		{
			foreach (var rename in FileRenames)
			{
				if (string.Equals(rename.Key, path, StringComparison.OrdinalIgnoreCase))
				{
					return Path.Combine(Path.GetDirectoryName(path), rename.Value);
				}
			}
			return path;
		}
	}

	/// <summary>
	/// クラス名の変更(UCLASS、UINTERFACE、USTRUCT、UENUM)。
	/// ソースの単語の名前、ファイル名(接頭辞を除いた名前と同じときだけ)、#include、.generated.h、Config の /Script/Module.Name を書き換え、
	/// DefaultEngine.ini に CoreRedirects を足す。書き換える範囲は、Source のクラスなら Source だけ、プラグインのクラスなら Source と Plugins。
	/// </summary>
	static class ClassRename
	{
		static readonly string[] SourceExtensions = { ".h", ".hpp", ".cpp", ".inl" };
		static readonly Regex IncludePattern = new Regex(@"^([ \t]*#[ \t]*include[ \t]*"")([^""\r\n]+)("")", RegexOptions.Multiline);
		static readonly Regex IncludeLinePattern = new Regex(@"^[ \t]*#[ \t]*include\b[^\r\n]*", RegexOptions.Multiline);

		/// <summary>
		/// 一覧で右クリックしたファイル(.h か .cpp)から、名前を変えられる型を探す。.cpp なら相方の .h を見る。
		/// プロジェクトの Source か Plugins の中のモジュールにあるときだけ。なければ空。
		/// </summary>
		public static List<ClassRenameTarget> FindTargets(string path, string projectDir)
		{
			var result = new List<ClassRenameTarget>();
			try
			{
				projectDir = Path.GetFullPath(projectDir).TrimEnd('\\');
				path = Path.GetFullPath(path);
				var extension = Path.GetExtension(path);
				var isHeader = string.Equals(extension, ".h", StringComparison.OrdinalIgnoreCase);
				if (!isHeader && !string.Equals(extension, ".cpp", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
				{
					return result;
				}
				if (!FileOperations.IsSameOrInside(path, Path.Combine(projectDir, "Source"))
					&& !FileOperations.IsSameOrInside(path, Path.Combine(projectDir, "Plugins")))
				{
					return result;
				}
				var module = ModuleSearch.FindContaining(Path.GetDirectoryName(path), projectDir);
				if (module == null)
				{
					return result;
				}
				module = Normalize(module);
				var header = isHeader ? path : SourceMove.FindPartner(path, module, new HashSet<string>(StringComparer.OrdinalIgnoreCase), out _);
				if (header == null)
				{
					return result;
				}
				header = Path.GetFullPath(header);
				foreach (var type in SourceMove.FindDeclaredTypes(TextFile.Load(header).Text))
				{
					if (!result.Any(item => item.Type.Name == type.Name))
					{
						result.Add(new ClassRenameTarget { Header = header, Module = module, Type = type });
					}
				}
			}
			catch (Exception)
			{
				result.Clear();
			}
			return result;
		}

		/// <summary>名前の先頭で変えてはいけない文字(接頭辞)。なければ null。</summary>
		static char? Prefix(DeclaredType type)
		{
			var name = type.Name;
			if (type.Macro == "UENUM")
			{
				return name.Length > 1 && name[0] == 'E' && char.IsUpper(name[1]) ? 'E' : (char?)null;
			}
			return name[0];
		}

		static string CheckName(string name)
		{
			var valid = !string.IsNullOrEmpty(name)
				&& (char.IsLetter(name[0]) && name[0] < 128 || name[0] == '_')
				&& name.All(c => c < 128 && (char.IsLetterOrDigit(c) || c == '_'));
			return valid ? null : "クラス名は英字か _ で始まり、英数字と _ だけにしてください。";
		}

		/// <summary>行うことをまとめる。ファイルはまだ変えない。名前が使えなければ例外(理由を出して止める)。</summary>
		public static ClassRenamePlan Plan(string projectDir, ClassRenameTarget target, string newName)
		{
			projectDir = Path.GetFullPath(projectDir).TrimEnd('\\');
			var type = target.Type;
			var oldName = type.Name;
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
			var prefix = Prefix(type);
			if (prefix != null && (newName[0] != prefix.Value || newName.Length < 2))
			{
				throw new ArgumentException($"接頭辞は変えられません。{prefix.Value} で始まる名前にしてください。");
			}
			var newType = new DeclaredType { Macro = type.Macro, Name = newName };

			// 変える単語。UINTERFACE は UFoo と IFoo の組。
			var words = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>(oldName, newName) };
			if (type.Macro == "UINTERFACE")
			{
				words.Add(new KeyValuePair<string, string>("I" + oldName.Substring(1), "I" + newName.Substring(1)));
			}

			var sourceRoot = Path.Combine(projectDir, "Source");
			var pluginsRoot = Path.Combine(projectDir, "Plugins");
			var plan = new ClassRenamePlan
			{
				ProjectDir = projectDir,
				Target = target,
				OldName = oldName,
				NewName = newName,
				InPlugin = FileOperations.IsSameOrInside(target.Header, pluginsRoot),
			};
			var edits = new Dictionary<string, TextEdit>(StringComparer.OrdinalIgnoreCase);

			// Source と Plugins のソースを読む。新しい名前がすでに使われていたら止める(書き換える範囲にかかわらず両方を見る)。
			var allFiles = ProjectFiles.EnumerateFiles(sourceRoot, SourceExtensions)
				.Concat(ProjectFiles.EnumerateFiles(pluginsRoot, SourceExtensions))
				.ToList();
			var newWords = new Regex(@"\b(?:" + string.Join("|", words.Select(word => Regex.Escape(word.Value))) + @")\b");
			var used = new List<string>();
			foreach (var path in allFiles)
			{
				var edit = TextEdits.GetEdit(edits, path);
				if (newWords.IsMatch(edit.NewText))
				{
					used.Add(plan.Relative(path));
				}
			}
			if (used.Count > 0)
			{
				var shown = string.Join("、", used.Take(5)) + (used.Count > 5 ? $" ほか {used.Count - 5} 件" : "");
				throw new ArgumentException($"{string.Join("、", words.Select(word => word.Value))} はすでに使われているので変更できません: {shown}");
			}
			var scopeFiles = allFiles.Where(path => plan.InPlugin || FileOperations.IsSameOrInside(path, sourceRoot)).ToList();

			// ファイル名。接頭辞を除いた名前(か、そのままの名前)がファイル名と同じときだけ、.h と相方の .cpp を変える。
			var header = target.Header;
			var stem = Path.GetFileNameWithoutExtension(header);
			string newStem = null;
			if (string.Equals(stem, oldName, StringComparison.OrdinalIgnoreCase))
			{
				newStem = newName;
			}
			else if (prefix != null && string.Equals(stem, oldName.Substring(1), StringComparison.OrdinalIgnoreCase))
			{
				newStem = newName.Substring(1);
			}
			if (newStem != null)
			{
				plan.FileRenames.Add(new KeyValuePair<string, string>(header, newStem + Path.GetExtension(header)));
				var partner = SourceMove.FindPartner(header, target.Module, new HashSet<string>(StringComparer.OrdinalIgnoreCase), out _);
				if (partner != null && string.Equals(Path.GetFileNameWithoutExtension(partner), stem, StringComparison.OrdinalIgnoreCase))
				{
					plan.FileRenames.Add(new KeyValuePair<string, string>(Path.GetFullPath(partner), newStem + Path.GetExtension(partner)));
				}
				foreach (var rename in plan.FileRenames)
				{
					ProjectFiles.EnsureAbsent(Path.Combine(Path.GetDirectoryName(rename.Key), rename.Value));
				}
			}
			else
			{
				plan.Warnings.Add($"ファイル名({Path.GetFileName(header)})がクラス名と違うので、ファイル名は変えません。");
			}

			// ソースの単語の名前。#include の行は下で別に直す。
			foreach (var path in scopeFiles)
			{
				foreach (var word in words)
				{
					ReplaceWords(edits[path], word.Key, word.Value);
				}
			}

			// ファイル名を変えるなら、.generated.h と、変えるファイルを指している #include。
			if (newStem != null)
			{
				var generated = new Regex(@"(#[ \t]*include[ \t]*"")" + Regex.Escape(stem) + @"(\.generated\.h"")", RegexOptions.IgnoreCase);
				Replace(TextEdits.GetEdit(edits, header), generated, "${1}" + newStem + "${2}", stem + ".generated.h");
				FixIncludes(plan, edits, scopeFiles);
			}

			// CoreRedirects。BP やアセットが参照している型を新しい名前で見つけられるように。
			var oldPath = $"/Script/{target.Module.Name}.{type.RedirectName}";
			var newPath = $"/Script/{target.Module.Name}.{newType.RedirectName}";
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
			var redirectNotes = new List<string>();
			engineEdit.NewText = SourceMove.UpdateRedirect(engineEdit.NewText, type.RedirectKind, oldPath, newPath, redirectNotes);
			engineEdit.Notes.AddRange(redirectNotes.Select(note => "CoreRedirects " + note));

			// Config の /Script/Module.Name。すでにある OldName="..."(リダイレクトの元の名前)は変えない。
			var configDirs = new List<string> { Path.Combine(projectDir, "Config") };
			if (plan.InPlugin)
			{
				configDirs.AddRange(ProjectFiles.EnumerateFiles(pluginsRoot, new[] { ".uplugin" }).Select(path => Path.Combine(Path.GetDirectoryName(path), "Config")));
			}
			var script = new Regex(@"(?<!OldName="")" + Regex.Escape(oldPath) + @"\b");
			foreach (var dir in configDirs)
			{
				foreach (var path in ProjectFiles.EnumerateFiles(dir, new[] { ".ini" }))
				{
					Replace(TextEdits.GetEdit(edits, path), script, newPath, oldPath);
				}
			}

			if (plan.InPlugin)
			{
				plan.Warnings.Insert(0, "プラグインの中のクラスです。プロジェクトの Source と、Plugins のすべてのプラグインを書き換えます。");
			}
			plan.Warnings.Add($"名前の一部に {oldName} を含む別の名前や、ログのカテゴリなどは変えません。BP やアセットからの参照は CoreRedirects で保たれます。");

			plan.Edits.AddRange(edits.Values.Where(edit => edit.Notes.Count > 0).OrderBy(edit => edit.File.Path, StringComparer.OrdinalIgnoreCase));
			return plan;
		}

		/// <summary>単語の oldWord を newWord に。#include の行の中は変えない。</summary>
		static void ReplaceWords(TextEdit edit, string oldWord, string newWord)
		{
			var text = edit.NewText;
			if (text.IndexOf(oldWord, StringComparison.Ordinal) < 0)
			{
				return;
			}
			var includeLines = IncludeLinePattern.Matches(text).Cast<Match>().ToList();
			var count = 0;
			var result = new Regex(@"\b" + Regex.Escape(oldWord) + @"\b").Replace(text, match =>
			{
				if (includeLines.Any(line => match.Index >= line.Index && match.Index < line.Index + line.Length))
				{
					return match.Value;
				}
				count++;
				return newWord;
			});
			if (count > 0)
			{
				edit.NewText = result;
				edit.Notes.Add(count == 1 ? oldWord : $"{oldWord} ×{count}");
			}
		}

		static void Replace(TextEdit edit, Regex regex, string replacement, string label)
		{
			var count = 0;
			var result = regex.Replace(edit.NewText, match =>
			{
				count++;
				return match.Result(replacement);
			});
			if (count > 0)
			{
				edit.NewText = result;
				edit.Notes.Add(count == 1 ? label : $"{label} ×{count}");
			}
		}

		/// <summary>名前を変えるファイルを指している #include "..." の、ファイル名の所を新しい名前にする(実際にそのファイルに解決されるものだけ)。</summary>
		static void FixIncludes(ClassRenamePlan plan, Dictionary<string, TextEdit> edits, List<string> files)
		{
			var renames = plan.FileRenames.ToDictionary(item => Path.GetFullPath(item.Key).TrimEnd('\\'), item => item.Value, StringComparer.OrdinalIgnoreCase);
			var names = new HashSet<string>(renames.Keys.Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
			var resolver = new IncludeFix.Resolver(plan.ProjectDir);
			foreach (var path in files)
			{
				var edit = edits[path];
				if (!names.Any(name => edit.NewText.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0))
				{
					continue;
				}
				var dir = Path.GetDirectoryName(path);
				var file = path.TrimEnd('\\');
				var count = 0;
				var result = IncludePattern.Replace(edit.NewText, match =>
				{
					var include = match.Groups[2].Value;
					var cut = include.LastIndexOfAny(new[] { '/', '\\' });
					var name = include.Substring(cut + 1);
					if (!names.Contains(name))
					{
						return match.Value;
					}
					var resolved = resolver.Resolve(include, dir, file, File.Exists, out _);
					if (resolved == null || !renames.TryGetValue(resolved, out var newFileName))
					{
						return match.Value;
					}
					count++;
					return match.Groups[1].Value + include.Substring(0, cut + 1) + newFileName + match.Groups[3].Value;
				});
				if (count > 0)
				{
					edit.NewText = result;
					edit.Notes.Add(count == 1 ? "#include" : $"#include ×{count}");
				}
			}
		}

		/// <summary>
		/// 行う。先にファイルの名前を変え(開いているなどで失敗しやすいので、ここで止まれば何も変わらない)、
		/// そのあとテキストを書き換える。行ったことを log に足す。途中で失敗したら例外。
		/// </summary>
		public static void Apply(ClassRenamePlan plan, List<string> log)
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

			foreach (var rename in plan.FileRenames)
			{
				var target = Path.Combine(Path.GetDirectoryName(rename.Key), rename.Value);
				try
				{
					File.Move(rename.Key, target);
				}
				catch (Exception error)
				{
					throw new IOException($"{plan.Relative(rename.Key)} の名前を変えられません。Unreal Editor や Visual Studio を閉じてください: {error.Message}", error);
				}
				log.Add($"名前: {plan.Relative(rename.Key)} → {rename.Value}");
			}
			foreach (var edit in plan.Edits)
			{
				var path = plan.MapPath(edit.File.Path);
				if (edit.File.Stamp == null)
				{
					Directory.CreateDirectory(Path.GetDirectoryName(path));
				}
				File.WriteAllBytes(path, edit.File.ToBytes(edit.NewText));
				log.Add($"{(edit.File.Stamp == null ? "作成" : "書き換え")}: {plan.Relative(path)}({string.Join("、", edit.Notes)})");
			}
		}

		static ModuleLocation Normalize(ModuleLocation module)
		{
			return new ModuleLocation
			{
				Name = module.Name,
				Dir = Path.GetFullPath(module.Dir).TrimEnd('\\'),
				BuildCs = Path.GetFullPath(module.BuildCs),
			};
		}
	}
}
