using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using UPP.Core;

namespace UPP
{
	public partial class MainWindow
	{
		/// <summary>クリーンの削除中。ほかの操作を止める。</summary>
		bool cleaning;

		IEnumerable<IconButton> ProjectTools => new[]
		{
			OpenEditorButton, OpenSolutionButton, GenerateButton, CleanButton,
			PromptButton, FolderButton,
			NewButton, ToolsButton,
		};

		void UpdateProjectTools()
		{
			foreach (var button in ProjectTools)
			{
				button.IsEnabled = project != null && !cleaning;
			}
		}

		/// <summary>失敗はトーストで知らせる。成功したら true。</summary>
		bool RunAction(Action action)
		{
			try
			{
				action();
				return true;
			}
			catch (Exception e)
			{
				Toast(e.Message);
				return false;
			}
		}

		void OpenEditorButton_Click(object sender, RoutedEventArgs e)
		{
			RunAction(() => Shell.Open(project));
		}

		void OpenSolutionButton_Click(object sender, RoutedEventArgs e)
		{
			foreach (var extension in new[] { ".sln", ".slnx" })
			{
				var solution = Path.ChangeExtension(project, extension);
				if (File.Exists(solution))
				{
					RunAction(() => Shell.Open(solution));
					return;
				}
			}
			Toast("ソリューションが見つかりません。「VS プロジェクトを更新」を実行してください。");
		}

		/// <summary>.uproject の右クリックメニューの「Generate Visual Studio project files」と同じ処理を呼ぶ。</summary>
		async void GenerateButton_Click(object sender, RoutedEventArgs e)
		{
			var target = project;
			try
			{
				await Task.Run(() => Shell.OpenWithVerb(target, "rungenproj"));
				Toast("Visual Studio プロジェクトの更新を開始しました。", true);
			}
			catch (Exception error)
			{
				Toast($"Visual Studio プロジェクトを更新できません。Unreal Engineの関連付けを確認してください: {error.Message}");
			}
		}

		void PromptButton_Click(object sender, RoutedEventArgs e)
		{
			var dir = ProjectDir;
			RunAction(() =>
			{
				// このツールにはコンソールがないので、cmd.exe は新しいウィンドウで開く。
				var info = new ProcessStartInfo("cmd.exe")
				{
					UseShellExecute = false,
					WorkingDirectory = dir,
				};
				Job.AddProjectBin(info, dir);
				using (Process.Start(info))
				{
				}
			});
		}

		/* 「フォルダ」のメニュー。プロジェクトの直下のフォルダをチェック付きで並べ、チェックしたものをツリーに出す。 */

		void FolderButton_Click(object sender, RoutedEventArgs e)
		{
			FolderMenu.Items.Clear();
			foreach (var name in ProjectFolderNames())
			{
				var item = new MenuItem
				{
					Header = name,
					Tag = name,
					IsCheckable = true,
					IsChecked = IsTreeFolder(name),
					// 続けて何個も選べるように、押しても閉じない。
					StaysOpenOnClick = true,
				};
				item.Click += FolderItem_Click;
				FolderMenu.Items.Add(item);
			}
			if (FolderMenu.Items.Count == 0)
			{
				FolderMenu.Items.Add(new MenuItem { Header = "フォルダがありません", IsEnabled = false });
			}
			FolderButton.OpenMenu();
		}

		/// <summary>プロジェクトの直下のフォルダの名前。並びは一覧と同じ(読み込んだ中身があればそれ)。</summary>
		List<string> ProjectFolderNames()
		{
			if (folderCache.TryGetValue("", out var root))
			{
				return root.Where(entry => entry.IsDir).Select(entry => entry.Name).ToList();
			}
			try
			{
				return Directory.GetDirectories(ProjectDir).Select(Path.GetFileName).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
			}
			catch (Exception)
			{
				return new List<string>();
			}
		}

		void FolderItem_Click(object sender, RoutedEventArgs e)
		{
			var item = (MenuItem)sender;
			var name = (string)item.Tag;
			var next = treeFolders.Where(folder => !string.Equals(folder, name, StringComparison.OrdinalIgnoreCase)).ToList();
			if (item.IsChecked)
			{
				next.Add(name);
			}
			treeFolders = next;
			RenderTree();
			try
			{
				ProjectConfig.SaveTreeFolders(project, treeFolders);
			}
			catch (Exception error)
			{
				Toast(error.Message);
			}
		}

		/* クリーン。対象は確認のときと削除のときで、それぞれ探し直す。 */

		async void CleanButton_Click(object sender, RoutedEventArgs e)
		{
			if (job != null)
			{
				Toast("バッチの実行中はクリーンできません。");
				return;
			}
			var dir = ProjectDir;
			var targets = CleanTargets.Find(dir);
			if (targets.Count == 0)
			{
				Toast("削除するフォルダはありません。", true);
				return;
			}
			var relative = targets.Select(target => target.Substring(dir.TrimEnd('\\').Length + 1)).ToList();
			var confirm = new ConfirmDialog(
				"プロジェクトをクリーン",
				$"次の {targets.Count} 個のフォルダを削除します。元に戻せません。Unreal EditorとVisual Studioを閉じてから実行してください。",
				relative,
				"削除") { Owner = this };
			if (confirm.ShowDialog() != true)
			{
				return;
			}
			if (job != null)
			{
				Toast("バッチの実行中はクリーンできません。");
				return;
			}

			cleaning = true;
			UpdateProjectTools();
			RenderBatchButtons();
			statusText = "クリーン中";
			UpdateStatus();
			// 削除に時間がかかるので、画面を止めないよう別スレッドで実行する。
			var (removed, failed) = await Task.Run(() =>
			{
				var count = 0;
				var failures = new List<string>();
				foreach (var target in CleanTargets.Find(dir))
				{
					try
					{
						CleanTargets.DeleteTree(target);
						count++;
					}
					catch (Exception error)
					{
						failures.Add($"{target}: {error.Message}");
					}
				}
				return (count, failures);
			});
			cleaning = false;

			var logRows = new List<LogRow> { new LogRow(Now(), $"クリーン: {removed} 個のフォルダを削除しました", "system") };
			logRows.AddRange(failed.Select(failure => new LogRow(Now(), $"クリーン: 削除できません: {failure}", "error")));
			statusText = failed.Count > 0
				? $"クリーン: {failed.Count} 個のフォルダを削除できませんでした"
				: $"クリーン: {removed} 個のフォルダを削除しました";
			AppendRows(logRows);
			if (failed.Count > 0)
			{
				Toast($"{failed.Count} 個のフォルダを削除できませんでした。詳細はバッチ実行タブのログを確認してください。");
			}
			UpdateProjectTools();
			RenderBatchButtons();
		}
	}
}
