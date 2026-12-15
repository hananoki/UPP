using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using UPP.Core;

namespace UPP
{
	/// <summary>プロジェクト一覧の1行。</summary>
	public sealed class ProjectEntry
	{
		public string Path { get; set; }
		public bool Exists { get; set; }
		public bool IsCurrent { get; set; }
		public string ToolTip => Exists ? Path : $"ファイルが見つかりません: {Path}";
	}

	public partial class MainWindow
	{
		/* プロジェクトを開く */

		/// <summary>設定を読めた場合だけ切り替える。読めない .upp を空の設定で上書きしないため。</summary>
		bool OpenProject(string path)
		{
			path = ProjectPaths.FromPath(path);
			if (job != null)
			{
				Toast("バッチの実行中はプロジェクトを切り替えられません。");
				return false;
			}
			if (!ProjectPaths.IsUproject(path))
			{
				Toast($".uproject ファイルではありません: {path}");
				return false;
			}
			try
			{
				path = System.IO.Path.GetFullPath(path);
			}
			catch (Exception)
			{
			}
			if (!File.Exists(path))
			{
				Toast($"プロジェクトが見つかりません: {path}");
				return false;
			}
			List<BatchButton> loaded;
			List<string> loadedTreeFolders;
			try
			{
				loaded = ProjectConfig.Load(path, out loadedTreeFolders);
			}
			catch (Exception e)
			{
				Toast(e.Message);
				return false;
			}

			project = path;
			buttons = loaded;
			treeFolders = loadedTreeFolders;
			Title = $"{System.IO.Path.GetFileName(path)} - UPP";
			// 次回起動時に開けないだけなので、保存の失敗で操作は止めない。
			appState.AddProject(path);
			appState.LastProject = path;
			SaveAppState();

			RenderSettings();
			RenderBatchButtons();
			UpdateProjectTools();
			ResetExplorer();
			ResetLogViewer();
			ResetRedirects();
			AppendRows(new[] { new LogRow(Now(), $"プロジェクトを開きました: {path}", "system") });
			RefreshProjects();
			return true;
		}

		/* プロジェクト一覧 */

		void RefreshProjects()
		{
			var selected = new HashSet<string>(ProjectList.SelectedItems.OfType<ProjectEntry>().Select(entry => entry.Path), StringComparer.OrdinalIgnoreCase);
			var entries = appState.ProjectList.Select(path => new ProjectEntry
			{
				Path = path,
				Exists = File.Exists(path),
				IsCurrent = ProjectPaths.Same(path, project),
			}).ToList();
			ProjectList.ItemsSource = entries;
			foreach (var entry in entries.Where(entry => selected.Contains(entry.Path)))
			{
				ProjectList.SelectedItems.Add(entry);
			}
			ProjectsEmpty.Visibility = entries.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
			RemoveProjectButton.IsEnabled = ProjectList.SelectedItems.Count > 0;
		}

		void SelectProjects(IEnumerable<string> paths)
		{
			var set = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
			ProjectList.SelectedItems.Clear();
			foreach (var entry in ProjectList.Items.OfType<ProjectEntry>().Where(entry => set.Contains(entry.Path)))
			{
				ProjectList.SelectedItems.Add(entry);
				ProjectList.ScrollIntoView(entry);
			}
		}

		void AddProjects(IEnumerable<string> paths)
		{
			var all = paths.ToList();
			var projects = new List<string>();
			foreach (var path in all.Where(ProjectPaths.IsProjectFile))
			{
				var file = ProjectPaths.FromPath(path);
				if (File.Exists(file))
				{
					projects.Add(System.IO.Path.GetFullPath(file));
				}
			}
			if (projects.Count == 0)
			{
				if (all.Count > 0)
				{
					Toast(".uproject ファイルをドロップしてください。");
				}
				return;
			}
			foreach (var file in projects)
			{
				appState.AddProject(file);
			}
			SaveAppState();
			RefreshProjects();
			SelectProjects(projects);
		}

		void ProjectList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
		{
			RemoveProjectButton.IsEnabled = ProjectList.SelectedItems.Count > 0;
		}

		void ProjectList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
		{
			// 見出しやスクロールバーのダブルクリックは対象外。
			var item = FindAncestor<System.Windows.Controls.ListViewItem>(e.OriginalSource as DependencyObject);
			if (item?.DataContext is ProjectEntry entry)
			{
				OpenProjectInExplorer(entry.Path);
				e.Handled = true;
			}
		}

		/// <summary>一覧から開いたら、そのままプロジェクトエクスプローラへ移る。開けなければ一覧に残る。</summary>
		void OpenProjectInExplorer(string path)
		{
			if (OpenProject(path))
			{
				ShowTab(TabExplorer);
			}
		}

		void ProjectList_KeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Enter && ProjectList.SelectedItem is ProjectEntry entry)
			{
				OpenProjectInExplorer(entry.Path);
				e.Handled = true;
			}
			else if (e.Key == Key.Delete && RemoveProjectButton.IsEnabled)
			{
				RemoveSelectedProjects();
				e.Handled = true;
			}
		}

		void AddProjectButton_Click(object sender, RoutedEventArgs e)
		{
			var dialog = new OpenFileDialog
			{
				Title = "開くファイルを選択してください",
				Filter = "アンリアルプロジェクト (*.uproject)|*.uproject",
				Multiselect = true,
			};
			if (dialog.ShowDialog(this) == true)
			{
				AddProjects(dialog.FileNames);
			}
		}

		void RemoveProjectButton_Click(object sender, RoutedEventArgs e)
		{
			RemoveSelectedProjects();
		}

		/// <summary>一覧から外すだけで、ファイルは削除しない。</summary>
		void RemoveSelectedProjects()
		{
			var targets = ProjectList.SelectedItems.OfType<ProjectEntry>().Select(entry => entry.Path).ToList();
			foreach (var path in targets)
			{
				appState.RemoveProject(path);
			}
			SaveAppState();
			RefreshProjects();
		}
	}
}
