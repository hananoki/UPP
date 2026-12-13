using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace UPP.Core
{
	static class Shell
	{
		/// <summary>ファイルは関連付けられたアプリで開き、フォルダはエクスプローラーで開く。</summary>
		public static void Open(string path)
		{
			try
			{
				using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }))
				{
				}
			}
			catch (Exception e)
			{
				throw new InvalidOperationException($"起動できません: {path}: {e.Message}", e);
			}
		}

		/// <summary>folder をエクスプローラーで開き、その中の paths を選んだ状態にする。</summary>
		public static void SelectInExplorer(string folder, System.Collections.Generic.IList<string> paths)
		{
			var folderPidl = ParsePidl(folder);
			var items = new IntPtr[paths.Count];
			try
			{
				for (var i = 0; i < paths.Count; i++)
				{
					items[i] = ParsePidl(paths[i]);
				}
				var hr = ShellNative.SHOpenFolderAndSelectItems(folderPidl, (uint)items.Length, items, 0);
				if (hr != 0)
				{
					throw new InvalidOperationException($"エクスプローラーで開けません: {folder}: {Marshal.GetExceptionForHR(hr)?.Message}");
				}
			}
			finally
			{
				foreach (var item in items)
				{
					if (item != IntPtr.Zero)
					{
						ShellNative.ILFree(item);
					}
				}
				ShellNative.ILFree(folderPidl);
			}
		}

		static IntPtr ParsePidl(string path)
		{
			var hr = ShellNative.SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _);
			if (hr != 0 || pidl == IntPtr.Zero)
			{
				throw new InvalidOperationException($"{path} を扱えません: {Marshal.GetExceptionForHR(hr)?.Message}");
			}
			return pidl;
		}

		/// <summary>右クリックメニューの動詞(rungenproj など)で開く。</summary>
		public static void OpenWithVerb(string path, string verb)
		{
			using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = verb }))
			{
			}
		}

		/// <summary>エクスプローラーのプロパティを開く(閉じるのを待たない)。</summary>
		public static void ShowProperties(Window owner, string path)
		{
			const uint ShopFilePath = 2;
			var hwnd = owner != null ? new WindowInteropHelper(owner).Handle : IntPtr.Zero;
			if (!ShellNative.SHObjectProperties(hwnd, ShopFilePath, path, null))
			{
				throw new InvalidOperationException($"プロパティを開けません: {path}");
			}
		}

		/* フォルダの選択。.NET Framework のWPFにはないので、Vista以降の共通ダイアログ(IFileOpenDialog)を使う。 */

		const uint FosPickFolders = 0x20;
		const uint FosForceFileSystem = 0x40;
		const uint FosNoChangeDir = 0x08;
		const uint SigdnFileSysPath = 0x80058000;
		const int ErrorCancelled = unchecked((int)0x800704C7);

		/// <summary>選ばれなければ null。</summary>
		public static string PickFolder(Window owner, string title, string initialDir)
		{
			var dialog = (IFileDialog)new FileOpenDialogCom();
			try
			{
				dialog.GetOptions(out var options);
				dialog.SetOptions(options | FosPickFolders | FosForceFileSystem | FosNoChangeDir);
				if (!string.IsNullOrEmpty(title))
				{
					dialog.SetTitle(title);
				}
				if (!string.IsNullOrEmpty(initialDir) && System.IO.Directory.Exists(initialDir))
				{
					var iid = typeof(IShellItem).GUID;
					if (ShellNative.SHCreateItemFromParsingName(initialDir, IntPtr.Zero, ref iid, out var folder) == 0)
					{
						dialog.SetFolder(folder);
						Marshal.ReleaseComObject(folder);
					}
				}
				var hwnd = owner != null ? new WindowInteropHelper(owner).Handle : IntPtr.Zero;
				var hr = dialog.Show(hwnd);
				if (hr == ErrorCancelled)
				{
					return null;
				}
				Marshal.ThrowExceptionForHR(hr);
				dialog.GetResult(out var item);
				try
				{
					item.GetDisplayName(SigdnFileSysPath, out var name);
					try
					{
						return Marshal.PtrToStringUni(name);
					}
					finally
					{
						Marshal.FreeCoTaskMem(name);
					}
				}
				finally
				{
					Marshal.ReleaseComObject(item);
				}
			}
			finally
			{
				Marshal.ReleaseComObject(dialog);
			}
		}

		[ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
		class FileOpenDialogCom
		{
		}

		/// <summary>IModalWindow の Show を先頭に含めた IFileDialog。使う所まで順番どおりに宣言する。</summary>
		[ComImport, Guid("42f85136-db7e-439c-85f1-e4075d135fc8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
		interface IFileDialog
		{
			[PreserveSig]
			int Show(IntPtr parent);
			void SetFileTypes(uint count, IntPtr filterSpec);
			void SetFileTypeIndex(uint index);
			void GetFileTypeIndex(out uint index);
			void Advise(IntPtr events, out uint cookie);
			void Unadvise(uint cookie);
			void SetOptions(uint options);
			void GetOptions(out uint options);
			void SetDefaultFolder(IShellItem item);
			void SetFolder(IShellItem item);
			void GetFolder(out IShellItem item);
			void GetCurrentSelection(out IShellItem item);
			void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
			void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
			void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
			void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
			void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
			void GetResult(out IShellItem item);
		}
	}
}
