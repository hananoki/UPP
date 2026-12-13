using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using UPP.Core;

namespace UPP
{
	/// <summary>
	/// プロジェクトエクスプローラの右クリックメニュー(このツールのものとシェルのもの)と、
	/// ウィンドウのフック(IContextMenu2/3 へメニューのメッセージを渡す)。
	/// 削除などは MainWindow.FileOps.cs、D&D は MainWindow.DragDrop.cs、
	/// モジュールとクラスの名前の変更の流れは MainWindow.Refactor.cs。
	/// </summary>
	public partial class MainWindow
	{
		IntPtr WindowHandle => new WindowInteropHelper(this).Handle;

		protected override void OnSourceInitialized(EventArgs e)
		{
			base.OnSourceInitialized(e);
			// 右クリックメニューの「送る」などのサブメニューは、このウィンドウに届くメッセージで中身を作る。
			HwndSource.FromHwnd(WindowHandle)?.AddHook(WindowHook);
			// 前回最大化で終えたときは、ここで初めてはみ出す分を測れる。
			UpdateMaximizedMargin();
			// 枠の見た目(MainWindow.xaml.cs)。WindowChrome が枠を整えたあとに呼ぶ。
			Dispatcher.BeginInvoke(new Action(ApplyFrameLook), DispatcherPriority.Loaded);
		}

		IntPtr WindowHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
		{
			if (message == WmDwmCompositionChanged)
			{
				Dispatcher.BeginInvoke(new Action(ApplyFrameLook), DispatcherPriority.Loaded);
			}
			if (ShellMenu.HandleMessage(message, wParam, lParam, out var result))
			{
				handled = true;
				return result;
			}
			return IntPtr.Zero;
		}

		string FullPath(string relative)
		{
			return FileTree.Resolve(ProjectDir, relative);
		}

		string[] SelectedFilePaths()
		{
			var dir = listPath;
			return SelectedFileRows().Select(row => FullPath(FileTree.Join(dir, row.Name))).ToArray();
		}

