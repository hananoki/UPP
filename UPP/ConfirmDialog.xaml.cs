using System.Collections.Generic;
using System.Windows;

namespace UPP
{
	/// <summary>削除などの確認。確定のボタンは赤い文字で、既定(Enter)はキャンセル。</summary>
	public partial class ConfirmDialog : Window
	{
		public ConfirmDialog(string title, string message, IList<string> items, string okText)
		{
			InitializeComponent();
			Title = title;
			MessageText.Text = message;
			OkButton.Content = okText;
			if (items != null && items.Count > 0)
			{
				ItemsList.ItemsSource = items;
				ItemsBorder.Visibility = Visibility.Visible;
			}
			Loaded += (sender, e) => CancelButton.Focus();
		}

		void OkButton_Click(object sender, RoutedEventArgs e)
		{
			DialogResult = true;
		}
	}
}
