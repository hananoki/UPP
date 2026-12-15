using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using UPP.Core;

namespace UPP
{
	/// <summary>ログの1行。Level は ""、"error"、"warning"、"system"(ツールからのお知らせ)。</summary>
	public sealed class LogRow
	{
		public string Time { get; }
		public string Text { get; }
		public string Level { get; }
		internal string Lower { get; }

		public LogRow(string time, string text, string level)
		{
			Time = time;
			Text = text;
			Level = level ?? "";
			Lower = text.ToLowerInvariant();
		}
	}

	public partial class MainWindow
	{
		const int MaxRows = 200000;
		const int TrimRows = 20000;
		/// <summary>1回の描画で取り込む行数の上限。出力が多くても画面が固まらないようにする。</summary>
		const int MaxLinesPerTick = 5000;
		static readonly TimeSpan JobTick = TimeSpan.FromMilliseconds(50);

		static readonly Regex AnsiEscape = new Regex(@"\x1b\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);
		static readonly Regex ZeroCount = new Regex(@"\b0\s+(errors?|warnings?|error\(s\)|warning\(s\))", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.ECMAScript);
		static readonly Regex ErrorWord = new Regex(@"\b(errors?|fatal)\b|エラー|失敗", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.ECMAScript);
		static readonly Regex WarningWord = new Regex(@"\bwarnings?\b|警告", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.ECMAScript);

		Job job;
		DispatcherTimer jobTimer;
		string statusText = "待機中";

		List<LogRow> rows = new List<LogRow>();
		ObservableCollection<LogRow> view = new ObservableCollection<LogRow>();
		string filter = "";
		bool issuesOnly;
		/// <summary>末尾を表示しているあいだは、新しい行が来たら末尾へ送る。</summary>
		bool follow = true;
		int errors;
		int warnings;
		ScrollViewer logScroll;

		void InitLog()
		{
			LogList.ItemsSource = view;
			jobTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = JobTick };
			jobTimer.Tick += JobTimer_Tick;
			if (appState.BatchPaneWidth >= BatchPaneColumn.MinWidth)
			{
				BatchPaneColumn.Width = new GridLength(appState.BatchPaneWidth);
			}
			// 保存した値を入れる(Checked のハンドラーは ready の前なので保存しない)。
			ClearOnRunBox.IsChecked = appState.ClearLogOnRun;
			RenderLogHint();
		}

		void BatchSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
		{
			appState.BatchPaneWidth = Math.Round(BatchPaneColumn.ActualWidth);
			SaveAppState();
		}

		static string Now()
		{
			return DateTime.Now.ToString("HH:mm:ss");
		}

		static string Classify(string text)
		{
			var cleaned = ZeroCount.Replace(text, "");
			if (ErrorWord.IsMatch(cleaned))
			{
				return "error";
			}
			if (WarningWord.IsMatch(cleaned))
			{
				return "warning";
			}
			return "";
		}

		/// <summary>バッチの出力の1行。UATなどが出力する色指定のエスケープシーケンスは表示しない。</summary>
		static LogRow OutputRow(string time, string line)
		{
			var text = AnsiEscape.Replace(line, "");
			return new LogRow(time, text, Classify(text));
		}

		bool Matches(LogRow row)
		{
			if (issuesOnly && row.Level != "error" && row.Level != "warning" && row.Level != "system")
			{
				return false;
			}
			return filter.Length == 0 || row.Lower.Contains(filter);
		}

		void AppendRows(IEnumerable<LogRow> items)
		{
			foreach (var row in items)
			{
				rows.Add(row);
				if (row.Level == "error")
				{
					errors++;
				}
				else if (row.Level == "warning")
				{
					warnings++;
				}
				if (Matches(row))
				{
					view.Add(row);
				}
			}
			if (rows.Count > MaxRows)
			{
				rows.RemoveRange(0, TrimRows);
				RebuildView();
			}
			RenderLogHint();
			UpdateStatus();
			if (follow)
			{
				ScrollLogToEnd();
			}
		}

		void RebuildView()
		{
			view = new ObservableCollection<LogRow>(rows.Where(Matches));
			LogList.ItemsSource = view;
			if (follow)
			{
				ScrollLogToEnd();
			}
		}

		void RenderLogHint()
		{
			ProjectHint.Visibility = project == null && rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		}

		void UpdateStatus()
		{
			StatusText.Text = statusText;
			var name = project != null ? Path.GetFileNameWithoutExtension(project) + "  " : "";
			StatusCounts.Text = $"{name}エラー {errors}  警告 {warnings}  {rows.Count:N0} 行";
			StatusBarBorder.SetResourceReference(Border.BackgroundProperty, job != null ? "RunningBrush" : "AccentBrush");
		}

