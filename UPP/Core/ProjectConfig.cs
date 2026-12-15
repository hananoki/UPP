using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UPP.Core
{
	/// <summary>
	/// バッチ実行タブに置くボタン。path と cwd はプロジェクト配下なら相対パス。
	/// Command があればコマンド(ツールに書いたコマンドを、一時的なバッチファイルにして実行する)。そのときは Path と Args を使わない。
	/// </summary>
	sealed class BatchButton
	{
		public string Id { get; set; } = "";
		public string Label { get; set; } = "";
		public string Path { get; set; } = "";
		public string Args { get; set; } = "";
		public string Cwd { get; set; } = "";
		/// <summary>コマンドの本文(バッチファイルと同じ書き方。複数行)。バッチなら空。</summary>
		public string Command { get; set; } = "";

		public bool IsCommand => !string.IsNullOrEmpty(Command);

		/// <summary>設定のダイアログの一覧に出す中身。バッチはパス、コマンドは1行目(複数行なら「…」を付ける)。</summary>
		public string Target
		{
			get
			{
				if (!IsCommand)
				{
					return Path;
				}
				var lines = Command.Replace("\r\n", "\n").Split('\n');
				return lines.Length > 1 ? lines[0] + " …" : lines[0];
			}
		}

		public BatchButton Clone()
		{
			return (BatchButton)MemberwiseClone();
		}
	}

	/// <summary>
	/// AAA.uproject と同じ場所の AAA.upp(JSON)。
	/// buttons: バッチ実行タブのボタン。treeFolders: エクスプローラのツリーに出す、プロジェクトの直下のフォルダの名前(WPF 版だけ)。
	/// 保存するときは、知らないキーも残す。
	/// </summary>
	static class ProjectConfig
	{
		/// <summary>.upp に treeFolders がないときにツリーに出すフォルダ。</summary>
		public static readonly string[] DefaultTreeFolders = { "Source", "Script", "Plugins", "Config" };

		public static List<BatchButton> Load(string project, out List<string> treeFolders)
		{
			var buttons = new List<BatchButton>();
			treeFolders = DefaultTreeFolders.ToList();
			var path = ProjectPaths.UppPath(project);
			if (!File.Exists(path))
			{
				return buttons;
			}
			IDictionary<string, object> obj;
			try
			{
				obj = Json.ReadObjectFile(path);
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				throw new IOException($"{path} を読み込めません: {e.Message}", e);
			}
			catch (Exception e)
			{
				throw new InvalidDataException($"{path} の形式が正しくありません: {e.Message}", e);
			}
			if (obj.ContainsKey("treeFolders"))
			{
				treeFolders = Json.GetStrings(obj, "treeFolders");
			}
			foreach (var item in Json.GetArray(obj, "buttons"))
			{
				if (item is IDictionary<string, object> button)
				{
					buttons.Add(new BatchButton
					{
						Id = Json.GetString(button, "id") ?? NewId(),
						Label = Json.GetString(button, "label") ?? "",
						Path = Json.GetString(button, "path") ?? "",
						Args = Json.GetString(button, "args") ?? "",
						Cwd = Json.GetString(button, "cwd") ?? "",
						Command = Json.GetString(button, "type") == "command" ? Json.GetString(button, "command") ?? "" : "",
					});
				}
			}
			return buttons;
		}

		public static void Save(string project, IEnumerable<BatchButton> buttons)
		{
			var list = new List<object>();
			foreach (var button in buttons)
			{
				var item = new Dictionary<string, object>
				{
					["id"] = button.Id,
					["label"] = button.Label,
					["path"] = button.Path,
					["args"] = button.Args,
					["cwd"] = button.Cwd,
				};
				// コマンドは type と command を足す(バッチの項目の形は変えない)。
				if (button.IsCommand)
				{
					item["type"] = "command";
					item["command"] = button.Command;
				}
				list.Add(item);
			}
			Update(project, obj => obj["buttons"] = list);
		}

		public static void SaveTreeFolders(string project, IEnumerable<string> folders)
		{
			var list = folders.Cast<object>().ToList();
			Update(project, obj => obj["treeFolders"] = list);
		}

		/// <summary>今の .upp を読んで change で変えて書く。読めなければ空から作る。</summary>
		static void Update(string project, Action<IDictionary<string, object>> change)
		{
			var path = ProjectPaths.UppPath(project);
			IDictionary<string, object> obj = null;
			if (File.Exists(path))
			{
				try
				{
					obj = Json.ReadObjectFile(path);
				}
				catch (Exception)
				{
				}
			}
			obj = obj ?? new Dictionary<string, object>();
			change(obj);
			Json.WriteFile(path, obj);
		}

		static long lastId;

		/// <summary>"b" + ミリ秒。同じミリ秒に作っても重ならないようにする。</summary>
		public static string NewId()
		{
			var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
			lastId = Math.Max(lastId + 1, now);
			return "b" + lastId;
		}
	}
}
