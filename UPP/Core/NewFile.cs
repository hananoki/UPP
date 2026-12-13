using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace UPP.Core
{
	/// <summary>C++クラスのひな形。接頭辞はクラス名の先頭に付く(ファイル名には付けない)。</summary>
	sealed class ClassTemplate
	{
		public string Id { get; }
		public string Prefix { get; }
		/// <summary>Templates\Class の中のファイル名(拡張子なし)。</summary>
		public string File { get; }
		/// <summary>.cpp も作るか。構造体と列挙型は .h だけ。</summary>
		public bool HasSource { get; }

		public ClassTemplate(string id, string prefix, string file, bool hasSource = true)
		{
			Id = id;
			Prefix = prefix;
			File = file;
			HasSource = hasSource;
		}

		/// <summary>選択肢に出す名前。</summary>
		public string Label
		{
			get
			{
				switch (Id)
				{
					case "Interface":
						return "インターフェース (UInterface)";
					case "Struct":
						return "構造体 (USTRUCT)";
					case "Enum":
						return "列挙型 (UENUM)";
					default:
						return Prefix + Id;
				}
			}
		}
	}

	/// <summary>クラスを作るフォルダが属するモジュール。</summary>
	sealed class ModuleInfo
	{
		public string Name;
		/// <summary>#include に書くフォルダ。Public/Private/Classes(なければモジュールのフォルダ)からの相対で、区切りは "/"。</summary>
		public string IncludeDir;
	}

	/// <summary>エクスプローラの「新規作成」(Tauri版の newfile.rs と同じ動き)。</summary>
	static class NewFile
	{
		static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

		public static readonly IReadOnlyList<ClassTemplate> ClassTemplates = new[]
		{
			new ClassTemplate("Actor", "A", "AActor"),
			new ClassTemplate("Character", "A", "ACharacter"),
			new ClassTemplate("GameModeBase", "A", "AGameModeBase"),
			new ClassTemplate("ActorComponent", "U", "UActorComponent"),
			new ClassTemplate("Object", "U", "UObject"),
			new ClassTemplate("GameInstance", "U", "UGameInstance"),
			new ClassTemplate("GameInstanceSubsystem", "U", "UGameInstanceSubsystem"),
			new ClassTemplate("UserWidget", "U", "UUserWidget"),
			new ClassTemplate("BlueprintFunctionLibrary", "U", "UBlueprintFunctionLibrary"),
			new ClassTemplate("BlueprintAsyncActionBase", "U", "UBlueprintAsyncActionBase"),
			new ClassTemplate("AnimNotify", "U", "UAnimNotify"),
			new ClassTemplate("AnimNotifyState", "U", "UAnimNotifyState"),
			new ClassTemplate("PrimaryDataAsset", "U", "UPrimaryDataAsset"),
			new ClassTemplate("SaveGame", "U", "USaveGame"),
			new ClassTemplate("Interface", "I", "IInterface"),
			new ClassTemplate("Struct", "F", "FStruct", false),
			new ClassTemplate("Enum", "E", "EEnums", false),
		};

		/// <summary>Windowsのファイル名に使えない名前なら、理由を返す。使えれば null。</summary>
		public static string CheckFileName(string name)
		{
			if (string.IsNullOrWhiteSpace(name))
			{
				return "名前を入力してください。";
			}
			foreach (var c in name)
			{
				if ("\\/:*?\"<>|".IndexOf(c) >= 0 || char.IsControl(c))
				{
					return $"名前に {c} は使えません。";
				}
			}
			if (name.EndsWith(".") || name.EndsWith(" ") || name.StartsWith(" "))
			{
				return "名前の先頭と末尾に空白、末尾に . は使えません。";
			}
			var stem = name.Split('.')[0].ToUpperInvariant();
			var reserved = new[] { "CON", "PRN", "AUX", "NUL" };
			var numbered = stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem[3] >= '0' && stem[3] <= '9';
			if (reserved.Contains(stem) || numbered)
			{
				return $"{name} はWindowsで予約されている名前です。";
			}
			return null;
		}

		/// <summary>名前は C++ の識別子として使える英数字と _ のみ。使えなければ理由を返す。</summary>
		public static string CheckClassName(string name)
		{
			var valid = !string.IsNullOrEmpty(name)
				&& IsAsciiLetter(name[0])
				&& name.All(c => IsAsciiLetter(c) || (c >= '0' && c <= '9') || c == '_');
			return valid ? null : "クラス名は英字で始まり、英数字と _ だけにしてください。";
		}

		static bool IsAsciiLetter(char c)
		{
			return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
		}

		static void EnsureAbsent(string path)
		{
			if (File.Exists(path) || Directory.Exists(path))
			{
				throw new IOException($"{Path.GetFileName(path)} はすでにあります。");
			}
		}

		public static string CreateFolder(string dir, string name)
		{
			var error = CheckFileName(name);
			if (error != null)
			{
				throw new ArgumentException(error);
			}
			var path = Path.Combine(dir, name);
			EnsureAbsent(path);
			try
			{
				Directory.CreateDirectory(path);
			}
			catch (Exception e)
			{
				throw new IOException($"{path} を作成できません: {e.Message}", e);
			}
			return path;
		}

		public static string CreateText(string dir, string name)
		{
			var error = CheckFileName(name);
			if (error != null)
			{
				throw new ArgumentException(error);
			}
			var path = Path.Combine(dir, name);
			EnsureAbsent(path);
			try
			{
				using (new FileStream(path, FileMode.CreateNew, FileAccess.Write))
				{
				}
			}
			catch (Exception e)
			{
				throw new IOException($"{path} を作成できません: {e.Message}", e);
			}
			return path;
		}

		static string BuildCsName(string dir)
		{
			const string suffix = ".Build.cs";
			try
			{
				foreach (var path in Directory.EnumerateFiles(dir))
				{
					var name = Path.GetFileName(path);
					if (name.Length > suffix.Length && name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
					{
						return name.Substring(0, name.Length - suffix.Length);
					}
				}
			}
			catch (Exception)
			{
			}
			return null;
		}

		/// <summary>dir から上へたどり、*.Build.cs のあるフォルダをモジュールとみなす。projectDir より上は見ない。</summary>
		public static ModuleInfo FindModule(string projectDir, string dir)
		{
			var root = projectDir.TrimEnd('\\');
			string relative;
			if (string.Equals(dir.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase))
			{
				return null;
			}
			if (dir.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
			{
				relative = dir.Substring(root.Length + 1);
			}
			else
			{
				return null;
			}
			var parts = relative.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
			for (var depth = parts.Length; depth >= 1; depth--)
			{
				var candidate = Path.Combine(root, string.Join("\\", parts.Take(depth)));
				var name = BuildCsName(candidate);
				if (name == null)
				{
					continue;
				}
				var inner = parts.Skip(depth).ToList();
				var start = 0;
				for (var i = inner.Count - 1; i >= 0; i--)
				{
					var lower = inner[i].ToLowerInvariant();
					if (lower == "public" || lower == "private" || lower == "classes")
					{
						start = i + 1;
						break;
					}
				}
				return new ModuleInfo { Name = name, IncludeDir = string.Join("/", inner.Skip(start)) };
			}
			return null;
		}

		/// <summary>埋め込んだひな形を読む。改行は読み込み時の形によらず CRLF にそろえる。</summary>
		static string LoadTemplate(string file)
		{
			var assembly = typeof(NewFile).Assembly;
			var resource = "UPP.Templates.Class." + file;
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

		static string Expand(string text, ModuleInfo module, string className, string fileName)
		{
			var include = string.IsNullOrEmpty(module.IncludeDir) ? fileName : module.IncludeDir + "/" + fileName;
			return text.Replace("$(IncludeFile)", include)
				.Replace("$(ClassName)", className)
				.Replace("$(ApiName)", module.Name.ToUpperInvariant())
				.Replace("$(FileName)", fileName);
		}

		public static IReadOnlyList<string> ClassFiles(ClassTemplate template, string fileName)
		{
			return template.HasSource ? new[] { fileName + ".h", fileName + ".cpp" } : new[] { fileName + ".h" };
		}

		/// <summary>dir に .h と .cpp(ひな形にあれば)を作る。どちらかがすでにあれば何も作らない。作ったファイルのパスを返す。</summary>
		public static List<string> CreateClass(string dir, ModuleInfo module, string templateId, string fileName)
		{
			var error = CheckClassName(fileName);
			if (error != null)
			{
				throw new ArgumentException(error);
			}
			var template = ClassTemplates.FirstOrDefault(item => item.Id == templateId);
			if (template == null)
			{
				throw new ArgumentException($"ひな形が見つかりません: {templateId}");
			}
			var className = template.Prefix + fileName;
			var files = new List<KeyValuePair<string, string>>
			{
				new KeyValuePair<string, string>(Path.Combine(dir, fileName + ".h"), LoadTemplate(template.File + ".h")),
			};
			if (template.HasSource)
			{
				files.Add(new KeyValuePair<string, string>(Path.Combine(dir, fileName + ".cpp"), LoadTemplate(template.File + ".cpp")));
			}
			foreach (var file in files)
			{
				EnsureAbsent(file.Key);
			}
			var created = new List<string>();
			foreach (var file in files)
			{
				try
				{
					var bytes = Utf8NoBom.GetBytes(Expand(file.Value, module, className, fileName));
					using (var stream = new FileStream(file.Key, FileMode.CreateNew, FileAccess.Write))
					{
						stream.Write(bytes, 0, bytes.Length);
					}
				}
				catch (Exception e)
				{
					// 片方だけ残らないようにする。
					foreach (var path in created)
					{
						try
						{
							File.Delete(path);
						}
						catch (Exception)
						{
						}
					}
					throw new IOException($"{file.Key} を作成できません: {e.Message}", e);
				}
				created.Add(file.Key);
			}
			return created;
		}
	}
}
