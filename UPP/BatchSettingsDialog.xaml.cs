using System.Windows;

namespace UPP
{
	/// <summary>
	/// バッチとコマンドの登録(追加、編集、削除、並べ替え)。バッチ実行タブのツールバーの「設定」から開く。
	/// 中身の処理は MainWindow.Settings.cs にあり、開くときにボタンと一覧のイベントを付ける。
	/// </summary>
	public partial class BatchSettingsDialog : Window
	{
		public BatchSettingsDialog()
		{
			InitializeComponent();
		}
	}
}