		static bool IsVerb(string verb, string name)
		{
			return string.Equals(verb, name, StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>要素の左下(物理ピクセル)。キーで開くメニューの位置。要素がなければ relativeTo の左上。</summary>
		static (int X, int Y) MenuPointBelow(FrameworkElement element, FrameworkElement relativeTo)
		{
			var point = element != null && element.IsVisible
				? element.PointToScreen(new Point(0, element.ActualHeight))
				: relativeTo.PointToScreen(new Point(0, 0));
			return ((int)point.X, (int)point.Y);
		}

		/* 右クリックメニュー */

		void ShowShellMenu(IList<string> paths, int x, int y, bool canRename, Func<string, bool> intercept)
		{
			var modifiers = Keyboard.Modifiers;
			try
			{
				ShellMenu.Show(WindowHandle, paths, x, y, canRename,
					(modifiers & ModifierKeys.Shift) != 0, (modifiers & ModifierKeys.Control) != 0, intercept);
			}
			catch (Exception error)
			{
				Toast(error.Message);
			}
		}

		/* このツールのメニュー(普通の右クリック)。Shift を押しながらの右クリックはシェルのメニュー。 */

		/// <summary>
		/// シェルのメニューを出すか。マウスは Shift を押しながら。キーは Shift+アプリケーションキー
		/// (Shift+F10 は普通の右クリックと同じ扱いなので、このツールのメニュー)。
		/// </summary>
		static bool WantsShellMenu(bool keyboard)
		{
			if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0)
			{
				return false;
			}
			return !keyboard || !Keyboard.IsKeyDown(Key.F10);
		}

		static MenuItem ToolMenuItem(string header, Action action)
		{
			var item = new MenuItem { Header = header };
			item.Click += (sender, e) => action();
			return item;
		}

		/// <summary>anchor があればその下(キーで開いたとき)、なければマウスの位置に出す。</summary>
		static void OpenToolMenu(ContextMenu menu, UIElement target, FrameworkElement anchor, Action closed)
		{
			if (anchor != null && anchor.IsVisible)
			{
				menu.PlacementTarget = anchor;
				menu.Placement = PlacementMode.Bottom;
			}
			else
			{
				menu.PlacementTarget = target;
				menu.Placement = PlacementMode.MousePoint;
			}
			if (closed != null)
			{
				menu.Closed += (sender, e) => closed();
			}
			menu.IsOpen = true;
		}

		/// <summary>一覧の項目のメニュー。</summary>
		void ShowFileToolMenu(List<FileRow> rows, FrameworkElement anchor)
		{
			var dir = listPath;
			var menu = new ContextMenu();
			menu.Items.Add(ToolMenuItem("エクスプローラーで開く", () => OpenFilesInExplorer(dir, rows)));
			menu.Items.Add(DeleteMenuItem(() => SelectedFilePaths()));
			if (rows.Count == 1 && rows[0].IsDir)
			{
				AddModuleItems(menu, FileTree.Join(dir, rows[0].Name));
			}
			else if (rows.Count == 1)
			{
				AddClassItems(menu, FileTree.Join(dir, rows[0].Name));
			}
			OpenToolMenu(menu, FileList, anchor, null);
		}

		/// <summary>フォルダ1つならそのフォルダを開く。ほかは表示中のフォルダを開いて項目を選ぶ。</summary>
		void OpenFilesInExplorer(string dir, List<FileRow> rows)
		{
			RunAction(() =>
			{
				if (rows.Count == 1 && rows[0].IsDir)
				{
					Shell.Open(FullPath(FileTree.Join(dir, rows[0].Name)));
					return;
				}
				Shell.SelectInExplorer(FullPath(dir), rows.Select(row => FullPath(FileTree.Join(dir, row.Name))).ToList());
			});
		}

		/// <summary>ツリーの行のメニュー。出している間は対象の行を薄く強調する。</summary>
		void ShowTreeToolMenu(TreeRow row, FrameworkElement anchor)
		{
			var key = row.Key;
			var isProject = row.IsProject;
			var filePath = row.IsFile ? row.FilePath : null;
			var projectFile = project;
			var menu = new ContextMenu();
			menu.Items.Add(ToolMenuItem("エクスプローラーで開く", () => RunAction(() =>
			{
				// .uproject とファイル(.code-workspace)の行は、プロジェクトのフォルダを開いてそのファイルを選ぶ。
				if (isProject || filePath != null)
				{
					var file = filePath ?? projectFile;
					Shell.SelectInExplorer(Path.GetDirectoryName(file), new[] { file });
				}
				else
				{
					Shell.Open(FullPath(key));
				}
			})));
			// 削除は Delete キーと同じく、フォルダの行だけ(.uproject とファイルの行は消さない)。
			if (!isProject && filePath == null)
			{
				menu.Items.Add(DeleteMenuItem(() => new[] { FileTree.Resolve(ProjectDir, key) }));
			}
			// .uproject の行はプロジェクトのフォルダとして探す。ファイルの行にはモジュールの項目を出さない。
			if (filePath == null)
			{
				AddModuleItems(menu, isProject ? "" : key);
			}
			row.IsDropTarget = true;
			OpenToolMenu(menu, FolderTree, anchor, () => row.IsDropTarget = false);
		}

		/// <summary>
		/// 一覧の右クリックとキー(アプリケーションキー、Shift+F10)。項目の上ならこのツールのメニュー
		/// (Shift を押しながらならシェルのメニュー)、空いている所なら一覧の ContextMenu(新規作成、貼り付けなど)を出す。
		/// </summary>
		void FileList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
		{
			if (project == null)
			{
				e.Handled = true;
				return;
			}
			var source = e.OriginalSource as DependencyObject;
			// スクロールバーは自分のメニューを出す。見出しの行では何も出さない。
			if (FindAncestor<ScrollBar>(source) != null)
			{
				return;
			}
			if (FindAncestor<GridViewColumnHeader>(source) != null)
			{
				e.Handled = true;
				return;
			}
			var keyboard = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
			var item = keyboard ? null : FindAncestor<ListViewItem>(source);
			if (!keyboard && item == null)
			{
				FileList.UnselectAll();
				return;
			}
			if (item != null && !item.IsSelected)
			{
				FileList.SelectedItem = item.DataContext;
			}
			var rows = SelectedFileRows();
			if (rows.Count == 0)
			{
				return;
			}
			e.Handled = true;
			FrameworkElement anchor = null;
			if (keyboard)
			{
				var focused = Keyboard.FocusedElement as ListViewItem;
				anchor = focused != null && focused.IsSelected
					? focused
					: FileList.ItemContainerGenerator.ContainerFromItem(rows[0]) as FrameworkElement;
			}
			if (!WantsShellMenu(keyboard))
			{
				ShowFileToolMenu(rows, anchor);
				return;
			}
			int x;
			int y;
			if (keyboard)
			{
				(x, y) = MenuPointBelow(anchor, FileList);
			}
			else
			{
				ShellMenu.GetCursor(out x, out y);
			}
			ShowFileMenu(rows, x, y);
		}

		void ShowFileMenu(List<FileRow> rows, int x, int y)
		{
			var dir = listPath;
			var paths = rows.Select(row => FullPath(FileTree.Join(dir, row.Name))).ToList();
			ShowShellMenu(paths, x, y, rows.Count == 1, verb =>
			{
				// フォルダの「開く」は新しいウィンドウではなく、この一覧で開く。
				if (IsVerb(verb, "open") && rows.Count == 1 && rows[0].IsDir)
				{
					NavigateTo(FileTree.Join(dir, rows[0].Name), null);
					return true;
				}
				// 名前の変更はメニューを出した側が行う決まり。
				if (IsVerb(verb, "rename") && rows.Count == 1)
				{
					RenameItem(dir, rows[0].Name, rows[0].IsDir);
					return true;
				}
				return false;
			});
		}

		/// <summary>ツリーの右クリックでは行を選ばない(選ぶと一覧が切り替わる)。メニューはボタンを離したときに出す。</summary>
		void FolderTree_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
		{
			if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) != null)
			{
				e.Handled = true;
			}
		}

