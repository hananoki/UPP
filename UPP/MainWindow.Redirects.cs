using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using UPP.Core;

namespace UPP
{
	/// <summary>リダイレクタの一覧の行。</summary>
	public sealed class RedirectRow : RowBase
	{
		internal readonly IniRedirect Item;
		bool enabled;

		internal RedirectRow(IniRedirect item)
		{
			Item = item;
			enabled = item.Enabled;
		}

		/// <summary>チェックボックス。押すとすぐ書き換える(MainWindow.RedirectCheck_Click)。</summary>
		public bool Enabled
		{
			get => enabled;
			set => Set(ref enabled, value);
		}

		/// <summary>書き換えたあと、ファイルの状態に合わせる。</summary>
		internal void Sync()
		{
			Enabled = Item.Enabled;
			Notify(nameof(Detail));
		}

		public string Key => Item.Key;
		public string Old => Item.Old;
		public string New => Item.New;
		public string Location => $"{Item.Relative}:{Item.LineIndex + 1}";
		public string Detail => $"[{Item.Section}]\n{Item.Line}";
	}

	/// <summary>
	/// リダイレクタ(エクスプローラのツールバーの「リダイレクタ」で開くダイアログ)。プロジェクトとプラグインの Config の *.ini の
	/// [CoreRedirects] の行を出し、チェックボックスで行頭の ; を付け外しする(一時的に外して、問題があれば戻せるように)。
	/// </summary>
	public partial class MainWindow
	{
		ObservableCollection<RedirectRow> redirectRows = new ObservableCollection<RedirectRow>();

		/// <summary>開いているリダイレクタのダイアログ。閉じていれば null。</summary>
		RedirectsDialog redirectsDialog;

		void RedirectsButton_Click(object sender, RoutedEventArgs e)
		{
			if (project == null || redirectsDialog != null)
			{
				return;
			}
			var dialog = new RedirectsDialog { Owner = this };
			dialog.RedirectList.ItemsSource = redirectRows;
			dialog.RedirectRefreshButton.Click += (s, args) => RefreshRedirects();
			// 行のチェックボックスの Click(ListView の中から上がってくるものを受ける)。
			dialog.RedirectList.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(RedirectCheck_Click));
			redirectsDialog = dialog;
			try
			{
				RefreshRedirects();
				dialog.ShowDialog();
			}
			finally
			{
				redirectsDialog = null;
				redirectRows.Clear();
			}
		}

		/// <summary>ini を読み直す。</summary>
		void RefreshRedirects()
		{
			var dialog = redirectsDialog;
			if (dialog == null)
			{
				return;
			}
			redirectRows.Clear();
			var warnings = new List<string>();
			if (project != null)
			{
				foreach (var item in IniRedirects.Find(ProjectDir, warnings))
				{
					redirectRows.Add(new RedirectRow(item));
				}
			}
			dialog.RedirectWarnings.Text = warnings.Count > 0 ? $"読めない ini が {warnings.Count} 個あります(マウスを乗せると詳細)" : "";
			dialog.RedirectWarnings.ToolTip = warnings.Count > 0 ? string.Join("\n", warnings) : null;
			dialog.RedirectWarnings.Visibility = warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
			RenderRedirects();
		}

		void RenderRedirects()
		{
			var dialog = redirectsDialog;
			if (dialog == null)
			{
				return;
			}
			var off = redirectRows.Count(row => !row.Enabled);
			dialog.RedirectCounts.Text = redirectRows.Count == 0 ? "" : off > 0 ? $"{redirectRows.Count:N0} 件(オフ {off:N0} 件)" : $"{redirectRows.Count:N0} 件";
			dialog.RedirectEmpty.Text = "Config の *.ini の [CoreRedirects] に行はありません。";
			dialog.RedirectEmpty.Visibility = redirectRows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
		}

		/// <summary>チェックを変えたら、その行の ; を付け外しする。失敗したらチェックを戻す。</summary>
		void RedirectCheck_Click(object sender, RoutedEventArgs e)
		{
			if (!(e.OriginalSource is CheckBox box) || !(box.DataContext is RedirectRow row))
			{
				return;
			}
			var enabled = box.IsChecked == true;
			try
			{
				IniRedirects.SetEnabled(row.Item, enabled);
			}
			catch (Exception error)
			{
				row.Sync();
				MessageBox.Show(redirectsDialog, $"書き換えられません: {error.Message}", "UPP", MessageBoxButton.OK, MessageBoxImage.Warning);
				return;
			}
			row.Sync();
			RenderRedirects();
		}
	}
}
