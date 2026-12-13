using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using UPP.Core;

namespace UPP
{
	public partial class MainWindow
	{
		/// <summary>開いているプロジェクトのバッチの登録(.upp の buttons)。</summary>
		List<BatchButton> buttons = new List<BatchButton>();

		/// <summary>保存してから画面に反映する。保存できなければ元に戻す。</summary>
		bool ChangeButtons(List<BatchButton> next, string selectId)
		{
			if (project == null)
			{
				return false;
			}
			try
			{
				ProjectConfig.Save(project, next);
			}
			catch (Exception e)
			{
				Toast($"設定を保存できません: {e.Message}");
				return false;
			}
			buttons = next;
			RenderSettings(selectId);
			RenderBatchButtons();
			return true;
		}

		BatchButton SelectedButton => SettingsList.SelectedItem as BatchButton;

		int SelectedButtonIndex => SelectedButton != null ? buttons.IndexOf(SelectedButton) : -1;

		void RenderSettings(string selectId = null)
		{
			selectId = selectId ?? SelectedButton?.Id;
			SettingsList.ItemsSource = null;
			SettingsList.ItemsSource = buttons;
			var selected = buttons.FirstOrDefault(button => button.Id == selectId);
			if (selected != null)
			{
				SettingsList.SelectedItem = selected;
				SettingsList.ScrollIntoView(selected);
			}
			SettingsEmpty.Text = project != null
				? "「バッチを追加」か「コマンドを追加」から、バッチ実行タブに置くボタンを登録してください。"
				: ".uproject をこのウィンドウにドロップしてください。";
			SettingsEmpty.Visibility = buttons.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
			UpdateSettingsTools();
		}

		void UpdateSettingsTools()
		{
			var index = SelectedButtonIndex;
			AddButton.IsEnabled = project != null;
			AddCommandButton.IsEnabled = project != null;
			EditButton.IsEnabled = index >= 0;
			DeleteButton.IsEnabled = index >= 0;
			MoveUpButton.IsEnabled = index > 0;
			MoveDownButton.IsEnabled = index >= 0 && index < buttons.Count - 1;
		}

		void SettingsList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
		{
			UpdateSettingsTools();
		}

		void SettingsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
		{
			var item = FindAncestor<System.Windows.Controls.ListViewItem>(e.OriginalSource as DependencyObject);
			if (item?.DataContext is BatchButton button)
			{
				EditBatchButton(button);
			}
		}

		void AddButton_Click(object sender, RoutedEventArgs e)
		{
			EditBatchButton(null);
		}

		void AddCommandButton_Click(object sender, RoutedEventArgs e)
		{
			EditBatchButton(null, true);
		}

		void EditButton_Click(object sender, RoutedEventArgs e)
		{
			if (SelectedButton != null)
			{
				EditBatchButton(SelectedButton);
			}
		}

		/// <summary>button が null なら追加(command ならコマンドを追加)。編集のときはボタンの種類に従う。</summary>
		void EditBatchButton(BatchButton button, bool command = false)
		{
			if (project == null)
			{
				return;
			}
			var isCommand = button?.IsCommand ?? command;
			var dialog = new BatchDialog(button, ProjectDir, isCommand) { Owner = this };
			if (isCommand)
			{
				dialog.SetCommandSize(appState.CommandDialogWidth, appState.CommandDialogHeight);
			}
			var saved = dialog.ShowDialog() == true;
			// コマンドのダイアログの大きさは、キャンセルしても覚える。
			if (isCommand && dialog.ClosedSize.Width > 0
				&& (dialog.ClosedSize.Width != appState.CommandDialogWidth || dialog.ClosedSize.Height != appState.CommandDialogHeight))
			{
				appState.CommandDialogWidth = dialog.ClosedSize.Width;
				appState.CommandDialogHeight = dialog.ClosedSize.Height;
				SaveAppState();
			}
			if (!saved)
			{
				return;
			}
			var values = dialog.Result;
			var next = buttons.Select(item => item.Clone()).ToList();
			string id;
			if (button != null)
			{
				id = button.Id;
				var target = next.First(item => item.Id == id);
				target.Label = values.Label;
				target.Path = values.Path;
				target.Args = values.Args;
				target.Cwd = values.Cwd;
				target.Command = values.Command;
			}
			else
			{
				id = ProjectConfig.NewId();
				values.Id = id;
				next.Add(values);
			}
			ChangeButtons(next, id);
		}

		void DeleteButton_Click(object sender, RoutedEventArgs e)
		{
			var button = SelectedButton;
			if (button == null)
			{
				return;
			}
			var message = button.IsCommand
				? $"「{button.Label}」のボタンを削除します(書いたコマンドも消えます)。"
				: $"「{button.Label}」のボタンを削除します。バッチファイル自体は削除しません。";
			var confirm = new ConfirmDialog("ボタンを削除", message, null, "削除") { Owner = this };
			if (confirm.ShowDialog() == true)
			{
				ChangeButtons(buttons.Where(item => item.Id != button.Id).ToList(), null);
			}
		}

		void MoveSelected(int offset)
		{
			var index = SelectedButtonIndex;
			if (index < 0 || index + offset < 0 || index + offset >= buttons.Count)
			{
				return;
			}
			var next = buttons.ToList();
			var button = next[index];
			next.RemoveAt(index);
			next.Insert(index + offset, button);
			ChangeButtons(next, button.Id);
		}

		void MoveUpButton_Click(object sender, RoutedEventArgs e)
		{
			MoveSelected(-1);
		}

		void MoveDownButton_Click(object sender, RoutedEventArgs e)
		{
			MoveSelected(1);
		}
	}
}
