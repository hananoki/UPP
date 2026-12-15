using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace UPP.Core
{
	/// <summary>ini の [CoreRedirects] の1行。</summary>
	sealed class IniRedirect
	{
		public string File;
		/// <summary>プロジェクトのフォルダからの相対パス。</summary>
		public string Relative;
		/// <summary>行の位置(0 から)。</summary>
		public int LineIndex;
		/// <summary>読んだときの行(改行なし)。書き換える前に、ファイルの行がこれと同じかを確かめる。</summary>
		public string Line;
		public string Section;
		/// <summary>+ などを除いたキー(ClassRedirects など)。</summary>
		public string Key;
		public string Old;
		public string New;
		/// <summary>行頭に ; がなければ true。</summary>
		public bool Enabled;
	}

	/// <summary>
	/// プロジェクトとプラグインの Config の *.ini から、[CoreRedirects] の節の ○○Redirects の行(ClassRedirects など)を探し、
	/// 行頭の ; の付け外しでオンとオフを切り替える。
	/// </summary>
	static class IniRedirects
	{
		static readonly Regex LinePattern = new Regex(@"^(?<indent>[ \t]*)(?<comment>;[ \t]*)?(?<key>[+\-.!]?(?<name>[A-Za-z]+Redirects))[ \t]*=(?<value>.*)$", RegexOptions.CultureInvariant);
		const string CoreRedirectsSection = "CoreRedirects";
		static readonly Regex SectionPattern = new Regex(@"^[ \t]*\[(?<name>[^\]]*)\]", RegexOptions.CultureInvariant);
		static readonly Regex OldPattern = new Regex(@"\bOld[A-Za-z]*[ \t]*=[ \t]*""(?<value>[^""]*)""", RegexOptions.CultureInvariant);
		static readonly Regex NewPattern = new Regex(@"\bNew[A-Za-z]*[ \t]*=[ \t]*""(?<value>[^""]*)""", RegexOptions.CultureInvariant);

		/// <summary>見る ini。プロジェクトの Config の下と、プラグイン(*.uplugin のあるフォルダ)の Config の下。</summary>
		public static List<string> IniFiles(string projectDir)
		{
			var result = new List<string>();
			AddIni(result, Path.Combine(projectDir, "Config"));
			foreach (var plugin in ProjectFiles.EnumerateFiles(Path.Combine(projectDir, "Plugins"), new[] { ".uplugin" }))
			{
				AddIni(result, Path.Combine(Path.GetDirectoryName(plugin), "Config"));
			}
			return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
		}

		static void AddIni(List<string> result, string configDir)
		{
			if (!Directory.Exists(configDir))
			{
				return;
			}
			try
			{
				result.AddRange(Directory.GetFiles(configDir, "*.ini", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
			}
			catch (Exception)
			{
			}
		}

		/// <summary>見つけた行。読めないファイルは warnings に入れて飛ばす。</summary>
		public static List<IniRedirect> Find(string projectDir, List<string> warnings)
		{
			var result = new List<IniRedirect>();
			foreach (var path in IniFiles(projectDir))
			{
				TextFile file;
				try
				{
					file = TextFile.Load(path);
				}
				catch (Exception error)
				{
					warnings.Add($"{RelativeTo(projectDir, path)}: 読めません: {error.Message}");
					continue;
				}
				var lines = SplitLines(file.Text);
				var section = "";
				for (var i = 0; i < lines.Count; i++)
				{
					var line = TrimCr(lines[i]);
					var sectionMatch = SectionPattern.Match(line);
					if (sectionMatch.Success)
					{
						section = sectionMatch.Groups["name"].Value.Trim();
						continue;
					}
					if (!string.Equals(section, CoreRedirectsSection, StringComparison.OrdinalIgnoreCase))
					{
						continue;
					}
					var match = LinePattern.Match(line);
					if (!match.Success)
					{
						continue;
					}
					var value = match.Groups["value"].Value;
					var oldMatch = OldPattern.Match(value);
					var newMatch = NewPattern.Match(value);
					result.Add(new IniRedirect
					{
						File = path,
						Relative = RelativeTo(projectDir, path),
						LineIndex = i,
						Line = line,
						Section = section,
						Key = match.Groups["name"].Value,
						Old = oldMatch.Success ? oldMatch.Groups["value"].Value : value.Trim(),
						New = newMatch.Success ? newMatch.Groups["value"].Value : "",
						Enabled = !match.Groups["comment"].Success,
					});
				}
			}
			return result;
		}

		/// <summary>
		/// 行をオン(行頭の ; を外す)かオフ(行頭に ; を付ける)にする。文字コード、BOM、改行はそのまま。
		/// 読んだときから行が変わっていれば書かずに例外。書いたら item の Line と Enabled を新しいものにする。
		/// </summary>
		public static void SetEnabled(IniRedirect item, bool enabled)
		{
			if (item.Enabled == enabled)
			{
				return;
			}
			var file = TextFile.Load(item.File);
			var lines = SplitLines(file.Text);
			if (item.LineIndex >= lines.Count || TrimCr(lines[item.LineIndex]) != item.Line)
			{
				throw new IOException($"{item.Relative} が読んだときから変わっています。再読み込みしてください。");
			}
			var match = LinePattern.Match(item.Line);
			if (!match.Success)
			{
				throw new IOException($"{item.Relative} の行を読み取れません。再読み込みしてください。");
			}
			var indent = match.Groups["indent"].Value;
			var rest = item.Line.Substring(match.Groups["key"].Index);
			var line = enabled ? indent + rest : indent + ";" + rest;
			var original = lines[item.LineIndex];
			lines[item.LineIndex] = original.EndsWith("\r") ? line + "\r" : line;
			System.IO.File.WriteAllBytes(item.File, file.ToBytes(string.Join("\n", lines)));
			item.Line = line;
			item.Enabled = enabled;
		}

		/// <summary>"\n" で分ける。"\r" は行に残す(書き戻すときに改行をそのまま保つため)。</summary>
		static List<string> SplitLines(string text)
		{
			return text.Split('\n').ToList();
		}

		static string TrimCr(string line)
		{
			return line.EndsWith("\r") ? line.Substring(0, line.Length - 1) : line;
		}

		static string RelativeTo(string projectDir, string path)
		{
			var root = projectDir.TrimEnd('\\') + "\\";
			return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path.Substring(root.Length) : path;
		}
	}
}
