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

		/// <summary>開いている設定のダイアログ(バッチ実行タブのツールバーの「設定」)。閉じていれば null。</summary>
		BatchSettingsDialog settingsDialog;

		/// <summary>ダイアログを出すときの親。設定のダイアログが開いていればそれ。</summary>
		Window DialogOwner => (Window)settingsDialog ?? this;

		void SettingsButton_Click(object sender, RoutedEventArgs e)
		{
			if (project == null || settingsDialog != null)
			{
				return;
			}
			var dialog = new BatchSettingsDialog { Owner = this };
			dialog.AddButton.Click += AddButton_Click;
			dialog.AddCommandButton.Click += AddCommandButton_Click;
			dialog.EditButton.Click += EditButton_Click;
			dialog.DeleteButton.Click += DeleteButton_Click;
			dialog.MoveUpButton.Click += MoveUpButton_Click;
			dialog.MoveDownButton.Click += MoveDownButton_Click;
			dialog.SettingsList.SelectionChanged += SettingsList_SelectionChanged;
			dialog.SettingsList.MouseDoubleClick += SettingsList_MouseDoubleClick;
			settingsDialog = dialog;
			try
			{
				RenderSettings();
				dialog.ShowDialog();
			}
			finally
			{
				settingsDialog = null;
			}
		}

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
				// 設定のダイアログを開いているときは、後ろのトーストが見えないので、メッセージで出す。
				if (settingsDialog != null)
				{
					MessageBox.Show(settingsDialog, $"設定を保存できません: {e.Message}", "UPP", MessageBoxButton.OK, MessageBoxImage.Error);
				}
				else
				{
					Toast($"設定を保存できません: {e.Message}");
				}
				return false;
			}
			buttons = next;
			RenderSettings(selectId);
			RenderBatchButtons();
			return true;
		}

		BatchButton SelectedButton => settingsDialog?.SettingsList.SelectedItem as BatchButton;

		int SelectedButtonIndex => SelectedButton != null ? buttons.IndexOf(SelectedButton) : -1;

		/// <summary>設定のダイアログの一覧を描き直す。ダイアログを開いていなければ何もしない。</summary>
		void RenderSettings(string selectId = null)
		{
			var dialog = settingsDialog;
			if (dialog == null)
			{
				return;
			}
			selectId = selectId ?? SelectedButton?.Id;
			dialog.SettingsList.ItemsSource = null;
			dialog.SettingsList.ItemsSource = buttons;
			var selected = buttons.FirstOrDefault(button => button.Id == selectId);
			if (selected != null)
			{
				dialog.SettingsList.SelectedItem = selected;
				dialog.SettingsList.ScrollIntoView(selected);
			}
			dialog.SettingsEmpty.Text = "「バッチを追加」か「コマンドを追加」から、バッチ実行タブに置くボタンを登録してください。";
			dialog.SettingsEmpty.Visibility = buttons.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
			UpdateSettingsTools();
		}

		void UpdateSettingsTools()
		{
			var dialog = settingsDialog;
			if (dialog == null)
			{
				return;
			}
			var index = SelectedButtonIndex;
			dialog.AddButton.IsEnabled = project != null;
			dialog.AddCommandButton.IsEnabled = project != null;
			dialog.EditButton.IsEnabled = index >= 0;
			dialog.DeleteButton.IsEnabled = index >= 0;
			dialog.MoveUpButton.IsEnabled = index > 0;
			dialog.MoveDownButton.IsEnabled = index >= 0 && index < buttons.Count - 1;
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
			var dialog = new BatchDialog(button, ProjectDir, isCommand) { Owner = DialogOwner };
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
			var confirm = new ConfirmDialog("ボタンを削除", message, null, "削除") { Owner = DialogOwner };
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
