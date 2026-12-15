using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using UPP.Core;

namespace UPP
{
	/// <summary>
	/// プロジェクトエクスプローラのファイルツリーと一覧、新規作成。
	/// パスは .uproject のあるフォルダからの相対パス(区切りは \、ルートは "")。
	/// </summary>
	public partial class MainWindow
	{
		const double DefaultTreeWidth = 240;
		/// <summary>ツリーに出す、プロジェクトの直下のフォルダの名前(.upp の treeFolders。「フォルダ」のメニューで選ぶ)。</summary>
		List<string> treeFolders = ProjectConfig.DefaultTreeFolders.ToList();
		/// <summary>.uproject の行の下に出す、.uproject と同じ所のファイルの拡張子。</summary>
		static readonly string[] TreeFileExtensions = { ".code-workspace" };

		/// <summary>プロジェクトを切り替えるたびに増やす。古い読み込みの結果は捨てる。</summary>
		int explorerGeneration;
		readonly Dictionary<string, List<FileEntry>> folderCache = new Dictionary<string, List<FileEntry>>(StringComparer.OrdinalIgnoreCase);
		readonly HashSet<string> expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		/// <summary>ツリーで選んでいる項目。ツリーにないフォルダ(Contentなど)を一覧で開いているときは null。</summary>
		string treeSelected = TreeRow.ProjectKey;
		string listPath = "";
		/// <summary>一覧で選んでいる項目の名前。読み直しても選択を保つ。</summary>
		readonly HashSet<string> listSelection = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		string listError;

		readonly ObservableCollection<TreeRow> treeRows = new ObservableCollection<TreeRow>();
		Dictionary<string, TreeRow> treeRowCache = new Dictionary<string, TreeRow>(StringComparer.OrdinalIgnoreCase);
		readonly ObservableCollection<FileRow> fileRows = new ObservableCollection<FileRow>();
		Dictionary<string, FileRow> fileRowCache = new Dictionary<string, FileRow>();
		/// <summary>画面の都合で選択を変えている間は、選択の変更を操作として扱わない。</summary>
		bool syncingTree;
		bool syncingFiles;

		FolderWatcher watcher;

		bool ExplorerVisible => Tabs.SelectedItem == TabExplorer;

		void InitExplorer()
		{
			FolderTree.ItemsSource = treeRows;
			FileList.ItemsSource = fileRows;
			if (appState.ExplorerTreeWidth >= TreeColumn.MinWidth)
			{
				TreeColumn.Width = new GridLength(appState.ExplorerTreeWidth);
			}
			RenderTree();
			RenderFiles();
		}

		void DisposeWatcher()
		{
			watcher?.Dispose();
			watcher = null;
		}

		/// <summary>プロジェクトを切り替えたら、読み込んだ内容を捨てて監視を張り直す。</summary>
		void ResetExplorer()
		{
			explorerGeneration++;
			folderCache.Clear();
			expanded.Clear();
			treeSelected = TreeRow.ProjectKey;
			listPath = "";
			listSelection.Clear();
			listError = null;
			treeRowCache = new Dictionary<string, TreeRow>(StringComparer.OrdinalIgnoreCase);
			fileRowCache = new Dictionary<string, FileRow>();
			treeRows.Clear();
			fileRows.Clear();
			DisposeWatcher();
			if (project != null)
			{
				try
				{
					watcher = new FolderWatcher(ProjectDir, Dispatcher, OnFolderChanged);
				}
				catch (Exception)
				{
					// 監視できなくても、タブを開いたときとウィンドウに戻ったときに読み直すので作業は止めない。
				}
			}
			RenderTree();
			RenderFiles();
			if (ExplorerVisible)
			{
				RefreshExplorer();
			}
		}

		Task<List<FileEntry>> ListFolderAsync(string path)
		{
			var dir = ProjectDir;
			// 中身の多いフォルダもあるので、画面を止めないよう別スレッドで読む。
			return Task.Run(() => FileTree.List(FileTree.Resolve(dir, path)));
		}

		sealed class FolderResult
		{
			public string Path;
			public List<FileEntry> Entries;
			public string Error;
		}

		async Task<FolderResult> LoadFolder(string path)
		{
			try
			{
				return new FolderResult { Path = path, Entries = await ListFolderAsync(path) };
			}
			catch (Exception e)
			{
				return new FolderResult { Path = path, Error = e.Message };
			}
		}

