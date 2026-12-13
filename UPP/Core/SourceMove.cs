using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace UPP.Core
{
	/// <summary>
	/// 別のモジュールへ .h/.cpp を移動するときに一緒に行うこと。
	/// 同じ名前の .cpp/.h(相方)も移動し、移したファイルの OLD_API を NEW_API に書き換える。
	/// フォルダは、ModuleDirectory をインクルードパスにしているモジュールどうしのときだけ、中の .h/.cpp を書き換える。
	/// インクルードは書き換えない(モジュールの中で同じ階層へ移す前提)。
	/// </summary>
	sealed class SourceMovePlan
	{
		/// <summary>移動するもの(元のフルパス → 移動先のフォルダのフルパス)。選んだ項目と相方。</summary>
		public readonly List<KeyValuePair<string, string>> Moves = new List<KeyValuePair<string, string>>();
		/// <summary>移動先に作るフォルダ(相方の行き先がまだないとき)。</summary>
		public readonly List<string> CreateDirs = new List<string>();
		/// <summary>一緒に移動する相方(元のフルパス)。</summary>
		public readonly List<string> Partners = new List<string>();
		/// <summary>見つかったが移動しない相方と、その理由。</summary>
		public readonly List<string> Skipped = new List<string>();
		/// <summary>移動後に API を書き換えるファイル。</summary>
		public readonly List<SourceMoveTarget> ApiTargets = new List<SourceMoveTarget>();
		/// <summary>移動先のモジュール。</summary>
		public ModuleLocation Destination;
		public string NewApi;
		public string ProjectDir;
	}

	sealed class SourceMoveTarget
	{
		/// <summary>元のモジュールの名前。</summary>
		public string OldModule;
		/// <summary>移動前のフルパス。</summary>
		public string From;
		/// <summary>移動後のフルパス。</summary>
		public string To;
		/// <summary>元のモジュールの API マクロ。</summary>
		public string OldApi;

		/// <summary>移動できたか(元の所になく、移動先にある)。上書きを飛ばしたときに、もとからあったファイルを書き換えないように。</summary>
		public bool Moved => !File.Exists(From) && File.Exists(To);
	}

	/// <summary>UCLASS/UINTERFACE/USTRUCT/UENUM を付けて宣言した型。</summary>
	sealed class DeclaredType
	{
		/// <summary>UCLASS、UINTERFACE、USTRUCT、UENUM。</summary>
		public string Macro;
		/// <summary>C++ での名前(AFoo、UFooInterface、FFoo、EFoo など)。</summary>
		public string Name;

		/// <summary>CoreRedirects の種類(ClassRedirects、StructRedirects、EnumRedirects)。</summary>
		public string RedirectKind => Macro == "UENUM" ? "EnumRedirects" : Macro == "USTRUCT" ? "StructRedirects" : "ClassRedirects";

		/// <summary>/Script/Module. のあとに付く名前(クラスと構造体は先頭の A/U/F を除く。列挙型はそのまま)。</summary>
		public string RedirectName => Macro == "UENUM" ? Name : Name.Substring(1);
	}

	static class SourceMove
	{
		static readonly string[] SourceExts = { ".h", ".cpp" };

		/// <summary>
		/// paths を destination(フォルダのフルパス)へ移動するときの計画。
		/// 移動先がモジュールの中で、別のモジュールから .h/.cpp を移すものがなければ null(ふつうの移動)。
		/// </summary>
		public static SourceMovePlan Plan(IList<string> paths, string destination, string projectDir)
		{
			var dstModule = ModuleSearch.FindContaining(destination, projectDir);
			if (dstModule == null)
			{
				return null;
			}
			var plan = new SourceMovePlan { Destination = dstModule, NewApi = ApiMacro(dstModule.Name), ProjectDir = projectDir };
			var moving = new HashSet<string>(paths.Select(Normalize), StringComparer.OrdinalIgnoreCase);
			var usesModuleDirectory = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
			var special = false;
			foreach (var path in paths)
			{
				plan.Moves.Add(new KeyValuePair<string, string>(path, destination));
				var dir = Path.GetDirectoryName(path);
				if (Directory.Exists(path))
				{
					special |= PlanFolder(plan, path, destination, dstModule, projectDir, usesModuleDirectory);
					continue;
				}
				if (!IsSourceFile(path) || !File.Exists(path) || FileOperations.SameDir(dir, destination))
				{
					continue;
				}
				var srcModule = ModuleSearch.FindContaining(dir, projectDir);
				if (srcModule == null || FileOperations.SameDir(srcModule.Dir, dstModule.Dir))
				{
					continue;
				}
				special = true;
				var oldApi = ApiMacro(srcModule.Name);
				plan.ApiTargets.Add(new SourceMoveTarget { From = path, To = Path.Combine(destination, Path.GetFileName(path)), OldApi = oldApi, OldModule = srcModule.Name });

				var partner = FindPartner(path, srcModule, moving, out var partnerNote);
				if (partner == null)
				{
					if (partnerNote != null)
					{
						plan.Skipped.Add(partnerNote);
					}
					continue;
				}
				var partnerDest = PartnerDestination(path, partner, destination, srcModule, dstModule);
				if (partnerDest == null)
				{
					plan.Skipped.Add($"{Path.GetFileName(partner)}: 移動先の階層を決められないので移動しません({Relative(srcModule.Dir, partner)})。");
					continue;
				}
				moving.Add(Normalize(partner));
				plan.Partners.Add(partner);
				plan.Moves.Add(new KeyValuePair<string, string>(partner, partnerDest));
				if (!Directory.Exists(partnerDest) && !plan.CreateDirs.Contains(partnerDest, StringComparer.OrdinalIgnoreCase))
				{
					plan.CreateDirs.Add(partnerDest);
				}
				plan.ApiTargets.Add(new SourceMoveTarget { From = partner, To = Path.Combine(partnerDest, Path.GetFileName(partner)), OldApi = oldApi, OldModule = srcModule.Name });
			}
			return special ? plan : null;
		}

		/// <summary>
		/// 別のモジュールへフォルダを移すとき。中の .h/.cpp(サブフォルダも)を API の書き換えの対象にする。
		/// 両方のモジュールが ModuleDirectory をインクルードパスにしていて、Public/Private の中でないときだけ。
		/// この構成では .h と .cpp が同じフォルダにあるので、相方は探さない。
		/// 対象外で中に .h/.cpp があれば、API を書き換えないことを知らせる。行うことがあれば true。
		/// </summary>
		static bool PlanFolder(SourceMovePlan plan, string path, string destination, ModuleLocation dstModule, string projectDir, Dictionary<string, bool> usesModuleDirectory)
		{
			if (FileOperations.SameDir(Path.GetDirectoryName(path), destination))
			{
				return false;
			}
			var srcModule = ModuleSearch.FindContaining(Path.GetDirectoryName(path), projectDir);
			if (srcModule == null || FileOperations.SameDir(srcModule.Dir, dstModule.Dir))
			{
				return false;
			}
			var files = new List<string>();
			FindSourceFiles(path, files);
			if (files.Count == 0)
			{
				return false;
			}
			var name = Path.GetFileName(path.TrimEnd('\\'));
			// フォルダそのものがモジュールのときは、モジュールごとの移動なので扱わない。
			string reason = null;
			if (ModuleSearch.FindContaining(path, projectDir) is ModuleLocation self && FileOperations.SameDir(self.Dir, path))
			{
				reason = "モジュールのフォルダなので";
			}
			else if (!UsesModuleDirectory(srcModule, usesModuleDirectory) || !UsesModuleDirectory(dstModule, usesModuleDirectory))
			{
				reason = "ModuleDirectory をインクルードパスにしていないモジュールなので";
			}
			else if (IsPublicPrivate(Relative(srcModule.Dir, path)) || IsPublicPrivate(Relative(dstModule.Dir, destination)))
			{
				reason = "Public/Private の中なので";
			}
			if (reason != null)
			{
				plan.Skipped.Add($"フォルダ {name}: {reason}、中の .h/.cpp の API({ApiMacro(srcModule.Name)})は書き換えていません。");
				return true;
			}
			var oldApi = ApiMacro(srcModule.Name);
			var root = Path.Combine(destination, name);
			foreach (var file in files)
			{
				plan.ApiTargets.Add(new SourceMoveTarget { From = file, To = Path.Combine(root, Relative(path, file)), OldApi = oldApi, OldModule = srcModule.Name });
			}
			return true;
		}

		/// <summary>Build.cs に PublicIncludePaths.Add(ModuleDirectory) か PrivateIncludePaths.Add(ModuleDirectory) があるか。</summary>
		static bool UsesModuleDirectory(ModuleLocation module, Dictionary<string, bool> cache)
		{
			if (cache.TryGetValue(module.Dir, out var result))
			{
				return result;
			}
			try
			{
				var text = TextFile.Load(module.BuildCs).Text;
				result = Regex.IsMatch(text, @"\b(Public|Private)IncludePaths\s*\.\s*Add\s*\(\s*ModuleDirectory\s*\)");
			}
			catch (Exception)
			{
				result = false;
			}
			cache[module.Dir] = result;
			return result;
		}

		/// <summary>モジュールの中の相対パスが Public か Private(とその中)か。</summary>
		static bool IsPublicPrivate(string relative)
		{
			var first = FirstSegment(relative);
			return string.Equals(first, "Public", StringComparison.OrdinalIgnoreCase) || string.Equals(first, "Private", StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>dir とその下の .h/.cpp。リンクの先には入らない。</summary>
		static void FindSourceFiles(string dir, List<string> found)
		{
			try
			{
				found.AddRange(Directory.EnumerateFiles(dir).Where(IsSourceFile));
				foreach (var child in Directory.EnumerateDirectories(dir))
				{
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

		/// <summary>移動を終えたファイルの API マクロを書き換える。書き換えたことを返す。移動されていないファイルは見ない。</summary>
		public static List<string> RewriteApi(SourceMovePlan plan)
		{
			var notes = new List<string>();
			foreach (var target in plan.ApiTargets)
			{
				var path = target.To;
				var oldApi = target.OldApi;
				if (string.Equals(oldApi, plan.NewApi, StringComparison.Ordinal) || !target.Moved)
				{
					continue;
				}
				var file = TextFile.Load(path);
				var pattern = new Regex(@"\b" + Regex.Escape(oldApi) + @"\b");
				var count = pattern.Matches(file.Text).Count;
				if (count == 0)
				{
					continue;
				}
				var text = pattern.Replace(file.Text, plan.NewApi);
				File.WriteAllBytes(path, file.ToBytes(text));
				notes.Add($"{Relative(plan.Destination.Dir, path)}: {oldApi} → {plan.NewApi} ×{count}");
			}
			return notes;
		}

		/// <summary>
		/// 移動できた .h の UCLASS/UINTERFACE/USTRUCT/UENUM を、Config\DefaultEngine.ini の [CoreRedirects] に足す。
		/// BP やアセットが参照している型を、移動先のモジュール(/Script/New)で見つけられるように。
		/// 移動先から出ていくリダイレクト(前に逆向きへ移したときのもの)は消し、移動元へ向いていたリダイレクトは移動先へ付け替える。
		/// 行ったことを返す。
		/// </summary>
		public static List<string> AddRedirects(SourceMovePlan plan)
		{
			var types = new List<Redirect>();
			foreach (var target in plan.ApiTargets)
			{
				if (!string.Equals(Path.GetExtension(target.To), ".h", StringComparison.OrdinalIgnoreCase) || !target.Moved
					|| string.Equals(target.OldModule, plan.Destination.Name, StringComparison.OrdinalIgnoreCase))
				{
					continue;
				}
				foreach (var type in FindTypes(TextFile.Load(target.To).Text))
				{
					var redirect = new Redirect
					{
						Kind = type.Kind,
						OldPath = $"/Script/{target.OldModule}.{type.Name}",
						NewPath = $"/Script/{plan.Destination.Name}.{type.Name}",
					};
					if (!types.Any(item => string.Equals(item.Line, redirect.Line, StringComparison.OrdinalIgnoreCase)))
					{
						types.Add(redirect);
					}
				}
			}
			var notes = new List<string>();
			if (types.Count == 0)
			{
				return notes;
			}
			var engineIni = Path.Combine(plan.ProjectDir, "Config", "DefaultEngine.ini");
			TextFile file;
			if (File.Exists(engineIni))
			{
				file = TextFile.Load(engineIni);
			}
			else
			{
				Directory.CreateDirectory(Path.GetDirectoryName(engineIni));
				file = TextFile.CreateNew(engineIni);
			}
			var text = file.Text;
			foreach (var redirect in types)
			{
				text = UpdateRedirect(text, redirect.Kind, redirect.OldPath, redirect.NewPath, notes);
			}
			if (notes.Count > 0)
			{
				File.WriteAllBytes(engineIni, file.ToBytes(text));
			}
			return notes;
		}

		/// <summary>
		/// text(DefaultEngine.ini)の [CoreRedirects] に、kind(ClassRedirects など)で oldPath → newPath を足す。
		/// newPath を別の所へ向けている行(逆向きのもの)は消し、oldPath へ向けていた行は newPath へ付け替える。
		/// 同じ行があれば足さない。行ったことを notes に足す。
		/// </summary>
		internal static string UpdateRedirect(string text, string kind, string oldPath, string newPath, List<string> notes)
		{
			var line = $"+{kind}=(OldName=\"{oldPath}\",NewName=\"{newPath}\")";
			var head = @"^[ \t]*\+" + Regex.Escape(kind) + @"\s*=\s*\(";
			// newPath の型を別の所へ向けている行(逆向きに移したときのもの)があると、newPath で見つからなくなるので消す。
			var reverse = new Regex(head + @"\s*OldName\s*=\s*""" + Regex.Escape(newPath) + @"""[^\r\n]*(\r?\n|$)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
			foreach (Match match in reverse.Matches(text))
			{
				notes.Add("削除: " + match.Value.Trim());
			}
			text = reverse.Replace(text, "");
			// oldPath へ向けていた行は、newPath へ付け替える(リダイレクトをつながなくてよいように)。
			var chain = new Regex("(" + head + @"[^\r\n]*NewName\s*=\s*"")" + Regex.Escape(oldPath) + @"("")", RegexOptions.Multiline | RegexOptions.IgnoreCase);
			foreach (Match match in chain.Matches(text))
			{
				notes.Add($"付け替え: {match.Value.Trim()} → {newPath}");
			}
			text = chain.Replace(text, match => match.Groups[1].Value + newPath + match.Groups[2].Value);
			if (text.IndexOf(line, StringComparison.OrdinalIgnoreCase) < 0)
			{
				text = TextEdits.AddRedirect(text, line);
				notes.Add("追加: " + line);
			}
			return text;
		}

		sealed class Redirect
		{
			public string Kind;
			public string OldPath;
			public string NewPath;
			public string Line => $"+{Kind}=(OldName=\"{OldPath}\",NewName=\"{NewPath}\")";
		}

		sealed class ReflectedType
		{
			/// <summary>ClassRedirects、StructRedirects、EnumRedirects。</summary>
			public string Kind;
			/// <summary>/Script/Module. のあとに付く名前(クラスと構造体は先頭の A/U/F を除く)。</summary>
			public string Name;
		}

		static readonly Regex CommentPattern = new Regex(@"//[^\n]*|/\*[\s\S]*?\*/");
		static readonly Regex TypeMacroPattern = new Regex(@"\b(UCLASS|UINTERFACE|USTRUCT|UENUM)\s*\(");
		static readonly Regex ClassPattern = new Regex(@"\G\s*class\s+(?:[A-Z][A-Z0-9_]*_API\s+)*([A-Za-z_]\w*)");
		static readonly Regex StructPattern = new Regex(@"\G\s*struct\s+(?:[A-Z][A-Z0-9_]*_API\s+)*([A-Za-z_]\w*)");
		static readonly Regex EnumPattern = new Regex(@"\G\s*(?:enum\s+(?:class\s+|struct\s+)?([A-Za-z_]\w*)|namespace\s+([A-Za-z_]\w*))");

		/// <summary>ヘッダーの UCLASS/UINTERFACE/USTRUCT/UENUM の型。マクロの直後の宣言から名前を取る。</summary>
		static List<ReflectedType> FindTypes(string text)
		{
			return FindDeclaredTypes(text).Select(type => new ReflectedType { Kind = type.RedirectKind, Name = type.RedirectName }).ToList();
		}

		/// <summary>ヘッダーで UCLASS/UINTERFACE/USTRUCT/UENUM を付けて宣言している型(書いた順)。</summary>
		internal static List<DeclaredType> FindDeclaredTypes(string text)
		{
			var result = new List<DeclaredType>();
			text = CommentPattern.Replace(text, match => new string(' ', match.Length));
			foreach (Match macro in TypeMacroPattern.Matches(text))
			{
				var end = ClosingParen(text, macro.Index + macro.Length - 1);
				if (end < 0)
				{
					continue;
				}
				var kind = macro.Groups[1].Value;
				if (kind == "UENUM")
				{
					var match = EnumPattern.Match(text, end + 1);
					if (match.Success)
					{
						var name = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
						result.Add(new DeclaredType { Macro = kind, Name = name });
					}
					continue;
				}
				var declaration = (kind == "USTRUCT" ? StructPattern : ClassPattern).Match(text, end + 1);
				if (declaration.Success && declaration.Groups[1].Value.Length > 1)
				{
					result.Add(new DeclaredType { Macro = kind, Name = declaration.Groups[1].Value });
				}
			}
			return result;
		}

		/// <summary>open の位置の ( に対応する ) の位置。なければ -1。</summary>
		static int ClosingParen(string text, int open)
		{
			var depth = 0;
			for (var i = open; i < text.Length; i++)
			{
				if (text[i] == '(')
				{
					depth++;
				}
				else if (text[i] == ')' && --depth == 0)
				{
					return i;
				}
			}
			return -1;
		}

		static string ApiMacro(string moduleName)
		{
			return moduleName.ToUpperInvariant() + "_API";
		}

		static bool IsSourceFile(string path)
		{
			var ext = Path.GetExtension(path);
			return SourceExts.Any(item => string.Equals(item, ext, StringComparison.OrdinalIgnoreCase));
		}

		/// <summary>
		/// 同じ名前でもう片方の拡張子のファイル。同じフォルダを先に見て、なければモジュールの中を探す。
		/// 見つからないか、すでに移動するものに入っていれば null(note は利用者に知らせることがあるときだけ)。
		/// </summary>
		internal static string FindPartner(string path, ModuleLocation module, HashSet<string> moving, out string note)
		{
			note = null;
			var ext = Path.GetExtension(path);
			var partnerName = Path.GetFileNameWithoutExtension(path) + (string.Equals(ext, ".h", StringComparison.OrdinalIgnoreCase) ? ".cpp" : ".h");
			var sameDir = Path.Combine(Path.GetDirectoryName(path), partnerName);
			if (File.Exists(sameDir))
			{
				return moving.Contains(Normalize(sameDir)) ? null : sameDir;
			}
			var found = new List<string>();
			FindFiles(module.Dir, partnerName, found);
			if (found.Any(item => moving.Contains(Normalize(item))))
			{
				return null;
			}
			if (found.Count == 0)
			{
				return null;
			}
			if (found.Count == 1)
			{
				return found[0];
			}
			// Public/xxx/A.h と Private/xxx/A.cpp のように、先頭のフォルダだけが違うものを選ぶ。
			var rest = WithoutFirst(Relative(module.Dir, Path.GetDirectoryName(path)));
			var matched = found.Where(item => string.Equals(WithoutFirst(Relative(module.Dir, Path.GetDirectoryName(item))), rest, StringComparison.OrdinalIgnoreCase)).ToList();
			if (matched.Count == 1)
			{
				return matched[0];
			}
			note = $"{partnerName}: モジュールの中に複数あるので移動しません({string.Join("、", found.Select(item => Relative(module.Dir, item)))})。";
			return null;
		}

		/// <summary>
		/// 相方の移動先のフォルダ。同じフォルダにあった相方は同じ所へ。
		/// 違うフォルダにあった相方は、元のモジュールでの位置関係を移動先のモジュールでも保つ。決められなければ null。
		/// </summary>
		static string PartnerDestination(string path, string partner, string destination, ModuleLocation srcModule, ModuleLocation dstModule)
		{
			var srcDir = Path.GetDirectoryName(path);
			var partnerDir = Path.GetDirectoryName(partner);
			if (FileOperations.SameDir(srcDir, partnerDir))
			{
				return destination;
			}
			var x = Relative(srcModule.Dir, srcDir);
			var y = Relative(dstModule.Dir, destination);
			var p = Relative(srcModule.Dir, partnerDir);
			// 同じ階層へ移す(Public/A.h → 移動先の Public)なら、相方も移動先の同じ階層(Private)へ。
			if (string.Equals(x, y, StringComparison.OrdinalIgnoreCase))
			{
				return Combine(dstModule.Dir, p);
			}
			// 先頭のフォルダ(Public/Private)だけが違う組なら、移動先でも先頭だけを入れ替える。
			if (x.Length > 0 && p.Length > 0
				&& string.Equals(FirstSegment(x), FirstSegment(y), StringComparison.OrdinalIgnoreCase)
				&& string.Equals(WithoutFirst(x), WithoutFirst(p), StringComparison.OrdinalIgnoreCase))
			{
				var rest = WithoutFirst(y);
				return Combine(dstModule.Dir, rest.Length > 0 ? FirstSegment(p) + "\\" + rest : FirstSegment(p));
			}
			return null;
		}

		static void FindFiles(string dir, string name, List<string> found)
		{
			try
			{
				var path = Path.Combine(dir, name);
				if (File.Exists(path))
				{
					found.Add(path);
				}
				foreach (var child in Directory.EnumerateDirectories(dir))
				{
					var childName = Path.GetFileName(child);
					if (childName.StartsWith(".") || ModuleSearch.SkipDirs.Contains(childName))
					{
						continue;
					}
					if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0)
					{
						continue;
					}
					FindFiles(child, name, found);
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

		/// <summary>root から見た path の相対パス(区切りは \)。root そのものなら空。</summary>
		static string Relative(string root, string path)
		{
			var a = Normalize(root);
			var b = Normalize(path);
			if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
			{
				return "";
			}
			return b.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase) ? b.Substring(a.Length + 1) : b;
		}

		static string Combine(string root, string relative)
		{
			return relative.Length == 0 ? Normalize(root) : Path.Combine(root, relative);
		}

		static string FirstSegment(string relative)
		{
			var index = relative.IndexOf('\\');
			return index < 0 ? relative : relative.Substring(0, index);
		}

		static string WithoutFirst(string relative)
		{
			var index = relative.IndexOf('\\');
			return index < 0 ? "" : relative.Substring(index + 1);
		}
	}
}
