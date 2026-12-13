using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using UPP.Core;

namespace UPP
{
	/// <summary>
	/// プロジェクトエクスプローラの一覧。表示、フォルダの移動、選択、開く、キー操作。
	/// </summary>
	public partial class MainWindow
	{
		static string FormatDate(DateTime? time)
		{
			return time.HasValue ? time.Value.ToString("yyyy/MM/dd HH:mm:ss") : "";
		}

		void RenderFiles()
		{
			folderCache.TryGetValue(listPath, out var entries);
			var rows = new List<FileRow>();
			var cache = new Dictionary<string, FileRow>();
			var dir = project != null && entries != null ? FileTree.Resolve(ProjectDir, listPath) : null;
			foreach (var entry in entries ?? new List<FileEntry>())
			{
				var key = (entry.IsDir ? "d:" : "f:") + entry.Name;
				if (!fileRowCache.TryGetValue(key, out var row))
				{
					row = new FileRow(entry.Name, entry.IsDir);
				}
				row.Modified = FormatDate(entry.Modified);
				row.Icon = ShellIcons.Get(Path.Combine(dir, entry.Name), entry.IsDir);
				rows.Add(row);
				cache[key] = row;
			}
			fileRowCache = cache;
			syncingFiles = true;
			try
			{
				RowBase.Sync(fileRows, rows);
				foreach (var row in FileList.SelectedItems.Cast<FileRow>().ToList())
				{
					if (!listSelection.Contains(row.Name))
					{
						FileList.SelectedItems.Remove(row);
					}
				}
				foreach (var row in rows)
				{
					if (listSelection.Contains(row.Name) && !FileList.SelectedItems.Contains(row))
					{
						FileList.SelectedItems.Add(row);
					}
				}
			}
			finally
			{
				syncingFiles = false;
			}

			string message = null;
			if (project == null)
			{
				message = ".uproject をこのウィンドウにドロップしてください。";
			}
			else if (listError != null)
			{
				message = listError;
			}
			else if (entries != null && entries.Count == 0)
			{
				message = "空のフォルダです。";
			}
			FilesEmpty.Text = message ?? "";
			FilesEmpty.Visibility = message != null ? Visibility.Visible : Visibility.Collapsed;

			if (project != null)
			{
				var root = ProjectDir;
				FilePathText.Text = listPath.Length > 0 ? FileTree.BaseName(root) + "\\" + listPath : FileTree.BaseName(root);
				FilePathText.ToolTip = listPath.Length > 0 ? root + "\\" + listPath : root;
			}
			else
			{
				FilePathText.Text = "";
				FilePathText.ToolTip = null;
			}
		}

		void RevealListSelection()
		{
			if (FileList.SelectedItem != null)
			{
				FileList.ScrollIntoView(FileList.SelectedItem);
			}
		}

		async void ShowFolder(string path, string selectName)
		{
			listPath = path;
			SetListSelection(selectName);
			listError = null;
			RenderFiles();
			var generation = explorerGeneration;
			try
			{
				var entries = await ListFolderAsync(path);
				if (generation == explorerGeneration)
				{
					folderCache[path] = entries;
				}
			}
			catch (Exception e)
			{
				if (generation == explorerGeneration && listPath == path)
				{
					listError = e.Message;
				}
			}
			if (generation == explorerGeneration && listPath == path)
			{
				// 読み直した中身がツリーにも出ている場合があるので、ツリーも描き直す。
				RenderTree();
				RenderFiles();
				RevealListSelection();
			}
		}

		/// <summary>一覧でフォルダを開いたとき。ツリーに出ているフォルダなら、ツリーも合わせる。</summary>
		async void NavigateTo(string path, string selectName)
		{
			var parts = path.Length > 0 ? path.Split('\\') : new string[0];
			if (IsTreePath(path))
			{
				var generation = explorerGeneration;
				for (var i = 1; i < parts.Length; i++)
				{
					var ancestor = string.Join("\\", parts.Take(i));
					expanded.Add(ancestor);
					if (!folderCache.ContainsKey(ancestor))
					{
						try
						{
							var entries = await ListFolderAsync(ancestor);
							if (generation != explorerGeneration)
							{
								return;
							}
							folderCache[ancestor] = entries;
						}
						catch (Exception)
						{
							expanded.Remove(ancestor);
						}
					}
				}
				treeSelected = path;
			}
			else
			{
				treeSelected = TreeKeyFor(path);
			}
			RenderTree(true);
			ShowFolder(path, selectName);
		}

