using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using UPP.Core;

namespace UPP
{
	/// <summary>
	/// メインウィンドウ。機能ごとにファイルを分けている。
	/// MainWindow.Projects.cs(プロジェクト一覧)、MainWindow.Settings.cs(設定)、MainWindow.Log.cs(バッチ実行とログ)、
	/// MainWindow.Explorer.cs(プロジェクトエクスプローラのツールバー)、MainWindow.Files.cs(ツリーと一覧、新規作成)、
	/// MainWindow.Shell.cs(右クリックメニュー、ファイル操作、ドラッグ&ドロップ)、MainWindow.LogViewer.cs(ログビューア)、MainWindow.Redirects.cs(リダイレクタ)。
	/// </summary>
	public partial class MainWindow : Window
	{
		const double DragThreshold = 5;
		static readonly TimeSpan ToastDuration = TimeSpan.FromSeconds(6);

		readonly AppState appState;
		readonly DispatcherTimer toastTimer;

		/// <summary>開いている .uproject のパス。開いていなければ null。</summary>
		string project;

		string ProjectDir => project != null ? ProjectPaths.Dir(project) : null;

		/// <summary>コンストラクタが終わるまでは、画面のイベント(タブの切り替えなど)を処理しない。</summary>
		bool ready;

		public MainWindow(string startupProject)
		{
			// 配色は画面を作る前に決める(ライトで描いてからダークに変わるのを見せない)。
			appState = AppState.Load();
			Theme.Apply(appState.Theme == "dark");
			InitializeComponent();
			UpdateThemeButton();
			RestorePlacement();
			ApplyTabOrder(appState.TabOrder);
			Tabs.SelectedItem = TabLog;

			toastTimer = new DispatcherTimer { Interval = ToastDuration };
			toastTimer.Tick += (sender, e) => HideToast();

			InitLog();
			InitLogViewer();
			RedirectList.ItemsSource = redirectRows;
			RenderRedirects();
			InitExplorer();
			UpdateProjectTools();
			RenderSettings();
			RenderBatchButtons();
			UpdateStatus();

			// 起動時に開くプロジェクト。引数で指定があれば優先し、なければ前回のもの。
			var restore = startupProject ?? (System.IO.File.Exists(appState.LastProject ?? "") ? appState.LastProject : null);
			if (restore != null)
			{
				OpenProject(restore);
			}
			ready = true;
		}

		/// <summary>2つ目の起動から引数を受け取った。.upp のダブルクリックなど。</summary>
		public void OnSecondInstance(string[] args)
		{
			if (WindowState == WindowState.Minimized)
			{
				WindowState = WindowState.Normal;
			}
			Activate();
			var path = ProjectPaths.FromArgs(args);
			if (path != null)
			{
				OpenProject(path);
			}
		}

		/* ウィンドウの位置と大きさ。state.json に保存する。 */

		void RestorePlacement()
		{
			var placement = appState.Window;
			if (placement == null || placement.Width < MinWidth || placement.Height < MinHeight)
			{
				WindowStartupLocation = WindowStartupLocation.CenterScreen;
				return;
			}
			// 前回のモニターが外れていたら、見えない場所に出さない。
			var left = SystemParameters.VirtualScreenLeft;
			var top = SystemParameters.VirtualScreenTop;
			var right = left + SystemParameters.VirtualScreenWidth;
			var bottom = top + SystemParameters.VirtualScreenHeight;
			var visible = placement.Left + 100 < right && placement.Left + placement.Width - 100 > left
				&& placement.Top >= top - 10 && placement.Top + 30 < bottom;
			if (!visible)
			{
				WindowStartupLocation = WindowStartupLocation.CenterScreen;
				Width = placement.Width;
				Height = placement.Height;
				return;
			}
			WindowStartupLocation = WindowStartupLocation.Manual;
			Left = placement.Left;
			Top = placement.Top;
			Width = placement.Width;
			Height = placement.Height;
			if (placement.Maximized)
			{
				WindowState = WindowState.Maximized;
			}
		}

		void SavePlacement()
		{
			var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
			if (bounds.IsEmpty)
			{
				return;
			}
			appState.Window = new WindowPlacement
			{
				Left = bounds.Left,
				Top = bounds.Top,
				Width = bounds.Width,
				Height = bounds.Height,
				Maximized = WindowState == WindowState.Maximized,
			};
		}

		void SaveAppState()
		{
			try
			{
				appState.Save();
			}
			catch (Exception e)
			{
				Toast(e.Message);
			}
		}

		void Window_Closing(object sender, CancelEventArgs e)
		{
			SavePlacement();
			try
			{
				appState.Save();
			}
			catch (Exception)
			{
				// 閉じるときは知らせる先がない。次回は前回の位置にならないだけ。
			}
			DisposeWatcher();
			// ツールを閉じたあとにビルドが裏で走り続けないようにする。
			if (job != null && !job.Finished)
			{
				Job.KillTree(job.ProcessId, true);
			}
		}