		/* 末尾への追従 */

		void LogList_Loaded(object sender, RoutedEventArgs e)
		{
			if (follow)
			{
				ScrollLogToEnd();
			}
		}

		ScrollViewer LogScroll()
		{
			if (logScroll == null && VisualTreeHelper.GetChildrenCount(LogList) > 0)
			{
				var border = VisualTreeHelper.GetChild(LogList, 0);
				logScroll = border is ScrollViewer direct ? direct : (VisualTreeHelper.GetChildrenCount(border) > 0 ? VisualTreeHelper.GetChild(border, 0) as ScrollViewer : null);
			}
			return logScroll;
		}

		void ScrollLogToEnd()
		{
			LogScroll()?.ScrollToEnd();
		}

		void LogList_ScrollChanged(object sender, ScrollChangedEventArgs e)
		{
			// 行が増えたことによる変化では判定しない。使う人がスクロールしたときだけ。
			if (e.ExtentHeightChange == 0 && e.OriginalSource is ScrollViewer scroll)
			{
				follow = scroll.VerticalOffset >= scroll.ScrollableHeight - 1;
			}
		}

		/* ツールバー */

		void ClearOnRunBox_Changed(object sender, RoutedEventArgs e)
		{
			if (!ready)
			{
				return;
			}
			appState.ClearLogOnRun = ClearOnRunBox.IsChecked == true;
			SaveAppState();
		}

		void ClearButton_Click(object sender, RoutedEventArgs e)
		{
			ClearLog();
		}

		void ClearLog()
		{
			rows = new List<LogRow>();
			errors = 0;
			warnings = 0;
			follow = true;
			RebuildView();
			RenderLogHint();
			UpdateStatus();
		}

		static string RowsText(IEnumerable<LogRow> items)
		{
			var builder = new StringBuilder();
			foreach (var row in items)
			{
				builder.Append(row.Time).Append('\t').Append(row.Text).Append("\r\n");
			}
			return builder.ToString();
		}

		void CopyRows(IList<LogRow> items)
		{
			try
			{
				Clipboard.SetText(RowsText(items));
				Toast($"{items.Count:N0} 行をコピーしました。", true);
			}
			catch (Exception error)
			{
				Toast($"ログをコピーできません: {error.Message}");
			}
		}

		void CopyButton_Click(object sender, RoutedEventArgs e)
		{
			if (view.Count == 0)
			{
				Toast("コピーする行がありません。", true);
				return;
			}
			CopyRows(view);
		}

		/// <summary>選んだ行だけをコピーする。並びは表示順。選んでいなければ false。</summary>
		bool CopySelectedRows()
		{
			var selected = new HashSet<LogRow>(LogList.SelectedItems.OfType<LogRow>());
			if (selected.Count == 0)
			{
				return false;
			}
			CopyRows(view.Where(selected.Contains).ToList());
			return true;
		}

		/// <summary>
		/// Ctrl+C は選んだ行をコピー、Ctrl+A はすべて選択(ログビューアと同じ)。
		/// コマンドの経路(ApplicationCommands.Copy)に頼らず、一覧のどこにフォーカスがあってもキーで直接受ける。
		/// </summary>
		void LogList_PreviewKeyDown(object sender, KeyEventArgs e)
		{
			if (Keyboard.Modifiers != ModifierKeys.Control)
			{
				return;
			}
			if (e.Key == Key.C)
			{
				CopySelectedRows();
				e.Handled = true;
			}
			else if (e.Key == Key.A)
			{
				LogList.SelectAll();
				e.Handled = true;
			}
		}

		/* 一覧の右クリックメニュー。項目を右クリックすると、選んでいなかった項目はその1行が選ばれる(ListBox の既定)。 */

		void LogListMenu_Opened(object sender, RoutedEventArgs e)
		{
			LogCopySelectedItem.IsEnabled = LogList.SelectedItems.Count > 0;
		}

		void LogCopySelectedItem_Click(object sender, RoutedEventArgs e)
		{
			CopySelectedRows();
		}

		void LogSelectAllItem_Click(object sender, RoutedEventArgs e)
		{
			LogList.SelectAll();
		}

		void IssuesButton_Click(object sender, RoutedEventArgs e)
		{
			issuesOnly = !issuesOnly;
			IssuesButton.IsChecked = issuesOnly;
			follow = true;
			RebuildView();
		}

		void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
		{
			FilterPlaceholder.Visibility = FilterBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
			filter = FilterBox.Text.ToLowerInvariant();
			follow = true;
			RebuildView();
		}

