using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using UPP.Core;

namespace UPP
{
	/// <summary>
	/// プロジェクトエクスプローラのツリー(字下げした平らな ListBox)。開閉、選択、キー操作、ツリーの幅。
	/// </summary>
	public partial class MainWindow
	{
		TreeRow TreeRowFor(string key, bool isProject)
		{
			if (!treeRowCache.TryGetValue(key, out var row))
			{
				row = new TreeRow(key, isProject);
			}
			return row;
		}

		List<TreeRow> BuildTreeRows()
		{
			var rows = new List<TreeRow>();
			if (project == null)
			{
				return rows;
			}
			var projectRow = TreeRowFor(TreeRow.ProjectKey, true);
			projectRow.Name = Path.GetFileName(project);
			projectRow.Level = 1;
			projectRow.ToolTip = project;
			projectRow.Icon = ShellIcons.Get(project, false);
			rows.Add(projectRow);

			// .uproject と同じ所の .code-workspace。
			if (folderCache.TryGetValue("", out var rootFiles))
			{
				foreach (var entry in rootFiles.Where(IsTreeFile).OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
				{
					var key = TreeRow.FileKey(entry.Name);
					var path = TreeFilePath(key);
					var row = TreeRowFor(key, false);
					row.Name = entry.Name;
					row.Level = 1;
					row.HasChildren = false;
					row.Expanded = false;
					row.ToolTip = path;
					row.FilePath = path;
					row.Icon = ShellIcons.Get(path, false);
					rows.Add(row);
				}
			}

			void Add(FileEntry entry, string dir, int level)
			{
				var path = FileTree.Join(dir, entry.Name);
				var isExpanded = expanded.Contains(path);
				var row = TreeRowFor(path, false);
				row.Name = entry.Name;
				row.Level = level;
				row.HasChildren = entry.HasChildren;
				row.Expanded = isExpanded;
				row.ToolTip = path;
				row.Icon = ShellIcons.Folder;
				rows.Add(row);
				if (isExpanded && folderCache.TryGetValue(path, out var children))
				{
					foreach (var child in children.Where(child => child.IsDir))
					{
						Add(child, path, level + 1);
					}
				}
			}

			if (folderCache.TryGetValue("", out var root))
			{
				foreach (var name in TreeRoots)
				{
					var entry = root.FirstOrDefault(item => item.IsDir && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
					if (entry != null)
					{
						Add(entry, "", 1);
					}
				}
			}
			return rows;
		}

		static bool IsTreeFile(FileEntry entry)
		{
			return !entry.IsDir && TreeFileExtensions.Any(extension => entry.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
		}

		/// <summary>ファイルの行(.code-workspace)の Key からフルパス。</summary>
		string TreeFilePath(string key)
		{
			return Path.Combine(ProjectDir, key.Substring(TreeRow.FileKeyPrefix.Length));
		}

		/// <summary>ファイルの行(.code-workspace)を関連付けで開く(VS Code が起動する)。</summary>
		void OpenTreeFile(TreeRow row)
		{
			var path = row.FilePath;
			RunAction(() => Shell.Open(path));
		}

		void RenderTree(bool reveal = false)
		{
			var rows = BuildTreeRows();
			treeRowCache = rows.ToDictionary(row => row.Key, StringComparer.OrdinalIgnoreCase);
			syncingTree = true;
			try
			{
				RowBase.Sync(treeRows, rows);
				FolderTree.SelectedItem = treeSelected != null && treeRowCache.TryGetValue(treeSelected, out var selected) ? selected : null;
			}
			finally
			{
				syncingTree = false;
			}
			if (reveal && FolderTree.SelectedItem != null)
			{
				FolderTree.ScrollIntoView(FolderTree.SelectedItem);
			}
		}

		void SelectTreeItem(string key)
		{
			treeSelected = key;
			RenderTree(true);
			if (TreeRow.IsFileKey(key))
			{
				// ファイルの行は、プロジェクトのフォルダを出してそのファイルを選ぶ。
				ShowFolder("", key.Substring(TreeRow.FileKeyPrefix.Length));
				return;
			}
			ShowFolder(key == TreeRow.ProjectKey ? "" : key, null);
		}

		async void SetExpanded(string key, bool expand)
		{
			if (key == TreeRow.ProjectKey || TreeRow.IsFileKey(key) || expand == expanded.Contains(key))
			{
				return;
			}
			if (!expand)
			{
				expanded.Remove(key);
				// 閉じたフォルダの中を選んでいたら、閉じたフォルダを選び直す。
				if (treeSelected != null && treeSelected.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase))
				{
					SelectTreeItem(key);
				}
				RenderTree();
				return;
			}
			expanded.Add(key);
			RenderTree();
			if (!folderCache.ContainsKey(key))
			{
				var generation = explorerGeneration;
				try
				{
					var entries = await ListFolderAsync(key);
					if (generation == explorerGeneration)
					{
						folderCache[key] = entries;
					}
				}
				catch (Exception e)
				{
					expanded.Remove(key);
					Toast(e.Message);
				}
				if (generation == explorerGeneration)
				{
					RenderTree();
				}
			}
		}

		void FolderTree_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			e.Handled = true;
			if (syncingTree)
			{
				return;
			}
			if (FolderTree.SelectedItem is TreeRow row && row.Key != treeSelected)
			{
				SelectTreeItem(row.Key);
			}
		}

		void TreeTwisty_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
		{
			if (((FrameworkElement)sender).DataContext is TreeRow row && row.HasChildren)
			{
				SetExpanded(row.Key, !row.Expanded);
			}
			// 開閉ボタンのクリックでは行を選ばない。
			e.Handled = true;
		}

		static bool IsInTwisty(DependencyObject element)
		{
			while (element != null && !(element is ListBoxItem))
			{
				if (element is FrameworkElement framework && framework.Tag as string == "Twisty")
				{
					return true;
				}
				element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
			}
			return false;
		}

		void FolderTree_MouseDoubleClick(object sender, MouseButtonEventArgs e)
		{
			var source = e.OriginalSource as DependencyObject;
			var item = FindAncestor<ListBoxItem>(source);
			if (item?.DataContext is TreeRow fileRow && fileRow.IsFile)
			{
				OpenTreeFile(fileRow);
				return;
			}
			if (item?.DataContext is TreeRow row && row.HasChildren && !IsInTwisty(source))
			{
				SetExpanded(row.Key, !row.Expanded);
			}
		}

		/// <summary>上下、Home、End は ListBox に任せる。左右で開閉と親子の移動。</summary>
		void FolderTree_PreviewKeyDown(object sender, KeyEventArgs e)
		{
			var index = treeRows.ToList().FindIndex(row => row.Key == treeSelected);
			var item = index >= 0 ? treeRows[index] : null;
			switch (e.Key)
			{
				case Key.Right:
					if (item != null && item.HasChildren)
					{
						if (item.Expanded)
						{
							if (index + 1 < treeRows.Count)
							{
								SelectTreeItem(treeRows[index + 1].Key);
							}
						}
						else
						{
							SetExpanded(item.Key, true);
						}
					}
					break;
				case Key.Left:
					if (item != null && item.Expanded)
					{
						SetExpanded(item.Key, false);
					}
					else if (item != null && item.Level > 1)
					{
						SelectTreeItem(FileTree.Parent(item.Key));
					}
					break;
				case Key.Enter:
					if (item != null && item.IsFile)
					{
						OpenTreeFile(item);
					}
					else if (item != null && item.HasChildren)
					{
						SetExpanded(item.Key, !item.Expanded);
					}
					break;
				default:
					if (!HandleTreeCommandKey(e, item))
					{
						return;
					}
					break;
			}
			e.Handled = true;
			FocusTreeSelection();
		}

		/// <summary>ツリーの削除、名前の変更、コピーと貼り付け、右クリックメニューのキー。.uproject とファイル(.code-workspace)の行はメニューだけ。</summary>
		bool HandleTreeCommandKey(KeyEventArgs e, TreeRow item)
		{
			if (project == null)
			{
				return false;
			}
			var modifiers = Keyboard.Modifiers;
			var folder = item != null && !item.IsProject && !item.IsFile ? item.Key : null;
			switch (e.Key)
			{
				case Key.Apps:
				case Key.System when e.SystemKey == Key.F10 && modifiers == ModifierKeys.Shift:
					if (item != null)
					{
						var container = FolderTree.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;
						// Shift+アプリケーションキーはシェルのメニュー。ほかはこのツールのメニュー。
						if (e.Key == Key.Apps && (modifiers & ModifierKeys.Shift) != 0)
						{
							var point = MenuPointBelow(container, FolderTree);
							ShowTreeMenu(item, point.X, point.Y);
						}
						else
						{
							// このあと行にフォーカスを戻すので、メニューはその後で開く(先に開くとフォーカスを取られる)。
							Dispatcher.BeginInvoke(new Action(() => ShowTreeToolMenu(item, container)), DispatcherPriority.Input);
						}
					}
					return true;
				case Key.Delete when modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift:
					if (folder != null)
					{
						DeletePaths(new[] { FileTree.Resolve(ProjectDir, folder) }, modifiers == ModifierKeys.Shift);
					}
					return true;
				case Key.F2 when modifiers == ModifierKeys.None:
					if (folder != null)
					{
						RenameItem(FileTree.Parent(folder), FileTree.BaseName(folder), true);
					}
					return true;
				case Key.F5 when modifiers == ModifierKeys.None:
					RefreshExplorer();
					return true;
				case Key.C when modifiers == ModifierKeys.Control:
				case Key.X when modifiers == ModifierKeys.Control:
					if (folder != null)
					{
						CopyToClipboard(new[] { FileTree.Resolve(ProjectDir, folder) }, e.Key == Key.X);
					}
					return true;
				case Key.V when modifiers == ModifierKeys.Control:
					Paste();
					return true;
				default:
					return false;
			}
		}

		/// <summary>キー操作のあと、選んだ行にフォーカスを移す(次の上下キーがそこから動くように)。</summary>
		void FocusTreeSelection()
		{
			Dispatcher.BeginInvoke(new Action(() =>
			{
				if (FolderTree.SelectedItem != null && FolderTree.ItemContainerGenerator.ContainerFromItem(FolderTree.SelectedItem) is ListBoxItem container)
				{
					container.Focus();
				}
			}), System.Windows.Threading.DispatcherPriority.Loaded);
		}

		void ExplorerSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
		{
			appState.ExplorerTreeWidth = Math.Round(TreeColumn.ActualWidth);
			SaveAppState();
		}
	}
}