		void Window_Activated(object sender, EventArgs e)
		{
			// 外でファイルが増減しても、ウィンドウに戻れば反映される。
			if (ready && Tabs.SelectedItem == TabProjects)
			{
				RefreshProjects();
			}
			if (ready && Tabs.SelectedItem == TabExplorer)
			{
				RefreshExplorer();
			}
			if (ready && Tabs.SelectedItem == TabLogViewer)
			{
				RefreshLogFiles();
			}
			if (ready && Tabs.SelectedItem == TabRedirects)
			{
				RefreshRedirects();
			}
		}

		/* タイトルバー。標準のものは使わず、自前の TitleBar を出す。 */

		/// <summary>TitleBar の高さ。MainWindow.xaml の WindowChrome の CaptionHeight と TitleBar の Height と合わせる。</summary>
		const double CaptionHeight = 32;

		const int SmCxSizeFrame = 32;
		const int SmCySizeFrame = 33;
		const int SmCxPaddedBorder = 92;

		[DllImport("user32.dll")]
		static extern int GetSystemMetrics(int index);

		void Window_StateChanged(object sender, EventArgs e)
		{
			UpdateMaximizedMargin();
		}

		/// <summary>
		/// 最大化すると、ウィンドウは枠の太さだけ画面の外にはみ出す。標準の枠がないと中身が切れるので、その分だけ内側に寄せる。
		/// つかんで動かせる高さも、はみ出した分だけ増やす。
		/// </summary>
		void UpdateMaximizedMargin()
		{
			var margin = new Thickness(0);
			var source = PresentationSource.FromVisual(this);
			if (WindowState == WindowState.Maximized && source?.CompositionTarget != null)
			{
				var toDip = source.CompositionTarget.TransformFromDevice;
				var x = (GetSystemMetrics(SmCxSizeFrame) + GetSystemMetrics(SmCxPaddedBorder)) * toDip.M11;
				var y = (GetSystemMetrics(SmCySizeFrame) + GetSystemMetrics(SmCxPaddedBorder)) * toDip.M22;
				margin = new Thickness(x, y, x, y);
			}
			RootGrid.Margin = margin;
			var maximized = WindowState == WindowState.Maximized;
			MaximizeButton.Content = maximized ? "\uE923" : "\uE922";
			MaximizeButton.ToolTip = maximized ? "元に戻す" : "最大化";
			var chrome = WindowChrome.GetWindowChrome(this);
			if (chrome != null)
			{
				chrome.CaptionHeight = CaptionHeight + margin.Top;
			}
			// CaptionHeight を変えると WindowChrome が枠を整え直すので、そのあとで付け直す。
			Dispatcher.BeginInvoke(new Action(ApplyFrameLook), DispatcherPriority.Loaded);
		}

		/* 枠の見た目。GlassFrameThickness は 0(0 以外だと WPF が ClearType を切る)。
			この状態で Windows 11 の角丸(DWMWA_WINDOW_CORNER_PREFERENCE)を指定すると、角丸と影が付き、ClearType も保たれる(実機で確認)。
			描画先の背景を不透明に塗るのは、GlassFrameThickness が 0 以外だったころの名残。今の組み合わせで確認したので残している。
			Windows 10 では角丸の指定が効かないので、影は出ない。 */

		[DllImport("dwmapi.dll")]
		static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

		const int WmDwmCompositionChanged = 0x031E;
		const int DwmwaWindowCornerPreference = 33;
		const int DwmwcpRound = 2;

		void ApplyFrameLook()
		{
			var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
			if (hwnd == IntPtr.Zero)
			{
				return;
			}
			var source = System.Windows.Interop.HwndSource.FromHwnd(hwnd);
			if (source?.CompositionTarget != null)
			{
				source.CompositionTarget.BackgroundColor = ((SolidColorBrush)FindResource("CanvasBrush")).Color;
			}
			// Windows 11 の角丸。Windows 10 では何も起きない(エラーを返すだけ)。
			var corner = DwmwcpRound;
			try
			{
				DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref corner, sizeof(int));
			}
			catch (DllNotFoundException)
			{
			}
			catch (EntryPointNotFoundException)
			{
			}
		}

		/* ライトとダークの切り替え。state.json の theme に保存する。 */

		void ThemeButton_Click(object sender, RoutedEventArgs e)
		{
			Theme.Apply(!Theme.IsDark);
			UpdateThemeButton();
			// 描画先の背景は色をコードで入れているので、入れ直す。
			ApplyFrameLook();
			appState.Theme = Theme.IsDark ? "dark" : "light";
			SaveAppState();
		}