		void OpenFileEntry(string name)
		{
			if (!folderCache.TryGetValue(listPath, out var entries))
			{
				return;
			}
			var entry = entries.FirstOrDefault(item => item.Name == name);
			if (entry == null)
			{
				return;
			}
			var path = FileTree.Join(listPath, name);
			if (entry.IsDir)
			{
				NavigateTo(path, null);
				return;
			}
			RunAction(() =>
			{
				var file = FileTree.Resolve(ProjectDir, path);
				if (!File.Exists(file) && !Directory.Exists(file))
				{
					throw new FileNotFoundException($"ファイルが見つかりません: {file}");
				}
				// ファイルは関連付けられたアプリで開く。
				Shell.Open(file);
			});
		}

		void SetListSelection(params string[] names)
		{
			listSelection.Clear();
			foreach (var name in names)
			{
				if (!string.IsNullOrEmpty(name))
				{
					listSelection.Add(name);
				}
			}
		}

		/// <summary>選んでいる行を、一覧の並び順で返す。</summary>
		List<FileRow> SelectedFileRows()
		{
			var selected = new HashSet<FileRow>(FileList.SelectedItems.Cast<FileRow>());
			return fileRows.Where(selected.Contains).ToList();
		}

		void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			e.Handled = true;
			if (!syncingFiles)
			{
				listSelection.Clear();
				foreach (FileRow row in FileList.SelectedItems)
				{
					listSelection.Add(row.Name);
				}
			}
		}

		/// <summary>Enter。1つならフォルダは中へ、ファイルは開く。複数ならファイルだけを開く。</summary>
		void OpenSelection()
		{
			var rows = SelectedFileRows();
			if (rows.Count == 1)
			{
				OpenFileEntry(rows[0].Name);
				return;
			}
			foreach (var row in rows.Where(row => !row.IsDir))
			{
				OpenFileEntry(row.Name);
			}
		}

		void FileList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
		{
			var item = FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject);
			if (item?.DataContext is FileRow row)
			{
				OpenFileEntry(row.Name);
			}
		}

		void GoUp()
		{
			if (listPath.Length > 0)
			{
				NavigateTo(FileTree.Parent(listPath), FileTree.BaseName(listPath));
			}
		}

		/// <summary>エクスプローラと同じキー。右クリックメニュー(アプリケーションキー、Shift+F10)は FileList_ContextMenuOpening。</summary>
		void FileList_PreviewKeyDown(object sender, KeyEventArgs e)
		{
			if (project == null)
			{
				return;
			}
			var modifiers = Keyboard.Modifiers;
			switch (e.Key)
			{
				case Key.Enter when modifiers == ModifierKeys.None:
					OpenSelection();
					break;
				case Key.Back when modifiers == ModifierKeys.None:
					GoUp();
					break;
				case Key.System when e.SystemKey == Key.Up && modifiers == ModifierKeys.Alt:
					GoUp();
					break;
				case Key.Delete when modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift:
					DeletePaths(SelectedFilePaths(), modifiers == ModifierKeys.Shift);
					break;
				case Key.F2 when modifiers == ModifierKeys.None:
					var rows = SelectedFileRows();
					if (rows.Count == 1)
					{
						RenameItem(listPath, rows[0].Name, rows[0].IsDir);
					}
					break;
				case Key.F5 when modifiers == ModifierKeys.None:
					RefreshExplorer();
					break;
				case Key.C when modifiers == ModifierKeys.Control:
					CopyToClipboard(SelectedFilePaths(), false);
					break;
				case Key.X when modifiers == ModifierKeys.Control:
					CopyToClipboard(SelectedFilePaths(), true);
					break;
				case Key.V when modifiers == ModifierKeys.Control:
					Paste();
					break;
				default:
					return;
			}
			e.Handled = true;
		}
	}
}
