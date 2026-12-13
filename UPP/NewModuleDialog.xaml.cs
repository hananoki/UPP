using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using UPP.Core;

namespace UPP
{
	/// <summary>モジュール追加の名前、Type、LoadingPhase を入れるダイアログ。作成までここで行い、失敗は中に出す。</summary>
	public partial class NewModuleDialog : Window
	{
		readonly string sourceDir;
		readonly string descriptorName;
		/// <summary>(名前、Type、LoadingPhase)で作る。作ったフォルダを返し、作れなければ例外。</summary>
		readonly Func<string, string, string, string> create;

		/// <summary>作ったモジュールのフォルダ。</summary>
		internal string CreatedDir { get; private set; }

		internal NewModuleDialog(string sourceDir, string descriptorName, Func<string, string, string, string> create)
		{
			InitializeComponent();
			this.sourceDir = sourceDir;
			this.descriptorName = descriptorName;
			this.create = create;
			TypeCombo.ItemsSource = NewModule.Types;
			TypeCombo.SelectedIndex = 0;
			PhaseCombo.ItemsSource = NewModule.LoadingPhases;
			PhaseCombo.SelectedIndex = 0;
			UpdatePreview();
			Loaded += (sender, e) => NameBox.Focus();
		}

		void UpdatePreview()
		{
			if (sourceDir == null)
			{
				return;
			}
			var lines = new List<string> { $"作成先: {sourceDir}" };
			var name = NameBox.Text.Trim();
			if (ModuleRename.CheckName(name) == null)
			{
				lines.Add($"ファイル: {string.Join("、", NewModule.Files(name))}");
			}
			lines.Add($"追加先: {descriptorName} の Modules");
			PreviewText.Text = string.Join("\n", lines);
		}

		void ShowError(string message)
		{
			ErrorText.Text = message;
			ErrorText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
		}

		void NameBox_TextChanged(object sender, TextChangedEventArgs e)
		{
			ShowError("");
			UpdatePreview();
		}

		void Combo_SelectionChanged(object sender, SelectionChangedEventArgs e)
		{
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
			try
			{
				CreatedDir = create(name, TypeCombo.SelectedItem as string, PhaseCombo.SelectedItem as string);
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