		/// <summary>押すと切り替わる先を出す。ライトのときは月、ダークのときは太陽。</summary>
		void UpdateThemeButton()
		{
			ThemeButton.Content = Theme.IsDark ? "\uE706" : "\uE708";
			ThemeButton.ToolTip = Theme.IsDark ? "ライトモードにする" : "ダークモードにする";
		}

		void CaptionMinimize_Click(object sender, RoutedEventArgs e)
		{
			SystemCommands.MinimizeWindow(this);
		}

		void CaptionMaximize_Click(object sender, RoutedEventArgs e)
		{
			if (WindowState == WindowState.Maximized)
			{
				SystemCommands.RestoreWindow(this);
			}
			else
			{
				SystemCommands.MaximizeWindow(this);
			}
		}

		void CaptionClose_Click(object sender, RoutedEventArgs e)
		{
			SystemCommands.CloseWindow(this);
		}

		/// <summary>アイコンのクリックで、標準のタイトルバーと同じウィンドウのメニューを出す。</summary>
		void CaptionIcon_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
		{
			var icon = (FrameworkElement)sender;
			var source = PresentationSource.FromVisual(this);
			if (source?.CompositionTarget == null)
			{
				return;
			}
			// ShowSystemMenu は論理ピクセルの画面座標を受け取る。
			var point = source.CompositionTarget.TransformFromDevice.Transform(icon.PointToScreen(new Point(0, icon.ActualHeight)));
			SystemCommands.ShowSystemMenu(this, point);
			e.Handled = true;
		}

		/* 機能タブ */

		TabItem[] AllTabs => new[] { TabProjects, TabExplorer, TabSettings, TabLog, TabLogViewer, TabRedirects };