		void FolderTree_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
		{
			if (project != null && FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext is TreeRow row)
			{
				e.Handled = true;
				if (!WantsShellMenu(false))
				{
					ShowTreeToolMenu(row, null);
					return;
				}
				ShellMenu.GetCursor(out var x, out var y);
				ShowTreeMenu(row, x, y);
			}
		}

		/// <summary>.uproject の行はファイルのメニュー(Generate Visual Studio project files など)、フォルダはフォルダのメニュー。</summary>
		void ShowTreeMenu(TreeRow row, int x, int y)
		{
			// メニューを出している間は、対象の行を薄く強調する。
			row.IsDropTarget = true;
			try
			{
				if (row.IsProject || row.IsFile)
				{
					ShowShellMenu(new[] { row.IsFile ? row.FilePath : project }, x, y, false, null);
					return;
				}
				var key = row.Key;
				ShowShellMenu(new[] { FullPath(key) }, x, y, true, verb =>
				{
					if (IsVerb(verb, "open"))
					{
						SelectTreeItem(key);
						return true;
					}
					if (IsVerb(verb, "rename"))
					{
						RenameItem(FileTree.Parent(key), FileTree.BaseName(key), true);
						return true;
					}
					return false;
				});
			}
			finally
			{
				row.IsDropTarget = false;
			}
		}

		/* 一覧の空いている所のメニュー */

		void FileBackgroundMenu_Opened(object sender, RoutedEventArgs e)
		{
			UpdateNewModule();
			BgPasteItem.IsEnabled = FileClipboard.HasFiles();
		}

		void PasteItem_Click(object sender, RoutedEventArgs e)
		{
			Paste();
		}

		void RefreshItem_Click(object sender, RoutedEventArgs e)
		{
			RefreshExplorer();
		}

		void OpenInExplorerItem_Click(object sender, RoutedEventArgs e)
		{
			RunAction(() => Shell.Open(FullPath(listPath)));
		}

		void FolderPropertiesItem_Click(object sender, RoutedEventArgs e)
		{
			RunAction(() => Shell.ShowProperties(this, FullPath(listPath)));
		}
	}
}