		/// <summary>開いているフォルダをすべて読み直す。</summary>
		async void RefreshExplorer()
		{
			if (project == null)
			{
				return;
			}
			FallBackToExisting();
			var generation = explorerGeneration;
			var paths = new[] { "", listPath }.Concat(expanded).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
			var results = await Task.WhenAll(paths.Select(LoadFolder));
			if (generation != explorerGeneration)
			{
				return;
			}
			folderCache.Clear();
			foreach (var result in results)
			{
				if (result.Entries != null)
				{
					folderCache[result.Path] = result.Entries;
				}
				else
				{
					expanded.Remove(result.Path);
					if (string.Equals(result.Path, listPath, StringComparison.OrdinalIgnoreCase))
					{
						listError = result.Error;
					}
				}
			}
			if (folderCache.ContainsKey(listPath))
			{
				listError = null;
			}
			RenderTree();
			RenderFiles();
		}

		bool FolderExists(string relative)
		{
			try
			{
				return Directory.Exists(FileTree.Resolve(ProjectDir, relative));
			}
			catch (Exception)
			{
				return false;
			}
		}

		/// <summary>一覧やツリーで開いていたフォルダが消えたり名前が変わったりしたら、残っている親へ移る。</summary>
		void FallBackToExisting()
		{
			if (listPath.Length > 0 && !FolderExists(listPath))
			{
				var path = listPath;
				while (path.Length > 0 && !FolderExists(path))
				{
					path = FileTree.Parent(path);
				}
				listPath = path;
				listSelection.Clear();
				listError = null;
				treeSelected = TreeKeyFor(path);
			}
			if (TreeRow.IsFileKey(treeSelected))
			{
				if (!File.Exists(TreeFilePath(treeSelected)))
				{
					treeSelected = TreeRow.ProjectKey;
				}
			}
			else if (treeSelected != null && treeSelected != TreeRow.ProjectKey && !FolderExists(treeSelected))
			{
				var path = treeSelected;
				while (path.Length > 0 && !FolderExists(path))
				{
					path = FileTree.Parent(path);
				}
				treeSelected = TreeKeyFor(path);
			}
		}

		/// <summary>名前を変えたフォルダの中を開いていたら、新しいパスに付け替える。</summary>
		void RemapPath(string oldPath, string newPath)
		{
			string Remap(string key)
			{
				if (key == null)
				{
					return null;
				}
				if (string.Equals(key, oldPath, StringComparison.OrdinalIgnoreCase))
				{
					return newPath;
				}
				return key.StartsWith(oldPath + "\\", StringComparison.OrdinalIgnoreCase) ? newPath + key.Substring(oldPath.Length) : key;
			}
			var keys = expanded.Select(Remap).ToList();
			expanded.Clear();
			foreach (var key in keys)
			{
				expanded.Add(key);
			}
			if (treeSelected != TreeRow.ProjectKey && !TreeRow.IsFileKey(treeSelected))
			{
				treeSelected = Remap(treeSelected);
			}
			listPath = Remap(listPath);
		}

		/// <summary>ツリーに出るフォルダ(treeFolders とその中)か。</summary>
		bool IsTreePath(string path)
		{
			if (path.Length == 0)
			{
				return false;
			}
			var first = path.Split('\\')[0];
			return IsTreeFolder(first);
		}

		/// <summary>name(プロジェクトの直下のフォルダの名前)をツリーに出すか。</summary>
		bool IsTreeFolder(string name)
		{
			return treeFolders.Any(item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase));
		}

		/// <summary>一覧で開いたフォルダに対応するツリーの項目。ツリーにないフォルダなら null。</summary>
		string TreeKeyFor(string path)
		{
			return path.Length == 0 ? TreeRow.ProjectKey : IsTreePath(path) ? path : null;
		}

		/// <summary>
		/// フォルダの監視の通知。読み込んであるフォルダか、その親(開閉ボタンの有無が変わる)が変わったら読み直す。
		/// 他のタブにいる間は、タブを開いたときに読み直すので無視する。dirs が null なら取りこぼしがあったので読み直す。
		/// </summary>
		void OnFolderChanged(ICollection<string> dirs)
		{
			if (!ExplorerVisible || project == null)
			{
				return;
			}
			if (dirs == null)
			{
				RefreshExplorer();
				return;
			}
			var loaded = new HashSet<string>(new[] { "", listPath }.Concat(expanded), StringComparer.OrdinalIgnoreCase);
			if (dirs.Any(dir => loaded.Contains(dir) || (dir.Length > 0 && loaded.Contains(FileTree.Parent(dir)))))
			{
				RefreshExplorer();
			}
		}
	}
}
