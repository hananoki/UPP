using System;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using UPP.Core;

namespace UPP
{
	public partial class App : Application
	{
		// 名前はPCのユーザーごとに1つ。別のユーザーとは共有しない(Local\ 名前空間)。
		const string InstanceName = "UPP-3F6A2C1E";

		SingleInstance single;

		protected override void OnStartup(StartupEventArgs e)
		{
			// .NET では CP932(Shift_JIS)などは既定で使えないので、最初に登録する(バッチの出力、ログ、ソースの文字コード)。
			Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
			base.OnStartup(e);
			single = new SingleInstance(InstanceName);
			if (!single.IsFirst)
			{
				// 起動中のウィンドウに引数を渡して終わる。.upp のダブルクリックはここを通る。
				single.SendToFirst(e.Args);
				Shutdown();
				return;
			}
			var window = new MainWindow(ProjectPaths.FromArgs(e.Args));
			MainWindow = window;
			single.Listen(args => Dispatcher.BeginInvoke(new Action(() => window.OnSecondInstance(args))));
			window.Show();
		}

		protected override void OnExit(ExitEventArgs e)
		{
			single?.Dispose();
			base.OnExit(e);
		}

		/* 想定外の例外で落ちると原因が分からないので、内容を見せて続ける。 */
		void Application_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
		{
			MessageBox.Show(e.Exception.ToString(), "UE Support Tool - 想定外のエラー", MessageBoxButton.OK, MessageBoxImage.Error);
			e.Handled = true;
		}
	}
}
