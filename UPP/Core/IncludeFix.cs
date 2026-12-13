using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace UPP.Core
{
	/// <summary>
	/// 同じモジュールの中でソース(.h など)を移したときの #include の修正。
	/// 移動前に Plan で移すものを覚え、移動後に Apply で Source と Plugins の #include "..." を直す。
	/// 移したファイルを指していた #include と、移したファイルの中の #include(自分の場所からの相対で書いたもの)が対象。
	/// 移動後もそのまま同じファイルを指す #include は変えない。
	/// </summary>
	sealed class IncludeFixPlan
	{
		/// <summary>移すソースファイル(移動前のフルパス → 移動後のフルパス)。フォルダは中のファイルに展開する。</summary>
		public readonly Dictionary<string, string> Moves = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		public string ProjectDir;
	}

	/// <summary>
	/// 消すソースを指している #include の行(ファイルを消すときに一緒に消す)。
	/// 消したあとは解決できないので、消す前に PlanRemove で見つけておき、消したあとに ApplyRemove で行を消す。
	/// </summary>
	sealed class IncludeRemovePlan
	{
		public string ProjectDir;
		/// <summary>#include を書いたファイル → その中の消す #include(書いたままの文字列 → 指しているファイル)。</summary>
		public readonly Dictionary<string, Dictionary<string, string>> Files = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

		/// <summary>確認の画面に出す一覧。「ファイル: #include "..."」。</summary>
		public List<string> Describe()
		{
			return Files.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
				.SelectMany(item => item.Value.Keys.Select(include => $"{IncludeFix.RelativeTo(ProjectDir, item.Key)}: #include \"{include}\""))
				.ToList();
		}
	}

	static class IncludeFix
	{
		static readonly Regex IncludeLinePattern = new Regex(@"^[ \t]*#[ \t]*include[ \t]*""([^""\r\n]+)""[^\r\n]*(\r\n|\n|\r)?", RegexOptions.Multiline);

		static readonly string[] SourceExts = { ".h", ".hpp", ".inl", ".cpp" };
		static readonly Regex IncludePattern = new Regex(@"^([ \t]*#[ \t]*include[ \t]*)""([^""\r\n]+)""", RegexOptions.Multiline);
		static readonly Regex IncludePathPattern = new Regex(
			@"\b(Public|Private)IncludePaths\s*\.\s*Add\s*\(\s*(?:ModuleDirectory|Path\s*\.\s*Combine\s*\(\s*ModuleDirectory\s*((?:,\s*""[^""]*""\s*)*)\))\s*\)");
		static readonly Regex QuotedPattern = new Regex(@"""([^""]*)""");

		/// <summary>
		/// paths を destination(フォルダのフルパス)へ移すとき、同じモジュールの中で動くソースを覚える。
		/// 該当するものがなければ null。
		/// </summary>
		public static IncludeFixPlan Plan(IList<string> paths, string destination, string projectDir)
		{
			var dstModule = ModuleSearch.FindContaining(destination, projectDir);
			if (dstModule == null)
			{
				return null;
			}
			var plan = new IncludeFixPlan { ProjectDir = projectDir };
			foreach (var path in paths)
			{
				var dir = Path.GetDirectoryName(path);
				if (FileOperations.SameDir(dir, destination))
				{
					continue;
				}
				var srcModule = ModuleSearch.FindContaining(dir, projectDir);
				if (srcModule == null || !FileOperations.SameDir(srcModule.Dir, dstModule.Dir))
				{
					continue;
				}
				var name = Path.GetFileName(path.TrimEnd('\\'));
				if (Directory.Exists(path))
				{
					// モジュールのフォルダそのものは扱わない。
					if (FileOperations.SameDir(path, srcModule.Dir))
					{
						continue;
					}
					var files = new List<string>();
					FindSourceFiles(path, files);
					var root = Path.Combine(destination, name);
					foreach (var file in files)
					{
						plan.Moves[Normalize(file)] = Normalize(Path.Combine(root, file.Substring(path.TrimEnd('\\').Length + 1)));
					}
				}
				else if (IsSourceFile(path) && File.Exists(path))
				{
					plan.Moves[Normalize(path)] = Normalize(Path.Combine(destination, name));
				}
			}
			return plan.Moves.Count > 0 ? plan : null;
		}

		/// <summary>
		/// path(ファイルかフォルダのフルパス)の名前を newName に変えるとき、動くソースを覚える。
		/// モジュールの中のものだけ(モジュールのフォルダそのものは扱わない)。該当するものがなければ null。
		/// </summary>
		public static IncludeFixPlan PlanRename(string path, string newName, string projectDir)
		{
			path = Normalize(path);
			var dir = Path.GetDirectoryName(path);
			var module = ModuleSearch.FindContaining(dir, projectDir);
			if (module == null)
			{
				return null;
			}
			var plan = new IncludeFixPlan { ProjectDir = projectDir };
			var target = Path.Combine(dir, newName);
			if (Directory.Exists(path))
			{
				if (FileOperations.SameDir(path, module.Dir))
				{
					return null;
				}
				var files = new List<string>();
				FindSourceFiles(path, files);
				foreach (var file in files)
				{
					plan.Moves[Normalize(file)] = Normalize(Path.Combine(target, file.Substring(path.Length + 1)));
				}
			}
			else if (IsSourceFile(path) && File.Exists(path))
			{
				plan.Moves[path] = Normalize(target);
			}
			return plan.Moves.Count > 0 ? plan : null;
		}

		/// <summary>移動後に #include を直す。直したこと(と直せなかったこと)を返す。warnings には直せなかったものを入れる。</summary>
		public static List<string> Apply(IncludeFixPlan plan, List<string> warnings)
		{
			var notes = new List<string>();
			// 実際に移動できたものだけ(取り消し、上書きを飛ばしたものは除く)。
			var moved = plan.Moves.Where(item => !File.Exists(item.Key) && File.Exists(item.Value))
				.ToDictionary(item => item.Key, item => item.Value, StringComparer.OrdinalIgnoreCase);
			if (moved.Count == 0)
			{
				return notes;
			}
			var movedBack = moved.ToDictionary(item => item.Value, item => item.Key, StringComparer.OrdinalIgnoreCase);
			var resolver = new Resolver(plan.ProjectDir);
			// 移動前のファイルのあり方。移した先は移動前にはなく、移した元は移動前にはあった。
			Func<string, bool> existsBefore = path => moved.ContainsKey(path) || (!movedBack.ContainsKey(path) && File.Exists(path));
			Func<string, bool> existsAfter = File.Exists;
			var movedNames = new HashSet<string>(moved.Keys.Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);

			foreach (var path in resolver.SourceFiles())
			{
				var wasMoved = movedBack.TryGetValue(path, out var oldPath);
				if (!wasMoved)
				{
					oldPath = path;
				}
				TextFile file;
				try
				{
					file = TextFile.Load(path);
				}
				catch (Exception error)
				{
					warnings.Add($"{Relative(plan.ProjectDir, path)}: 読めません: {error.Message}");
					continue;
				}
				// 移していないファイルは、移したファイルの名前を含む #include があるときだけ見る。
				if (!wasMoved && !movedNames.Any(name => file.Text.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0))
				{
					continue;
				}
				var oldDir = Path.GetDirectoryName(oldPath);
				var newDir = Path.GetDirectoryName(path);
				var fileNotes = new List<string>();
				var text = IncludePattern.Replace(file.Text, match =>
				{
					var include = match.Groups[2].Value;
					var before = resolver.Resolve(include, oldDir, path, existsBefore, out var usedRoot);
					if (before == null)
					{
						return match.Value;
					}
					// 移したファイルを指していたなら移動先へ。ほかのファイルを指していたなら、移したファイルに隠されていないかを見る。
					var target = moved.TryGetValue(before, out var movedTarget) ? movedTarget : before;
					// 移したファイルが関わる行(書いたファイルか指す先を移した)で、自分のフォルダからしか届かない書き方なら、
					// 届いていてもインクルードパスからの書き方("Game/AAA.h" など)に直す。
					var touched = wasMoved || moved.ContainsKey(before);
					var stillResolves = string.Equals(resolver.Resolve(include, newDir, path, existsAfter, out var afterRoot), target, StringComparison.OrdinalIgnoreCase);
					if (stillResolves && (!touched || afterRoot != null))
					{
						return match.Value;
					}
					var replacement = resolver.NewInclude(target, newDir, path, usedRoot, existsAfter);
					if (stillResolves && (replacement == null || string.Equals(replacement, include, StringComparison.Ordinal)))
					{
						return match.Value;
					}
					if (replacement == null)
					{
						warnings.Add($"{Relative(plan.ProjectDir, path)}: \"{include}\" を直せませんでした({Relative(plan.ProjectDir, target)})。");
						return match.Value;
					}
					fileNotes.Add($"\"{include}\" → \"{replacement}\"");
					return match.Groups[1].Value + "\"" + replacement + "\"";
				});
				// 名前を変えたヘッダーは、UHT の作るヘッダーの名前も変わるので #include "Old.generated.h" も直す。
				var oldStem = Path.GetFileNameWithoutExtension(oldPath);
				var newStem = Path.GetFileNameWithoutExtension(path);
				if (wasMoved && !string.Equals(oldStem, newStem, StringComparison.OrdinalIgnoreCase))
				{
					var generated = new Regex(@"^([ \t]*#[ \t]*include[ \t]*"")" + Regex.Escape(oldStem) + @"(\.generated\.h"")", RegexOptions.Multiline | RegexOptions.IgnoreCase);
					text = generated.Replace(text, match =>
					{
						fileNotes.Add($"\"{oldStem}.generated.h\" → \"{newStem}.generated.h\"");
						return match.Groups[1].Value + newStem + match.Groups[2].Value;
					});
				}
				if (fileNotes.Count == 0)
				{
					continue;
				}
				File.WriteAllBytes(path, file.ToBytes(text));
				notes.AddRange(fileNotes.Select(note => $"{Relative(plan.ProjectDir, path)}: {note}"));
			}
			return notes;
		}

		/// <summary>
		/// paths(フルパス。フォルダは中のソース全部)を消すとき、それを指している #include を Source と Plugins から探す。
		/// 消すファイルの中の #include は数えない。なければ null。
		/// </summary>
		public static IncludeRemovePlan PlanRemove(IList<string> paths, string projectDir)
		{
			var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var path in paths.Select(Normalize))
			{
				if (Directory.Exists(path))
				{
					var found = new List<string>();
					FindSourceFiles(path, found);
					targets.UnionWith(found.Select(Normalize));
				}
				else if (File.Exists(path) && IsSourceFile(path))
				{
					targets.Add(path);
				}
			}
			if (targets.Count == 0)
			{
				return null;
			}
			var deleted = paths.Select(Normalize).ToList();
			var names = new HashSet<string>(targets.Select(Path.GetFileName), StringComparer.OrdinalIgnoreCase);
			var plan = new IncludeRemovePlan { ProjectDir = projectDir };
			var resolver = new Resolver(projectDir);
			foreach (var path in resolver.SourceFiles())
			{
				// 消すファイル(消すフォルダの中のものも)は見ない。
				if (targets.Contains(path) || deleted.Any(item => FileOperations.IsSameOrInside(path, item)))
				{
					continue;
				}
				string text;
				try
				{
					text = TextFile.Load(path).Text;
				}
				catch (Exception)
				{
					continue;
				}
				if (!names.Any(name => text.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0))
				{
					continue;
				}
				var dir = Path.GetDirectoryName(path);
				foreach (Match match in IncludePattern.Matches(text))
				{
					var include = match.Groups[2].Value;
					var target = resolver.Resolve(include, dir, path, File.Exists, out _);
					if (target == null || !targets.Contains(Normalize(target)))
					{
						continue;
					}
					if (!plan.Files.TryGetValue(path, out var includes))
					{
						includes = new Dictionary<string, string>(StringComparer.Ordinal);
						plan.Files[path] = includes;
					}
					includes[include] = Normalize(target);
				}
			}
			return plan.Files.Count > 0 ? plan : null;
		}

		/// <summary>
		/// ファイルを消したあとに #include の行を消す。実際に消えたファイルを指していたものだけ(取り消したものは残す)。
		/// 行は改行ごと消す(行の後ろのコメントも)。消したことを返す。warnings には消せなかったものを入れる。
		/// </summary>
		public static List<string> ApplyRemove(IncludeRemovePlan plan, List<string> warnings)
		{
			var notes = new List<string>();
			foreach (var item in plan.Files.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
			{
				var path = item.Key;
				var includes = item.Value.Where(entry => !File.Exists(entry.Value)).Select(entry => entry.Key).ToList();
				if (includes.Count == 0 || !File.Exists(path))
				{
					continue;
				}
				var relative = RelativeTo(plan.ProjectDir, path);
				try
				{
					var file = TextFile.Load(path);
					var removed = new List<string>();
					var text = IncludeLinePattern.Replace(file.Text, match =>
					{
						var include = match.Groups[1].Value;
						if (!includes.Contains(include))
						{
							return match.Value;
						}
						removed.Add(include);
						return "";
					});
					if (removed.Count == 0)
					{
						continue;
					}
					File.WriteAllBytes(path, file.ToBytes(text));
					notes.AddRange(removed.Select(include => $"{relative}: #include \"{include}\" を消しました。"));
				}
				catch (Exception error)
				{
					warnings.Add($"{relative}: #include を消せませんでした: {error.Message}");
				}
			}
			return notes;
		}

		internal static string RelativeTo(string root, string path)
		{
			return Relative(root, path);
		}

		/// <summary>#include "..." の解決。自分のフォルダ、自分のモジュールのインクルードパス、ほかのモジュールの公開インクルードパスの順に探す。</summary>
		internal sealed class Resolver
		{
			readonly string projectDir;
			readonly List<ModuleLocation> modules = new List<ModuleLocation>();
			readonly Dictionary<string, ModuleRoots> roots = new Dictionary<string, ModuleRoots>(StringComparer.OrdinalIgnoreCase);

			public Resolver(string projectDir)
			{
				this.projectDir = projectDir;
				foreach (var dir in new[] { "Source", "Plugins" })
				{
					var full = Path.Combine(projectDir, dir);
					if (Directory.Exists(full))
					{
						modules.AddRange(ModuleSearch.FindBelow(full));
					}
				}
				foreach (var module in modules)
				{
					roots[module.Dir] = ReadRoots(module);
				}
			}

			public IEnumerable<string> SourceFiles()
			{
				var files = new List<string>();
				foreach (var dir in new[] { "Source", "Plugins" })
				{
					var full = Path.Combine(projectDir, dir);
					if (Directory.Exists(full))
					{
						FindSourceFiles(full, files);
					}
				}
				return files.Select(Normalize);
			}

			/// <summary>file(移動後の場所)が入っているモジュールから見た、探す順のインクルードパス。</summary>
			List<string> SearchRoots(string file)
			{
				var result = new List<string>();
				var own = modules.FirstOrDefault(module => FileOperations.IsSameOrInside(file, module.Dir));
				if (own != null)
				{
					result.AddRange(roots[own.Dir].Private);
					result.AddRange(roots[own.Dir].Public);
				}
				foreach (var module in modules)
				{
					if (module != own)
					{
						result.AddRange(roots[module.Dir].Public);
					}
				}
				return result;
			}

			/// <summary>include を dir(#include を書いたファイルのフォルダ)から解決したフルパス。見つからなければ null。usedRoot は見つけたインクルードパス(自分のフォルダなら null)。</summary>
			public string Resolve(string include, string dir, string file, Func<string, bool> exists, out string usedRoot)
			{
				usedRoot = null;
				var relative = include.Replace('/', '\\');
				var local = Combine(dir, relative);
				if (local != null && exists(local))
				{
					return local;
				}
				foreach (var root in SearchRoots(file))
				{
					var candidate = Combine(root, relative);
					if (candidate != null && exists(candidate))
					{
						usedRoot = root;
						return candidate;
					}
				}
				return null;
			}

			/// <summary>
			/// target を dir から指す新しい #include の文字列。前と同じインクルードパスから、ほかのインクルードパスから(短いものを先に)、
			/// インクルードパスから書けなければ、同じフォルダならファイル名だけ、最後に ../ を使った相対。
			/// 書いた文字列が target に解決されるものだけを使う。なければ null。
			/// </summary>
			public string NewInclude(string target, string dir, string file, string usedRoot, Func<string, bool> exists)
			{
				var candidates = new List<string>();
				var rooted = SearchRoots(file)
					.Where(root => FileOperations.IsSameOrInside(target, root) && !FileOperations.SameDir(target, root))
					.Select(root => new { Root = root, Text = target.Substring(root.TrimEnd('\\').Length + 1) })
					.ToList();
				candidates.AddRange(rooted.Where(item => usedRoot != null && FileOperations.SameDir(item.Root, usedRoot)).Select(item => item.Text));
				candidates.AddRange(rooted.Where(item => usedRoot == null || !FileOperations.SameDir(item.Root, usedRoot)).OrderBy(item => item.Text.Length).Select(item => item.Text));
				if (FileOperations.SameDir(Path.GetDirectoryName(target), dir))
				{
					candidates.Add(Path.GetFileName(target));
				}
				var up = UpRelative(dir, target);
				if (up != null)
				{
					candidates.Add(up);
				}
				foreach (var candidate in candidates)
				{
					var text = candidate.Replace('\\', '/');
					if (string.Equals(Resolve(text, dir, file, exists, out _), target, StringComparison.OrdinalIgnoreCase))
					{
						return text;
					}
				}
				return null;
			}

			ModuleRoots ReadRoots(ModuleLocation module)
			{
				var result = new ModuleRoots();
				AddIfExists(result.Public, Path.Combine(module.Dir, "Public"));
				AddIfExists(result.Public, Path.Combine(module.Dir, "Classes"));
				AddIfExists(result.Private, Path.Combine(module.Dir, "Private"));
				string text;
				try
				{
					text = TextFile.Load(module.BuildCs).Text;
				}
				catch (Exception)
				{
					return result;
				}
				text = Regex.Replace(text, @"//[^\n]*|/\*[\s\S]*?\*/", "");
				foreach (Match match in IncludePathPattern.Matches(text))
				{
					var dir = module.Dir;
					foreach (Match part in QuotedPattern.Matches(match.Groups[2].Value))
					{
						dir = Path.Combine(dir, part.Groups[1].Value);
					}
					dir = Normalize(Path.GetFullPath(dir));
					var list = match.Groups[1].Value == "Public" ? result.Public : result.Private;
					if (!list.Contains(dir, StringComparer.OrdinalIgnoreCase))
					{
						list.Add(dir);
					}
				}
				return result;
			}

			static void AddIfExists(List<string> list, string dir)
			{
				if (Directory.Exists(dir))
				{
					list.Add(Normalize(dir));
				}
			}
		}

		sealed class ModuleRoots
		{
			public readonly List<string> Public = new List<string>();
			public readonly List<string> Private = new List<string>();
		}

		static string Combine(string dir, string relative)
		{
			try
			{
				return Normalize(Path.GetFullPath(Path.Combine(dir, relative)));
			}
			catch (Exception)
			{
				return null;
			}
		}

		/// <summary>dir から target への ../ を使った相対パス。ドライブが違えば null。</summary>
		static string UpRelative(string dir, string target)
		{
			var from = Normalize(dir).Split('\\');
			var to = Normalize(target).Split('\\');
			if (!string.Equals(from[0], to[0], StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}
			var common = 0;
			while (common < from.Length && common < to.Length - 1 && string.Equals(from[common], to[common], StringComparison.OrdinalIgnoreCase))
			{
				common++;
			}
			var parts = Enumerable.Repeat("..", from.Length - common).Concat(to.Skip(common));
			return string.Join("\\", parts);
		}

		static bool IsSourceFile(string path)
		{
			var ext = Path.GetExtension(path);
			return SourceExts.Any(item => string.Equals(item, ext, StringComparison.OrdinalIgnoreCase));
		}

		/// <summary>dir とその下のソース。Binaries、Intermediate などと "." で始まるフォルダ、リンクの先には入らない。</summary>
		static void FindSourceFiles(string dir, List<string> found)
		{
			try
			{
				found.AddRange(Directory.EnumerateFiles(dir).Where(IsSourceFile));
				foreach (var child in Directory.EnumerateDirectories(dir))
				{
					var name = Path.GetFileName(child);
					if (name.StartsWith(".") || ModuleSearch.SkipDirs.Contains(name))
					{
						continue;
					}
					if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
					{
						continue;
					}
					FindSourceFiles(child, found);
				}
			}
			catch (Exception)
			{
			}
		}

		static string Normalize(string path)
		{
			return path.TrimEnd('\\');
		}

		static string Relative(string root, string path)
		{
			var a = Normalize(root);
			return path.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase) ? path.Substring(a.Length + 1) : path;
		}
	}
}