		void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			// 中の一覧の SelectionChanged もここまで上がってくるので、タブ自身の変更だけを扱う。
			if (!ready || e.OriginalSource != Tabs)
			{
				return;
			}
			OnLogViewerShown(Tabs.SelectedItem == TabLogViewer);
			if (Tabs.SelectedItem == TabProjects)
			{
				RefreshProjects();
			}
			else if (Tabs.SelectedItem == TabExplorer)
			{
				// 監視の通知はエクスプローラタブにいる間しか処理しないので、開いたときに読み直す。
				RefreshExplorer();
			}
			else if (Tabs.SelectedItem == TabRedirects)
			{
				RefreshRedirects();
			}
			else if (Tabs.SelectedItem == TabLog)
			{
				RenderLogHint();
				if (follow)
				{
					Dispatcher.BeginInvoke(new Action(ScrollLogToEnd), DispatcherPriority.Loaded);
				}
			}
		}

		void ShowTab(TabItem tab)
		{
			Tabs.SelectedItem = tab;
		}

		List<string> TabOrder()
		{
			return Tabs.Items.OfType<TabItem>().Select(tab => tab.Uid).ToList();
		}

		void ApplyTabOrder(List<string> order)
		{
			if (order == null || order.Count == 0)
			{
				return;
			}
			var tabs = AllTabs.ToList();
			var sorted = new List<TabItem>();
			foreach (var name in order)
			{
				var tab = tabs.FirstOrDefault(item => item.Uid == name);
				if (tab != null && !sorted.Contains(tab))
				{
					sorted.Add(tab);
				}
			}
			// 保存されていないタブ(新しく増えたもの)は後ろに置く。
			sorted.AddRange(tabs.Where(tab => !sorted.Contains(tab)));
			Tabs.Items.Clear();
			foreach (var tab in sorted)
			{
				Tabs.Items.Add(tab);
			}
		}

		/* タブの並べ替え。見出しを左右にドラッグする。 */

		TabItem dragTab;
		Point dragStart;
		bool dragging;
		List<string> dragOrder;

		static T FindAncestor<T>(DependencyObject element) where T : DependencyObject
		{
			while (element != null && !(element is T))
			{
				element = element is Visual || element is System.Windows.Media.Media3D.Visual3D
					? VisualTreeHelper.GetParent(element)
					: LogicalTreeHelper.GetParent(element);
			}
			return element as T;
		}

		void Tabs_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
		{
			var tab = FindAncestor<TabItem>(e.OriginalSource as DependencyObject);
			// 中身(ページ)の中のクリックは対象外。見出しの中だけ。
			if (tab == null || !Tabs.Items.Contains(tab) || !tab.IsMouseOver)
			{
				dragTab = null;
				return;
			}
			dragTab = tab;
			dragStart = e.GetPosition(Tabs);
			dragging = false;
			dragOrder = TabOrder();
		}

		void Tabs_PreviewMouseMove(object sender, MouseEventArgs e)
		{
			if (dragTab == null || e.LeftButton != MouseButtonState.Pressed)
			{
				return;
			}
			var position = e.GetPosition(Tabs);
			if (!dragging)
			{
				if (Math.Abs(position.X - dragStart.X) < DragThreshold)
				{
					return;
				}
				dragging = true;
				Mouse.Capture(Tabs, CaptureMode.SubTree);
				dragTab.Opacity = 0.6;
				Tabs.Cursor = Cursors.SizeWE;
			}
			MoveDraggedTab(position.X);
		}

		double TabCenter(TabItem tab)
		{
			return tab.TranslatePoint(new Point(tab.ActualWidth / 2, 0), Tabs).X;
		}

		/// <summary>隣の見出しの中央を越えたら入れ替える。選ばれているタブはそのまま。</summary>
		void MoveDraggedTab(double x)
		{
			var selected = Tabs.SelectedItem;
			var moved = false;
			while (true)
			{
				var index = Tabs.Items.IndexOf(dragTab);
				if (index + 1 < Tabs.Items.Count && x > TabCenter((TabItem)Tabs.Items[index + 1]))
				{
					var next = Tabs.Items[index + 1];
					Tabs.Items.RemoveAt(index + 1);
					Tabs.Items.Insert(index, next);
				}
				else if (index > 0 && x < TabCenter((TabItem)Tabs.Items[index - 1]))
				{
					var previous = Tabs.Items[index - 1];
					Tabs.Items.RemoveAt(index - 1);
					Tabs.Items.Insert(index, previous);
				}
				else
				{
					break;
				}
				moved = true;
				// 入れ替えた見出しの位置を測り直す。
				Tabs.UpdateLayout();
			}
			if (moved && Tabs.SelectedItem != selected)
			{
				Tabs.SelectedItem = selected;
			}
		}

		void Tabs_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
		{
			if (dragging)
			{
				e.Handled = true;
			}
			FinishTabDrag();
		}

		void Tabs_LostMouseCapture(object sender, MouseEventArgs e)
		{
			if (dragging && Mouse.Captured != Tabs)
			{
				FinishTabDrag();
			}
		}

		void FinishTabDrag()
		{
			var wasDragging = dragging;
			var tab = dragTab;
			dragTab = null;
			dragging = false;
			if (!wasDragging)
			{
				return;
			}
			tab.Opacity = 1;
			Tabs.ClearValue(CursorProperty);
			if (Mouse.Captured == Tabs)
			{
				Tabs.ReleaseMouseCapture();
			}
			var order = TabOrder();
			if (!order.SequenceEqual(dragOrder))
			{
				appState.TabOrder = order;
				SaveAppState();
			}
		}

		/* ボタンが収まらないときは、マウスホイールでツールバーを横に送る */

		void Toolbar_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
		{
			var scroll = (ScrollViewer)sender;
			if (scroll.ScrollableWidth > 0)
			{
				scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta / 2.0);
				e.Handled = true;
			}
		}

		/* 通知 */

		void Toast(string message, bool info = false)
		{
			ToastText.Text = message;
			// 表示中に配色を切り替えても追従するように、リソースへの参照で入れる。
			ToastBorder.SetResourceReference(Border.BackgroundProperty, info ? "SelectedBrush" : "ErrorBgBrush");
			ToastBorder.SetResourceReference(Border.BorderBrushProperty, info ? "AccentBrush" : "ErrorBrush");
			ToastBorder.Visibility = Visibility.Visible;
			toastTimer.Stop();
			toastTimer.Start();
		}

		void HideToast()
		{
			toastTimer.Stop();
			ToastBorder.Visibility = Visibility.Collapsed;
		}

		void ToastBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
		{
			HideToast();
		}

		/* .uproject のドロップ。プロジェクト一覧タブでは一覧に追加し、ほかのタブでは開く。 */

		static string[] DroppedFiles(DragEventArgs e)
		{
			return e.Data.GetDataPresent(DataFormats.FileDrop) ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;
		}

		void Window_DragOver(object sender, DragEventArgs e)
		{
			var files = DroppedFiles(e);
			e.Effects = files != null && files.Any(ProjectPaths.IsProjectFile) ? DragDropEffects.Copy : DragDropEffects.None;
			e.Handled = true;
		}

		void Window_Drop(object sender, DragEventArgs e)
		{
			var files = DroppedFiles(e);
			if (files == null)
			{
				return;
			}
			e.Handled = true;
			if (Tabs.SelectedItem == TabProjects)
			{
				AddProjects(files);
				return;
			}
			var path = files.FirstOrDefault(ProjectPaths.IsProjectFile);
			if (path != null)
			{
				OpenProject(path);
			}
			else
			{
				Toast(".uproject ファイルをドロップしてください。");
			}
		}
	}
}
