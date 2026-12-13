using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using UPP.Core;

namespace UPP
{
	/// <summary>ログビューア。プロジェクトの Saved\Logs の *.log を出す。タブを開いている間は1秒ごとに追記を読む。</summary>
	public partial class MainWindow
	{
		const int MaxViewerRows = 500000;
		/// <summary>これより多くの行を一度に足すときは、一覧を作り直す(1行ずつ足すと遅い)。</summary>
		const int ViewerBulkRows = 2000;
		static readonly TimeSpan ViewerPoll = TimeSpan.FromSeconds(1);

		DispatcherTimer viewerTimer;
		List<LogFileRow> viewerRows = new List<LogFileRow>();
		ObservableCollection<LogFileRow> viewerView = new ObservableCollection<LogFileRow>();
		string viewerFilter = "";
		bool viewerIssuesOnly;
		bool viewerFollow = true;
		ScrollViewer viewerScroll;
		int viewerErrors;
		int viewerWarnings;

		/// <summary>表示中のファイル。なければ null。</summary>
		string viewerPath;
		/// <summary>次に読むバイト位置と、そこまでの行数。</summary>
		long viewerOffset;
		int viewerLineCount;
		/// <summary>ファイルを切り替えるたびに増やす。古い読み取りの結果を捨てるため。</summary>
		int viewerGeneration;
		bool viewerReading;
		string viewerFailure;
		/// <summary>選ぶ欄を作り直している間は、選択の変化を無視する。</summary>
		bool viewerListing;

		string LogsDir => project != null ? Path.Combine(ProjectDir, "Saved", "Logs") : null;

		static bool SamePath(string a, string b)
		{
			return a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
		}

		void InitLogViewer()
		{
			LogViewerList.ItemsSource = viewerView;
			viewerTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = ViewerPoll };
			viewerTimer.Tick += ViewerTimer_Tick;
			RenderViewer();
		}

		/// <summary>プロジェクトを開いたとき。</summary>
		void ResetLogViewer()
		{
			viewerGeneration++;
			viewerPath = null;
			viewerFailure = null;
			ClearViewerRows();
			viewerListing = true;
			LogFileBox.ItemsSource = null;
			viewerListing = false;
			if (Tabs.SelectedItem == TabLogViewer)
			{
				RefreshLogFiles();
			}
			RenderViewer();
		}

		/// <summary>タブを開いたとき。タブを離れたら読むのをやめる。</summary>
		void OnLogViewerShown(bool shown)
		{
			if (!shown)
			{
				viewerTimer.Stop();
				return;
			}
			RefreshLogFiles();
			viewerTimer.Start();
			if (viewerFollow)
			{
				Dispatcher.BeginInvoke(new Action(ScrollViewerToEnd), DispatcherPriority.Loaded);
			}
		}

		void ViewerTimer_Tick(object sender, EventArgs e)
		{
			if (Tabs.SelectedItem != TabLogViewer)
			{
				viewerTimer.Stop();
				return;
			}
			if (viewerPath == null)
			{
				// まだログがない。UE を起動すればできるので、一覧を見直す。
				if (project != null)
				{
					RefreshLogFiles();
				}
				return;
			}
			ReadLogFile();
		}

		/* ファイルの一覧 */

		/// <summary>Saved\Logs の *.log を新しい順に並べる。選んでいたものは保ち、なければいちばん新しいものを選ぶ。</summary>
		void RefreshLogFiles()
		{
			var dir = LogsDir;
			viewerFailure = null;
			var entries = new List<LogFileEntry>();
			if (dir != null && Directory.Exists(dir))
			{
				try
				{
					entries = new DirectoryInfo(dir).GetFiles("*.log")
						.OrderByDescending(file => file.LastWriteTimeUtc)
						.Select(file => new LogFileEntry(file))
						.ToList();
				}
				catch (Exception e)
				{
					viewerFailure = $"ログの一覧を読めません: {e.Message}";
				}
			}
			var keep = entries.FirstOrDefault(entry => SamePath(entry.Path, viewerPath)) ?? entries.FirstOrDefault();
			viewerListing = true;
			LogFileBox.ItemsSource = entries;
			LogFileBox.SelectedItem = keep;
			viewerListing = false;
			if (keep == null)
			{
				if (viewerPath != null)
				{
					viewerGeneration++;
					viewerPath = null;
					ClearViewerRows();
				}
			}
			else if (!SamePath(keep.Path, viewerPath))
			{
				LoadLogFile(keep.Path);
			}
			else
			{
				ReadLogFile();
			}
			RenderViewer();
		}

