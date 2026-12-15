using System.Windows;

namespace UPP
{
	/// <summary>
	/// リダイレクタ(ini の [CoreRedirects] の行のオンとオフ)。エクスプローラのツールバーの「リダイレクタ」から開く。
	/// 中身の処理は MainWindow.Redirects.cs にあり、開くときにボタンとチェックボックスのイベントを付ける。
	/// </summary>
	public partial class RedirectsDialog : Window
	{
		public RedirectsDialog()
		{
			InitializeComponent();
		}
	}
}
