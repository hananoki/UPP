using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using UPP.Core;

namespace UPP
{
	/// <summary>新規作成ダイアログに渡す内容。</summary>
	sealed class NewItemRequest
	{
		public string Title;
		public string NameLabel;
		public string DefaultName;
		/// <summary>true なら拡張子を残して名前だけ選んだ状態で開く(テキスト)。</summary>
		public bool SelectStem;
		/// <summary>作成先のフォルダ(表示用の絶対パス)。</summary>
		public string TargetDir;
		/// <summary>TargetDir の見出し。省略すると「作成先」。</summary>
		public string TargetLabel;
		/// <summary>確定のボタンの文字。省略すると「作成」。</summary>
		public string OkText;
		/// <summary>C++クラスのときだけ。</summary>
		public IReadOnlyList<ClassTemplate> Templates;
		public string TemplateId;
		public ModuleInfo Module;
		/// <summary>入力中の名前から、作成先のあとに出す行を作る(省略可)。</summary>
		public Func<string, IEnumerable<string>> Preview;
		/// <summary>作成する(名前の変更にも使う)。作ったファイル名を返し、作れなければ例外。</summary>
		public Func<string, ClassTemplate, List<string>> Create;
	}

	/// <summary>フォルダ、テキスト、C++クラスの名前を入れるダイアログ(名前の変更にも使う)。作成までここで行い、失敗は中に出す。</summary>
	public partial class NewItemDialog : Window
	{
		readonly NewItemRequest request;

		/// <summary>作ったファイル名。先頭が選ぶ項目。</summary>
		internal List<string> Created { get; private set; }

		internal ClassTemplate SelectedTemplate => TemplateCombo.SelectedItem as ClassTemplate;

		bool IsClass => request.Templates != null;

		internal NewItemDialog(NewItemRequest request)
		{
			InitializeComponent();
			this.request = request;
			Title = request.Title;
			NameLabel.Text = request.NameLabel;
			if (!string.IsNullOrEmpty(request.OkText))
			{
				CreateButton.Content = request.OkText;
			}
			if (IsClass)
			{
				TemplateRow.Visibility = Visibility.Visible;
				TemplateCombo.ItemsSource = request.Templates;
				TemplateCombo.SelectedItem = request.Templates.FirstOrDefault(item => item.Id == request.TemplateId) ?? request.Templates.FirstOrDefault();
			}
			NameBox.Text = request.DefaultName ?? "";
			UpdatePreview();
			Loaded += (sender, e) =>
			{
				NameBox.Focus();
				var dot = request.SelectStem ? NameBox.Text.LastIndexOf('.') : -1;
				NameBox.Select(0, dot > 0 ? dot : NameBox.Text.Length);
			};
		}

		void UpdatePreview()
		{
			if (request == null)
			{
				return;
			}
			var lines = new List<string> { $"{request.TargetLabel ?? "作成先"}: {request.TargetDir}" };
			if (IsClass && request.Module != null)
			{
				var template = SelectedTemplate;
				var name = NameBox.Text.Trim();
				if (template != null && NewFile.CheckClassName(name) == null)
				{
					var include = string.IsNullOrEmpty(request.Module.IncludeDir) ? $"{name}.h" : $"{request.Module.IncludeDir}/{name}.h";
					lines.Add($"クラス: {template.Prefix}{name}({request.Module.Name.ToUpperInvariant()}_API)");
					lines.Add($"ファイル: {string.Join("、", NewFile.ClassFiles(template, name))}");
					lines.Add($"インクルード: #include \"{include}\"");
				}
				else
				{
					lines.Add($"モジュール: {request.Module.Name}");
				}
			}
			if (request.Preview != null)
			{
				lines.AddRange(request.Preview(NameBox.Text.Trim()));
			}
			PreviewText.Text = string.Join("\n", lines);
		}

		void ShowError(string message)
		{
			ErrorText.Text = message;
			ErrorText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
		}

		void TemplateCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
			UpdatePreview();
		}

		void NameBox_TextChanged(object sender, TextChangedEventArgs e)
		{
			ShowError("");
			UpdatePreview();
		}

		void CreateButton_Click(object sender, RoutedEventArgs e)
		{
			var name = NameBox.Text.Trim();
			if (name.Length == 0)
			{
				ShowError("名前を入力してください。");
				return;
			}
			if (IsClass)
			{
				var error = NewFile.CheckClassName(name);
				if (error != null)
				{
					ShowError(error);
					return;
				}
			}
			try
			{
				Created = request.Create(name, SelectedTemplate);
			}
			catch (Exception error)
			{
				ShowError(error.Message);
				return;
			}
			DialogResult = true;
		}
	}
}