		void LogFileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			if (viewerListing)
			{
				return;
			}
			if (LogFileBox.SelectedItem is LogFileEntry entry && !SamePath(entry.Path, viewerPath))
			{
				LoadLogFile(entry.Path);
			}
		}

		/// <summary>ファイルを最初から読む。</summary>
		void LoadLogFile(string path)
		{
			viewerGeneration++;
			viewerPath = path;
			viewerFailure = null;
			viewerFollow = true;
			ClearViewerRows();
			ReadLogFile();
		}

		void ClearViewerRows()
		{
			viewerOffset = 0;
			viewerLineCount = 0;
			viewerErrors = 0;
			viewerWarnings = 0;
			viewerRows = new List<LogFileRow>();
			RebuildViewerView();
		}

		/// <summary>読んでいない所を裏で読み、終わったら画面に足す。読んでいる途中なら何もしない(次の Tick で読む)。</summary>
		async void ReadLogFile()
		{
			if (viewerReading || viewerPath == null)
			{
				return;
			}
			viewerReading = true;
			var generation = viewerGeneration;
			var path = viewerPath;
			var offset = viewerOffset;
			var firstNumber = viewerLineCount + 1;
			LogChunk chunk = null;
			string failure = null;
			try
			{
				chunk = await Task.Run(() => LogChunk.Read(path, offset, firstNumber));
			}
			catch (Exception e)
			{
				failure = e is FileNotFoundException ? $"ログが見つかりません: {path}" : $"ログを読めません: {e.Message}";
			}
			finally
			{
				viewerReading = false;
			}
			if (generation != viewerGeneration)
			{
				// 読んでいる間に別のファイルを選んだ。
				ReadLogFile();
				return;
			}
			if (failure != null)
			{
				viewerFailure = failure;
				RenderViewer();
				return;
			}
			viewerFailure = null;
			if (chunk.Restart)
			{
				// UE を起動し直すと、同じ名前のファイルが作り直される。
				ClearViewerRows();
				ReadLogFile();
				return;
			}
			viewerOffset = chunk.NextOffset;
			viewerLineCount += chunk.Rows.Count;
			if (chunk.Rows.Count > 0)
			{
				AppendViewerRows(chunk.Rows);
			}
			RenderViewer();
			if (chunk.More)
			{
				Dispatcher.BeginInvoke(new Action(ReadLogFile), DispatcherPriority.Background);
			}
		}

		/* 表示 */

		bool ViewerMatches(LogFileRow row)
		{
			if (viewerIssuesOnly && row.Level != "error" && row.Level != "warning")
			{
				return false;
			}
			return viewerFilter.Length == 0 || row.Lower.Contains(viewerFilter);
		}

		void AppendViewerRows(List<LogFileRow> items)
		{
			viewerRows.AddRange(items);
			foreach (var row in items)
			{
				if (row.Level == "error")
				{
					viewerErrors++;
				}
				else if (row.Level == "warning")
				{
					viewerWarnings++;
				}
			}
			if (viewerRows.Count > MaxViewerRows)
			{
				viewerRows.RemoveRange(0, viewerRows.Count - MaxViewerRows);
				viewerErrors = viewerRows.Count(row => row.Level == "error");
				viewerWarnings = viewerRows.Count(row => row.Level == "warning");
				RebuildViewerView();
				return;
			}
			if (items.Count > ViewerBulkRows)
			{
				RebuildViewerView();
				return;
			}
			foreach (var row in items)
			{
				if (ViewerMatches(row))
				{
					viewerView.Add(row);
				}
			}
			if (viewerFollow)
			{
				ScrollViewerToEnd();
			}
		}

		void RebuildViewerView()
		{
			viewerView = new ObservableCollection<LogFileRow>(viewerRows.Where(ViewerMatches));
			LogViewerList.ItemsSource = viewerView;
			if (viewerFollow)
			{
				Dispatcher.BeginInvoke(new Action(ScrollViewerToEnd), DispatcherPriority.Loaded);
			}
		}

		void RenderViewer()
		{
			string hint = null;
			if (project == null)
			{
				hint = "プロジェクトが開かれていません。";
			}
			else if (viewerFailure != null)
			{
				hint = viewerFailure;
			}
			else if (viewerPath == null)
			{
				hint = "Saved\\Logs にログがありません。";
			}
			else if (viewerRows.Count == 0 && !viewerReading)
			{
				hint = "ログは空です。";
			}
			LogViewerHint.Text = hint ?? "";
			LogViewerHint.Visibility = hint != null ? Visibility.Visible : Visibility.Collapsed;
			LogViewerCounts.Text = viewerPath != null ? $"エラー {viewerErrors}  警告 {viewerWarnings}  {viewerRows.Count:N0} 行" : "";
			LogViewerToolbar.IsEnabled = project != null;
		}

		/* 末尾への追従 */

		ScrollViewer ViewerScroll()
		{
			if (viewerScroll == null && VisualTreeHelper.GetChildrenCount(LogViewerList) > 0)
			{
				var border = VisualTreeHelper.GetChild(LogViewerList, 0);
				viewerScroll = border is ScrollViewer direct ? direct : (VisualTreeHelper.GetChildrenCount(border) > 0 ? VisualTreeHelper.GetChild(border, 0) as ScrollViewer : null);
			}
			return viewerScroll;
		}

		void ScrollViewerToEnd()
		{
			ViewerScroll()?.ScrollToEnd();
		}

		void LogViewerList_Loaded(object sender, RoutedEventArgs e)
		{
			if (viewerFollow)
			{
				ScrollViewerToEnd();
			}
		}

		void LogViewerList_ScrollChanged(object sender, ScrollChangedEventArgs e)
		{
			// 行が増えたことによる変化では判定しない。使う人がスクロールしたときだけ。
			if (e.ExtentHeightChange == 0 && e.OriginalSource is ScrollViewer scroll)
			{
				viewerFollow = scroll.VerticalOffset >= scroll.ScrollableHeight - 1;
			}
		}

		/* ツールバー */

		void LogViewerRefreshButton_Click(object sender, RoutedEventArgs e)
		{
			// 一覧を見直し、表示中のファイルは最初から読み直す。
			if (viewerPath != null)
			{
				LoadLogFile(viewerPath);
			}
			RefreshLogFiles();
		}

		void LogViewerIssuesButton_Click(object sender, RoutedEventArgs e)
		{
			viewerIssuesOnly = !viewerIssuesOnly;
			LogViewerIssuesButton.IsChecked = viewerIssuesOnly;
			viewerFollow = true;
			RebuildViewerView();
		}

		void LogViewerFilterBox_TextChanged(object sender, TextChangedEventArgs e)
		{
			LogViewerFilterPlaceholder.Visibility = LogViewerFilterBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
			viewerFilter = LogViewerFilterBox.Text.ToLowerInvariant();
			viewerFollow = true;
			RebuildViewerView();
		}

		static string ViewerRowsText(IEnumerable<LogFileRow> items)
		{
			var builder = new StringBuilder();
			foreach (var row in items)
			{
				builder.Append(row.Text).Append("\r\n");
			}
			return builder.ToString();
		}

		void CopyViewerRows(IList<LogFileRow> items)
		{
			try
			{
				Clipboard.SetText(ViewerRowsText(items));
				Toast($"{items.Count:N0} 行をコピーしました。", true);
			}
			catch (Exception error)
			{
				Toast($"ログをコピーできません: {error.Message}");
			}
		}

		void LogViewerCopyItem_Click(object sender, RoutedEventArgs e)
		{
			if (viewerView.Count == 0)
			{
				Toast("コピーする行がありません。", true);
				return;
			}
			CopyViewerRows(viewerView);
		}

		/// <summary>選んだ行だけをコピーする。並びは表示順。選んでいなければ false。</summary>
		bool CopySelectedViewerRows()
		{
			var selected = new HashSet<LogFileRow>(LogViewerList.SelectedItems.OfType<LogFileRow>());
			if (selected.Count == 0)
			{
				return false;
			}
			CopyViewerRows(viewerView.Where(selected.Contains).ToList());
			return true;
		}

		/// <summary>
		/// Ctrl+C は選んだ行をコピー、Ctrl+A はすべて選択。
		/// コマンドの経路(ApplicationCommands.Copy)に頼らず、一覧のどこにフォーカスがあってもキーで直接受ける。
		/// </summary>
		void LogViewerList_PreviewKeyDown(object sender, KeyEventArgs e)
		{
			if (Keyboard.Modifiers != ModifierKeys.Control)
			{
				return;
			}
			if (e.Key == Key.C)
			{
				CopySelectedViewerRows();
				e.Handled = true;
			}
			else if (e.Key == Key.A)
			{
				LogViewerList.SelectAll();
				e.Handled = true;
			}
		}

		/* 一覧の右クリックメニュー。項目を右クリックすると、選んでいなかった項目はその1行が選ばれる(ListBox の既定)。 */

		void LogViewerListMenu_Opened(object sender, RoutedEventArgs e)
		{
			LogViewerCopySelectedItem.IsEnabled = LogViewerList.SelectedItems.Count > 0;
		}

		void LogViewerCopySelectedItem_Click(object sender, RoutedEventArgs e)
		{
			CopySelectedViewerRows();
		}

		void LogViewerSelectAllItem_Click(object sender, RoutedEventArgs e)
		{
			LogViewerList.SelectAll();
		}

		/* 古いログの削除 */

		static readonly Regex LogBackupSuffix = new Regex(@"-backup-.*$", RegexOptions.IgnoreCase | RegexOptions.ECMAScript);
		static readonly Regex LogTimeSuffix = new Regex(@"[-_]\d{4}\.\d{2}\.\d{2}-\d{2}\.\d{2}\.\d{2}.*$", RegexOptions.ECMAScript);
		static readonly Regex LogNumberSuffix = new Regex(@"_\d+$", RegexOptions.ECMAScript);

		/// <summary>
		/// ログの種類。名前から日時などを除いたもの。
		/// "Project-backup-2026.11.26-02.11.00" → "Project"、"UnrealVersionSelector-2026.11.26-02.11.00" → "UnrealVersionSelector"、
		/// "Project_2"(UE を2つ起動したとき)→ "Project"。
		/// </summary>
		static string LogKind(string fileName)
		{
			var name = Path.GetFileNameWithoutExtension(fileName);
			name = LogBackupSuffix.Replace(name, "");
			name = LogTimeSuffix.Replace(name, "");
			name = LogNumberSuffix.Replace(name, "");
			return name.ToLowerInvariant();
		}

		/// <summary>ほかのプロセス(UE など)が開いているか。開いているものは消さない。</summary>
		static bool IsInUse(string path)
		{
			try
			{
				using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
				{
					return false;
				}
			}
			catch (IOException)
			{
				return true;
			}
			catch (UnauthorizedAccessException)
			{
				return true;
			}
		}

		/// <summary>種類ごとにいちばん新しいものを残し、ほかをごみ箱へ移す。使用中のものは残す。</summary>
		void LogViewerDeleteOldItem_Click(object sender, RoutedEventArgs e)
		{
			var dir = LogsDir;
			if (dir == null || !Directory.Exists(dir))
			{
				Toast($"フォルダが見つかりません: {dir}");
				return;
			}
			List<FileInfo> files;
			try
			{
				files = new DirectoryInfo(dir).GetFiles("*.log").ToList();
			}
			catch (Exception error)
			{
				Toast($"ログの一覧を読めません: {error.Message}");
				return;
			}
			var targets = new List<FileInfo>();
			var busy = new List<FileInfo>();
			foreach (var group in files.GroupBy(file => LogKind(file.Name)))
			{
				foreach (var file in group.OrderByDescending(file => file.LastWriteTimeUtc).Skip(1))
				{
					(IsInUse(file.FullName) ? busy : targets).Add(file);
				}
			}
			if (targets.Count == 0)
			{
				Toast(busy.Count > 0 ? "消せるログがありません(残りは使用中です)。" : "消すログはありません。", true);
				return;
			}
			targets = targets.OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase).ToList();
			var message = $"Saved\\Logs の古いログ {targets.Count} 個をごみ箱へ移します。種類(名前から日時を除いたもの)ごとに、いちばん新しいものは残します。";
			if (busy.Count > 0)
			{
				message += $"\n使用中の {busy.Count} 個は残します。";
			}
			var confirm = new ConfirmDialog("古いログを削除", message, targets.Select(file => file.Name).ToList(), "削除") { Owner = this };
			if (confirm.ShowDialog() != true)
			{
				return;
			}
			try
			{
				FileOperations.Delete(WindowHandle, targets.Select(file => file.FullName), true);
			}
			catch (Exception error)
			{
				Toast(error.Message);
			}
			var left = targets.Count(file => File.Exists(file.FullName));
			Toast(left == 0 ? $"{targets.Count} 個のログを削除しました。" : $"{targets.Count - left} 個のログを削除しました({left} 個は消せませんでした)。", left == 0);
			RefreshLogFiles();
		}

		void LogViewerMenuButton_Click(object sender, RoutedEventArgs e)
		{
			LogViewerMenuButton.OpenMenu();
		}

		void LogViewerFolderItem_Click(object sender, RoutedEventArgs e)
		{
			var dir = LogsDir;
			if (dir == null || !Directory.Exists(dir))
			{
				Toast($"フォルダが見つかりません: {dir}");
				return;
			}
			if (viewerPath != null && File.Exists(viewerPath))
			{
				RunAction(() => Shell.SelectInExplorer(dir, new[] { viewerPath }));
			}
			else
			{
				RunAction(() => Shell.Open(dir));
			}
		}
	}
}
