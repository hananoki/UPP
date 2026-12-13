using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace UPP.Core
{
	/// <summary>
	/// AngelScript のラッパー(C++ の UCLASS を継承するだけのスクリプトのクラス)を作る。
	/// 名前は C++ の名前の接頭辞のあとに AS_ を付け、先頭のプロジェクト名を除く(URecodeLevelMap → UAS_LevelMap)。
	/// ファイルはプロジェクトの Script の直下に、接頭辞を除いた名前で作る(AS_LevelMap.as)。
	/// </summary>
	static class AngelScriptWrapper
	{
		const string Marker = "AS_";
		static readonly Regex Identifier = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.ECMAScript);

		/// <summary>ラッパーを作れる型か(UCLASS で、接頭辞が U か A)。</summary>
		public static bool CanWrap(DeclaredType type)
		{
			return type.Macro == "UCLASS" && type.Name.Length > 1 && (type.Name[0] == 'U' || type.Name[0] == 'A');
		}

		/// <summary>ラッパーの名前の初期値。</summary>
		public static string DefaultName(string baseName, string projectName)
		{
			var prefix = baseName.Substring(0, 1);
			var rest = baseName.Substring(1);
			// プロジェクト名は単語の区切り(後ろが大文字、数字、_)のときだけ除く。
			if (!string.IsNullOrEmpty(projectName)
				&& rest.Length > projectName.Length
				&& rest.StartsWith(projectName, StringComparison.OrdinalIgnoreCase)
				&& (char.IsUpper(rest[projectName.Length]) || char.IsDigit(rest[projectName.Length]) || rest[projectName.Length] == '_'))
			{
				rest = rest.Substring(projectName.Length).TrimStart('_');
			}
			if (rest.StartsWith(Marker, StringComparison.Ordinal))
			{
				return prefix + rest;
			}
			return prefix + Marker + rest;
		}

		/// <summary>ファイル名(接頭辞を除いた名前 + .as)。</summary>
		public static string FileName(string name)
		{
			return name.Substring(1) + ".as";
		}

		/// <summary>使えない名前ならその理由。使えれば null。</summary>
		public static string CheckName(string name, string baseName)
		{
			if (!Identifier.IsMatch(name))
			{
				return "クラス名に使えるのは英数字と _ だけです(先頭は数字にできません)。";
			}
			if (name.Length < 2 || name[0] != baseName[0])
			{
				return $"クラス名の先頭は {baseName[0]} にしてください(継承するクラスと同じ接頭辞)。";
			}
			if (name == baseName)
			{
				return "継承するクラスと同じ名前にはできません。";
			}
			return null;
		}

		/// <summary>ダイアログの作成先のあとに出す行。使えない名前なら空。</summary>
		public static List<string> Describe(string name, string baseName)
		{
			if (CheckName(name, baseName) != null)
			{
				return new List<string>();
			}
			return new List<string>
			{
				$"ファイル: {FileName(name)}",
				$"内容: class {name} : {baseName}",
			};
		}

		/// <summary>scriptDir(フルパス)にラッパーを作り、ファイル名を返す。使えない名前や、同じ名前のファイルがあれば例外。</summary>
		public static string Create(string scriptDir, string name, string baseName)
		{
			var error = CheckName(name, baseName);
			if (error != null)
			{
				throw new InvalidOperationException(error);
			}
			var fileName = FileName(name);
			var path = Path.Combine(scriptDir, fileName);
			if (File.Exists(path) || Directory.Exists(path))
			{
				throw new InvalidOperationException($"{fileName} はもうあります。");
			}
			Directory.CreateDirectory(scriptDir);
			var text = $"class {name} : {baseName}\r\n{{\r\n}};\r\n";
			var bytes = new UTF8Encoding(false).GetBytes(text);
			using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
			{
				stream.Write(bytes, 0, bytes.Length);
			}
			return fileName;
		}
	}
}
