using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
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
	/// リダイレクタタブ。プロジェクトとプラグインの Config の *.ini の Active*Redirects の行を出し、
	/// チェックボックスで行頭の ; を付け外しする(一時的に外して、問題があれば戻せるように)。
	/// </summary>
	public partial class MainWindow
	{
		ObservableCollection<RedirectRow> redirectRows = new ObservableCollection<RedirectRow>();

		/// <summary>プロジェクトを開いたとき。</summary>
		void ResetRedirects()
		{
			redirectRows.Clear();
			if (Tabs.SelectedItem == TabRedirects)
			{
				RefreshRedirects();
			}
			else
			{
				RenderRedirects();
			}
		}

		/// <summary>ini を読み直す。</summary>
		void RefreshRedirects()
		{
			RedirectList.ItemsSource = redirectRows;
			redirectRows.Clear();
			if (project != null)
			{
				var warnings = new List<string>();
				foreach (var item in IniRedirects.Find(ProjectDir, warnings))
				{
					redirectRows.Add(new RedirectRow(item));
				}
				if (warnings.Count > 0)
				{
					Toast(string.Join("\n", warnings));
				}
			}
			RenderRedirects();
		}

		void RenderRedirects()
		{
			var off = redirectRows.Count(row => !row.Enabled);
			RedirectCounts.Text = redirectRows.Count == 0 ? "" : off > 0 ? $"{redirectRows.Count:N0} 件(オフ {off:N0} 件)" : $"{redirectRows.Count:N0} 件";
			RedirectEmpty.Text = project == null
				? ".uproject をこのウィンドウにドロップしてください。"
				: "Config の *.ini に ActiveClassRedirects などの行はありません。";
			RedirectEmpty.Visibility = redirectRows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
		}

		void RedirectRefreshButton_Click(object sender, RoutedEventArgs e)
		{
			RefreshRedirects();
		}

		/// <summary>チェックを変えたら、その行の ; を付け外しする。失敗したらチェックを戻す。</summary>
		void RedirectCheck_Click(object sender, RoutedEventArgs e)
		{
			if (!(sender is CheckBox box) || !(box.DataContext is RedirectRow row))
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
				Toast($"書き換えられません: {error.Message}");
				return;
			}
			row.Sync();
			RenderRedirects();
		}
	}
}
