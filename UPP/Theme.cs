using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace UPP
{
	/// <summary>
	/// ライトとダークの切り替え。App.xaml の配色の辞書(Themes\Light.xaml、Themes\Dark.xaml)を差し替える。
	/// 画面の色はすべて DynamicResource(コードでは SetResourceReference)で参照しているので、差し替えるとすぐに変わる。
	/// 標準のタイトルバーのウィンドウ(ダイアログ)は、Windows のダークのタイトルバーも指定する。
	/// </summary>
	static class Theme
	{
		const string ThemeFolder = "/Themes/";

		public static bool IsDark { get; private set; }

		static bool hooked;

		public static void Apply(bool dark)
		{
			var app = Application.Current;
			if (app == null)
			{
				return;
			}
			var dictionaries = app.Resources.MergedDictionaries;
			var source = new Uri($"pack://application:,,,/UPP;component/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute);
			var current = dictionaries.FirstOrDefault(dictionary => dictionary.Source != null && ("/" + dictionary.Source.OriginalString.Replace('\\', '/')).Contains(ThemeFolder));
			var next = new ResourceDictionary { Source = source };
			if (current != null)
			{
				dictionaries[dictionaries.IndexOf(current)] = next;
			}
			else
			{
				dictionaries.Insert(0, next);
			}
			IsDark = dark;
			if (!hooked)
			{
				// これから開くウィンドウ(ダイアログ)のタイトルバーにも効かせる。
				EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, e) => ApplyTitleBar((Window)sender)));
				hooked = true;
			}
			foreach (Window window in app.Windows)
			{
				ApplyTitleBar(window);
			}
		}

		/* Windows のタイトルバーと枠をダークにする(Windows 10 20H1 以降は 20、それより前の 10 は 19)。 */

		[DllImport("dwmapi.dll")]
		static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

		const int DwmwaUseImmersiveDarkMode = 20;
		const int DwmwaUseImmersiveDarkModeOld = 19;

		public static void ApplyTitleBar(Window window)
		{
			var hwnd = new WindowInteropHelper(window).Handle;
			if (hwnd == IntPtr.Zero)
			{
				return;
			}
			var value = IsDark ? 1 : 0;
			try
			{
				if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref value, sizeof(int)) != 0)
				{
					DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeOld, ref value, sizeof(int));
				}
			}
			catch (DllNotFoundException)
			{
			}
			catch (EntryPointNotFoundException)
			{
			}
		}
	}
}
