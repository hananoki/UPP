using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using UPP.Core;

namespace UPP
{
	/// <summary>
	/// 新規作成(フォルダ、テキスト、C++クラス)。作る場所は一覧に表示しているフォルダ。
	/// </summary>
	public partial class MainWindow
	{
		ModuleInfo newModule;

		void NewButton_Click(object sender, RoutedEventArgs e)
		{
			NewButton.OpenMenu();
		}

		void ToolsButton_Click(object sender, RoutedEventArgs e)
		{
			ToolsButton.OpenMenu();
		}

		void NewMenu_Opened(object sender, RoutedEventArgs e)
		{
			UpdateNewModule();
		}

		/// <summary>メニューを開くたびに、今のフォルダでC++クラスを作れる(モジュールの中か)か確かめる。</summary>
		void UpdateNewModule()
		{
			newModule = null;
			try
			{
				var dir = FileTree.Resolve(ProjectDir, listPath);
				if (Directory.Exists(dir))
				{
					newModule = NewFile.FindModule(ProjectDir, dir);
				}
			}
			catch (Exception)
			{
				// フォルダが消えている場合など。作成時にあらためて知らせる。
			}
			NewClassItem.IsEnabled = newModule != null;
			NewClassNote.Visibility = newModule != null ? Visibility.Collapsed : Visibility.Visible;
			BgNewClassItem.IsEnabled = newModule != null;
		}

		/// <summary>NewFolder、NewFolder2、NewFolder3…と、一覧にない名前を選ぶ。</summary>
		string UnusedName(string name)
		{
			if (string.IsNullOrEmpty(name))
			{
				return "";
			}
			var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (folderCache.TryGetValue(listPath, out var entries))
			{
				foreach (var entry in entries)
				{
					taken.Add(entry.Name);
				}
			}
			var dot = name.LastIndexOf('.');
			var stem = dot > 0 ? name.Substring(0, dot) : name;
			var extension = dot > 0 ? name.Substring(dot) : "";
			var candidate = name;
			for (var number = 2; taken.Contains(candidate); number++)
			{
				candidate = $"{stem}{number}{extension}";
			}
			return candidate;
		}

		void NewFolderItem_Click(object sender, RoutedEventArgs e)
		{
			OpenNewDialog(new NewItemRequest
			{
				Title = "フォルダを作成",
				NameLabel = "フォルダ名",
				DefaultName = UnusedName("NewFolder"),
			}, (dir, name, template) => new List<string> { NewFile.CreateFolder(dir, name) });
		}

		void NewTextItem_Click(object sender, RoutedEventArgs e)
		{
			OpenNewDialog(new NewItemRequest
			{
				Title = "テキストを作成",
				NameLabel = "ファイル名",
				DefaultName = UnusedName("NewText.txt"),
				SelectStem = true,
			}, (dir, name, template) => new List<string> { NewFile.CreateText(dir, name) });
		}

		void NewClassItem_Click(object sender, RoutedEventArgs e)
		{
			var module = newModule;
			if (module == null)
			{
				return;
			}
			OpenNewDialog(new NewItemRequest
			{
				Title = "C++クラスを作成",
				NameLabel = "クラス名(接頭辞は付けない)",
				DefaultName = "",
				Templates = NewFile.ClassTemplates,
				TemplateId = appState.NewClassTemplate,
				Module = module,
			}, (dir, name, template) =>
			{
				// 作る直前にもう一度モジュールを確かめる(メニューを開いたあとに Build.cs が消えた場合など)。
				var current = NewFile.FindModule(ProjectDir, dir);
				if (current == null)
				{
					throw new InvalidOperationException("C++クラスはモジュールのフォルダ(*.Build.cs のある場所とその中)に作成してください。");
				}
				return NewFile.CreateClass(dir, current, template.Id, name);
			});
		}

		/// <summary>create は(作成先の絶対パス, 名前, ひな形)を受けて、作ったファイルのパスを返す。</summary>
		void OpenNewDialog(NewItemRequest request, Func<string, string, ClassTemplate, List<string>> create)
		{
			if (project == null)
			{
				return;
			}
			var path = listPath;
			string dir;
			try
			{
				dir = FileTree.Resolve(ProjectDir, path);
			}
			catch (Exception e)
			{
				Toast(e.Message);
				return;
			}
			if (!Directory.Exists(dir))
			{
				Toast($"フォルダが見つかりません: {dir}");
				return;
			}
			request.TargetDir = dir;
			request.Create = (name, template) => create(dir, name, template).Select(Path.GetFileName).ToList();
			var dialog = new NewItemDialog(request) { Owner = this };
			if (dialog.ShowDialog() != true)
			{
				return;
			}
			var created = dialog.Created;
			if (request.Templates != null && dialog.SelectedTemplate != null)
			{
				appState.NewClassTemplate = dialog.SelectedTemplate.Id;
				SaveAppState();
			}
			Toast($"{string.Join("、", created)} を作成しました。", true);
			SelectCreated(path, created.FirstOrDefault());
		}

		/// <summary>作ったあとは読み直して、作った項目を選ぶ。</summary>
		async void SelectCreated(string path, string name)
		{
			var generation = explorerGeneration;
			var result = await LoadFolder(path);
			if (generation != explorerGeneration || listPath != path)
			{
				return;
			}
			if (result.Entries != null)
			{
				folderCache[path] = result.Entries;
			}
			SetListSelection(name);
			RenderTree();
			RenderFiles();
			RevealListSelection();
			FileList.Focus();
		}
	}
}
