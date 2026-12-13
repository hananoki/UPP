using System;
using System.Collections.Generic;
using System.IO;

namespace UPP.Core
{
	sealed class WindowPlacement
	{
		public double Left;
		public double Top;
		public double Width;
		public double Height;
		public bool Maximized;
	}

	/// <summary>
	/// プロジェクトに属さない、ツール自身の状態。%APPDATA%\dev.uesupporttool.desktop\state.json(Tauri版と同じ場所と形式)。
	/// 読めなければ既定値で続ける。失っても作業は止まらない。
	/// </summary>
	sealed class AppState
	{
		public string LastProject;
		public List<string> TabOrder = new List<string>();
		public List<string> ProjectList = new List<string>();
		public WindowPlacement Window;
		/// <summary>エクスプローラのツリーの幅。0 なら既定。</summary>
		public double ExplorerTreeWidth;
		/// <summary>バッチ実行の左ペインの幅。0 なら既定。</summary>
		public double BatchPaneWidth;
		/// <summary>コマンドの追加と編集のダイアログの大きさ。0 なら既定。</summary>
		public double CommandDialogWidth;
		public double CommandDialogHeight;
		/// <summary>バッチやコマンドを実行するとき、先にログをクリアする。</summary>
		public bool ClearLogOnRun;
		/// <summary>最後に選んだC++クラスの親クラス(ひな形のId)。</summary>
		public string NewClassTemplate;
		/// <summary>"dark" ならダーク。それ以外はライト。</summary>
		public string Theme;

		public static string ConfigDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "dev.uesupporttool.desktop");

		static string FilePath => Path.Combine(ConfigDir, "state.json");

		public static AppState Load()
		{
			var state = new AppState();
			try
			{
				if (!File.Exists(FilePath))
				{
					return state;
				}
				var obj = Json.ReadObjectFile(FilePath);
				state.LastProject = Json.GetString(obj, "lastProject");
				state.TabOrder = Json.GetStrings(obj, "tabOrder");
				state.ProjectList = Json.GetStrings(obj, "projectList");
				state.ExplorerTreeWidth = Json.GetNumber(obj, "explorerTreeWidth") ?? 0;
				state.BatchPaneWidth = Json.GetNumber(obj, "batchPaneWidth") ?? 0;
				state.CommandDialogWidth = Json.GetNumber(obj, "commandDialogWidth") ?? 0;
				state.CommandDialogHeight = Json.GetNumber(obj, "commandDialogHeight") ?? 0;
				state.ClearLogOnRun = Json.GetBool(obj, "clearLogOnRun");
				state.NewClassTemplate = Json.GetString(obj, "newClassTemplate");
				state.Theme = Json.GetString(obj, "theme");
				var window = Json.GetObject(obj, "window");
				if (window != null)
				{
					state.Window = new WindowPlacement
					{
						Left = Json.GetNumber(window, "left") ?? 0,
						Top = Json.GetNumber(window, "top") ?? 0,
						Width = Json.GetNumber(window, "width") ?? 0,
						Height = Json.GetNumber(window, "height") ?? 0,
						Maximized = Json.GetBool(window, "maximized"),
					};
				}
			}
			catch (Exception)
			{
				return new AppState();
			}
			return state;
		}

		public void Save()
		{
			var obj = new Dictionary<string, object>
			{
				["lastProject"] = LastProject,
				["tabOrder"] = TabOrder,
				["projectList"] = ProjectList,
				["explorerTreeWidth"] = ExplorerTreeWidth,
				["batchPaneWidth"] = BatchPaneWidth,
				["commandDialogWidth"] = CommandDialogWidth,
				["commandDialogHeight"] = CommandDialogHeight,
				["clearLogOnRun"] = ClearLogOnRun,
				["newClassTemplate"] = NewClassTemplate,
				["theme"] = Theme,
			};
			if (Window != null)
			{
				obj["window"] = new Dictionary<string, object>
				{
					["left"] = Window.Left,
					["top"] = Window.Top,
					["width"] = Window.Width,
					["height"] = Window.Height,
					["maximized"] = Window.Maximized,
				};
			}
			Json.WriteFile(FilePath, obj);
		}

		public void AddProject(string project)
		{
			foreach (var path in ProjectList)
			{
				if (ProjectPaths.Same(path, project))
				{
					return;
				}
			}
			ProjectList.Add(project);
			ProjectList.Sort(StringComparer.OrdinalIgnoreCase);
		}

		public void RemoveProject(string project)
		{
			ProjectList.RemoveAll(path => ProjectPaths.Same(path, project));
			// 残しておくと、次回起動時に開かれて一覧に戻ってしまう。
			if (ProjectPaths.Same(LastProject, project))
			{
				LastProject = null;
			}
		}
	}
}