		/* バッチの実行 */

		/// <summary>左ペインのボタン。長い名前は … で切る。</summary>
		IconButton PaneButton(string geometry, string label)
		{
			var element = new IconButton
			{
				Icon = (Geometry)FindResource(geometry),
				Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis },
			};
			element.SetResourceReference(StyleProperty, "PaneButton");
			return element;
		}

		/// <summary>コマンドタブの左ペインに、バッチとコマンドのボタンを1行に1つ並べる。</summary>
		void RenderBatchButtons()
		{
			BatchButtonsPanel.Children.Clear();
			foreach (var button in buttons)
			{
				var running = job != null && job.Label == button.Label;
				var element = PaneButton("IconPlay", button.Label);
				element.IconFilled = true;
				element.ToolTip = button.IsCommand ? button.Command : button.Path;
				element.IsEnabled = job == null && !cleaning;
				// 色は配色の切り替えに追従するように、リソースへの参照で入れる。
				element.SetResourceReference(IconButton.IconBrushProperty, "PlayBrush");
				if (running)
				{
					element.SetResourceReference(ForegroundProperty, "RunningBrush");
					element.IsChecked = true;
				}
				var target = button;
				element.Click += (sender, e) => RunBatch(target);
				BatchButtonsPanel.Children.Add(element);
			}
			// まだ何もなければ、登録の入り口を出す。
			if (project != null && buttons.Count == 0)
			{
				var addBatch = PaneButton("IconAdd", "バッチを追加");
				addBatch.Click += (sender, e) => EditBatchButton(null);
				BatchButtonsPanel.Children.Add(addBatch);
				var addCommand = PaneButton("IconTerminal", "コマンドを追加");
				addCommand.Click += (sender, e) => EditBatchButton(null, true);
				BatchButtonsPanel.Children.Add(addCommand);
			}
			StopButton.IsEnabled = job != null;
			SettingsButton.IsEnabled = project != null;
			PromptButton.IsEnabled = project != null;
			UpdateStatus();
		}

		/// <summary>コマンドプロンプト。プロジェクトのフォルダで、bin を PATH に足して開く。</summary>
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

		void RunBatch(BatchButton button)
		{
			if (project == null)
			{
				Toast("プロジェクトが開かれていません。");
				return;
			}
			if (button.IsCommand)
			{
				RunCommand(button);
				return;
			}
			var dir = ProjectDir;
			string path;
			string cwd;
			try
			{
				// 相対パスは .uproject のあるフォルダを基準にする。絶対パスはそのまま使われる。
				path = ProjectPaths.Resolve(dir, button.Path);
				if (path.Contains("\""))
				{
					Toast("バッチのパスに \" は使えません。");
					return;
				}
				if (!File.Exists(path))
				{
					Toast($"バッチが見つかりません: {path}");
					return;
				}
				cwd = string.IsNullOrWhiteSpace(button.Cwd) ? Path.GetDirectoryName(path) : ProjectPaths.Resolve(dir, button.Cwd);
			}
			catch (Exception e)
			{
				Toast($"バッチのパスが正しくありません: {e.Message}");
				return;
			}
			if (!Directory.Exists(cwd))
			{
				Toast($"作業フォルダが見つかりません: {cwd}");
				return;
			}
			var info = Job.CmdStartInfo(path, button.Args, cwd);
			Job.AddProjectBin(info, dir);
			StartJob(button.Label, $"{path} {button.Args}".TrimEnd(), info);
		}

		/* コマンドの実行。ツールに書いたコマンドを一時的なバッチファイル(%TEMP%\UPP)に書いて、バッチと同じく実行する。 */

		/// <summary>実行中のコマンドの一時ファイル。終わったら消す。</summary>
		string jobScript;

		static string CommandScriptDir => Path.Combine(Path.GetTempPath(), "UPP");

		void RunCommand(BatchButton button)
		{
			var dir = ProjectDir;
			string cwd;
			try
			{
				// 作業フォルダを省略したら .uproject のあるフォルダ。
				cwd = string.IsNullOrWhiteSpace(button.Cwd) ? dir : ProjectPaths.Resolve(dir, button.Cwd);
			}
			catch (Exception e)
			{
				Toast($"作業フォルダが正しくありません: {e.Message}");
				return;
			}
			if (!Directory.Exists(cwd))
			{
				Toast($"作業フォルダが見つかりません: {cwd}");
				return;
			}
			// 一時ファイルを作る前に断る(StartJob と同じ判定)。
			if (job != null)
			{
				Toast("別のバッチが実行中です。");
				return;
			}
			if (cleaning)
			{
				Toast("クリーン中は実行できません。");
				return;
			}
			string script;
			try
			{
				Directory.CreateDirectory(CommandScriptDir);
				DeleteOldCommandScripts();
				script = Path.Combine(CommandScriptDir, $"command-{button.Id}-{DateTime.Now:yyyyMMddHHmmssfff}.cmd");
				File.WriteAllBytes(script, Job.CommandScript(button.Command));
			}
			catch (Exception e)
			{
				Toast($"コマンドを書き出せません: {e.Message}");
				return;
			}
			var info = Job.CmdStartInfo(script, "", cwd);
			Job.AddProjectBin(info, dir);
			var lines = button.Command.Replace("\r\n", "\n").Split('\n');
			var summary = lines.Length > 1 ? $"{lines[0]}(ほか {lines.Length - 1} 行)" : lines[0];
			if (StartJob(button.Label, summary, info))
			{
				jobScript = script;
			}
			else
			{
				TryDeleteFile(script);
			}
		}

		/// <summary>前に落ちたときなどに残った一時ファイル(1日より古いもの)を消す。</summary>
		static void DeleteOldCommandScripts()
		{
			try
			{
				foreach (var file in new DirectoryInfo(CommandScriptDir).GetFiles("command-*.cmd"))
				{
					if (DateTime.Now - file.LastWriteTime > TimeSpan.FromDays(1))
					{
						TryDeleteFile(file.FullName);
					}
				}
			}
			catch (Exception)
			{
			}
		}

		static void TryDeleteFile(string path)
		{
			try
			{
				File.Delete(path);
			}
			catch (Exception)
			{
			}
		}

		bool StartJob(string label, string commandLine, ProcessStartInfo info)
		{
			if (job != null)
			{
				Toast("別のバッチが実行中です。");
				return false;
			}
			if (cleaning)
			{
				Toast("クリーン中は実行できません。");
				return false;
			}
			try
			{
				job = Job.Start(label, commandLine, info);
			}
			catch (Exception e)
			{
				Toast(e.Message);
				return false;
			}
			if (ClearOnRunBox.IsChecked == true)
			{
				ClearLog();
			}
			follow = true;
			statusText = $"{label} を実行中";
			AppendRows(new[] { new LogRow(Now(), $"開始: {label}  {commandLine}", "system") });
			RenderBatchButtons();
			UpdateProjectTools();
			jobTimer.Start();
			return true;
		}

		void JobTimer_Tick(object sender, EventArgs e)
		{
			if (job == null)
			{
				jobTimer.Stop();
				return;
			}
			var time = Now();
			var batch = new List<LogRow>();
			while (batch.Count < MaxLinesPerTick && job.Lines.TryDequeue(out var line))
			{
				batch.Add(OutputRow(time, line));
			}
			if (job.Finished && job.Lines.IsEmpty)
			{
				if (batch.Count > 0)
				{
					AppendRows(batch);
				}
				FinishJob();
				return;
			}
			statusText = job.StopRequested ? $"{job.Label} を停止しています" : $"{job.Label} を実行中({FormatElapsed(job.Elapsed)})";
			if (batch.Count > 0)
			{
				AppendRows(batch);
			}
			else
			{
				UpdateStatus();
			}
		}

		void FinishJob()
		{
			var finished = job;
			job = null;
			jobTimer.Stop();
			if (jobScript != null)
			{
				TryDeleteFile(jobScript);
				jobScript = null;
			}
			var elapsed = FormatElapsed(finished.Elapsed);
			string result;
			if (finished.StopRequested)
			{
				result = "停止しました";
			}
			else if (finished.ExitCode == 0)
			{
				result = "正常に終了しました";
			}
			else
			{
				result = $"失敗しました(終了コード {(finished.ExitCode.HasValue ? finished.ExitCode.Value.ToString() : "不明")})";
			}
			var failed = !finished.StopRequested && finished.ExitCode != 0;
			statusText = $"{finished.Label} が{result}({elapsed})";
			AppendRows(new[] { new LogRow(Now(), $"終了: {finished.Label} が{result}({elapsed})", failed ? "error" : "system") });
			RenderBatchButtons();
			UpdateProjectTools();
		}

		void StopButton_Click(object sender, RoutedEventArgs e)
		{
			if (job == null)
			{
				return;
			}
			job.Stop();
			statusText = $"{job.Label} を停止しています";
			UpdateStatus();
		}

		static string FormatElapsed(TimeSpan elapsed)
		{
			var seconds = (int)Math.Round(elapsed.TotalSeconds);
			var minutes = seconds / 60;
			return minutes > 0 ? $"{minutes}分{seconds % 60}秒" : $"{seconds}秒";
		}
	}
}
