using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace UPP.Core
{
	/// <summary>
	/// エクスプローラと同じ右クリックメニュー(IContextMenu)。シェル拡張の項目もそのまま出る。
	/// 「送る」などのサブメニューは開くときに中身を作るので、ウィンドウのメッセージを HandleMessage に渡すこと。
	/// </summary>
	static class ShellMenu
	{
		const uint FirstId = 1;
		const uint LastId = 0x7FFF;

		const uint CmfExplore = 0x4;
		const uint CmfCanRename = 0x10;
		const uint CmfExtendedVerbs = 0x100;

		const uint GcsVerbW = 0x4;

		const uint TpmRightButton = 0x2;
		const uint TpmReturnCmd = 0x100;

		const uint CmicMaskUnicode = 0x4000;
		const uint CmicMaskShiftDown = 0x10000000;
		const uint CmicMaskPtInvoke = 0x20000000;
		const uint CmicMaskControlDown = 0x40000000;

		const int WmDrawItem = 0x002B;
		const int WmMeasureItem = 0x002C;
		const int WmInitMenuPopup = 0x0117;
		const int WmMenuChar = 0x0120;

		/// <summary>表示中のメニュー。表示中だけ設定する。</summary>
		static IContextMenu2 active2;
		static IContextMenu3 active3;

		/// <summary>ウィンドウのフックから呼ぶ。メニューが処理したら true。</summary>
		public static bool HandleMessage(int message, IntPtr wParam, IntPtr lParam, out IntPtr result)
		{
			result = IntPtr.Zero;
			if (message != WmInitMenuPopup && message != WmDrawItem && message != WmMeasureItem && message != WmMenuChar)
			{
				return false;
			}
			try
			{
				if (active3 != null)
				{
					return active3.HandleMenuMsg2((uint)message, wParam, lParam, out result) == 0;
				}
				if (active2 != null && message != WmMenuChar)
				{
					if (active2.HandleMenuMsg((uint)message, wParam, lParam) != 0)
					{
						return false;
					}
					// 描画と大きさの問い合わせは TRUE を返す決まり。
					result = message == WmInitMenuPopup ? IntPtr.Zero : (IntPtr)1;
					return true;
				}
			}
			catch (Exception)
			{
				// 行儀の悪いシェル拡張があっても、メニューの表示は続ける。
			}
			return false;
		}

		/// <summary>
		/// paths(同じフォルダの中の項目の絶対パス)のメニューを、画面の座標(物理ピクセル)に出す。
		/// intercept は選ばれた動詞(open、rename など。ない項目は null)を受け取り、自分で処理したら true を返す。
		/// </summary>
		public static void Show(IntPtr hwnd, IList<string> paths, int x, int y, bool canRename, bool extended, bool control, Func<string, bool> intercept)
		{
			if (paths == null || paths.Count == 0)
			{
				return;
			}
			var pidls = new List<IntPtr>();
			var folderPointer = IntPtr.Zero;
			var menuPointer = IntPtr.Zero;
			var menuHandle = IntPtr.Zero;
			IShellFolder folder = null;
			IContextMenu menu = null;
			try
			{
				foreach (var path in paths)
				{
					var hr = ShellNative.SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _);
					if (hr != 0)
					{
						throw new InvalidOperationException($"{path} を扱えません: {Marshal.GetExceptionForHR(hr)?.Message}");
					}
					pidls.Add(pidl);
				}

				var folderId = typeof(IShellFolder).GUID;
				Check(ShellNative.SHBindToParent(pidls[0], ref folderId, out folderPointer, out _));
				folder = (IShellFolder)Marshal.GetObjectForIUnknown(folderPointer);

				var children = pidls.Select(ShellNative.ILFindLastID).ToArray();
				var menuId = typeof(IContextMenu).GUID;
				Check(folder.GetUIObjectOf(hwnd, (uint)children.Length, children, ref menuId, IntPtr.Zero, out menuPointer));
				menu = (IContextMenu)Marshal.GetObjectForIUnknown(menuPointer);

				menuHandle = ShellNative.CreatePopupMenu();
				var flags = CmfExplore | (canRename ? CmfCanRename : 0) | (extended ? CmfExtendedVerbs : 0);
				Check(menu.QueryContextMenu(menuHandle, 0, FirstId, LastId, flags));

				int id;
				active3 = menu as IContextMenu3;
				active2 = menu as IContextMenu2;
				try
				{
					// 前面のウィンドウでないと、メニューの外をクリックしても閉じない。
					ShellNative.SetForegroundWindow(hwnd);
					id = ShellNative.TrackPopupMenuEx(menuHandle, TpmReturnCmd | TpmRightButton, x, y, hwnd, IntPtr.Zero);
					ShellNative.PostMessage(hwnd, 0, IntPtr.Zero, IntPtr.Zero);
				}
				finally
				{
					active2 = null;
					active3 = null;
				}
				if (id < FirstId)
				{
					return;
				}
				var offset = (uint)id - FirstId;
				if (intercept != null && intercept(GetVerb(menu, offset)))
				{
					return;
				}
				Invoke(menu, hwnd, offset, Path.GetDirectoryName(paths[0]), x, y, extended, control);
			}
			finally
			{
				if (menuHandle != IntPtr.Zero)
				{
					ShellNative.DestroyMenu(menuHandle);
				}
				if (menu != null)
				{
					Marshal.FinalReleaseComObject(menu);
				}
				if (menuPointer != IntPtr.Zero)
				{
					Marshal.Release(menuPointer);
				}
				if (folder != null)
				{
					Marshal.FinalReleaseComObject(folder);
				}
				if (folderPointer != IntPtr.Zero)
				{
					Marshal.Release(folderPointer);
				}
				foreach (var pidl in pidls)
				{
					ShellNative.ILFree(pidl);
				}
			}
		}

		static void Check(int hr)
		{
			if (hr < 0)
			{
				Marshal.ThrowExceptionForHR(hr);
			}
		}

		/// <summary>項目の動詞(open、rename、delete など)。ない項目や取れない場合は null。</summary>
		static string GetVerb(IContextMenu menu, uint offset)
		{
			const int length = 256;
			var buffer = Marshal.AllocHGlobal(length * 2);
			try
			{
				Marshal.WriteInt16(buffer, 0);
				if (menu.GetCommandString((UIntPtr)offset, GcsVerbW, IntPtr.Zero, buffer, length) != 0)
				{
					return null;
				}
				var verb = Marshal.PtrToStringUni(buffer);
				return string.IsNullOrEmpty(verb) ? null : verb;
			}
			catch (Exception)
			{
				return null;
			}
			finally
			{
				Marshal.FreeHGlobal(buffer);
			}
		}

		static void Invoke(IContextMenu menu, IntPtr hwnd, uint offset, string directory, int x, int y, bool shift, bool control)
		{
			var directoryAnsi = directory != null ? Marshal.StringToHGlobalAnsi(directory) : IntPtr.Zero;
			var directoryUnicode = directory != null ? Marshal.StringToHGlobalUni(directory) : IntPtr.Zero;
			try
			{
				var info = new CMINVOKECOMMANDINFOEX
				{
					cbSize = Marshal.SizeOf(typeof(CMINVOKECOMMANDINFOEX)),
					fMask = CmicMaskUnicode | CmicMaskPtInvoke | (shift ? CmicMaskShiftDown : 0) | (control ? CmicMaskControlDown : 0),
					hwnd = hwnd,
					// 動詞の文字列ではなく、項目の番号(MAKEINTRESOURCE)で呼ぶ。
					lpVerb = (IntPtr)offset,
					lpVerbW = (IntPtr)offset,
					lpDirectory = directoryAnsi,
					lpDirectoryW = directoryUnicode,
					nShow = 1,
					ptInvoke = new POINT { X = x, Y = y },
				};
				var hr = menu.InvokeCommand(ref info);
				if (hr < 0 && hr != ShellNative.ErrorCancelled)
				{
					Marshal.ThrowExceptionForHR(hr);
				}
			}
			finally
			{
				if (directoryAnsi != IntPtr.Zero)
				{
					Marshal.FreeHGlobal(directoryAnsi);
				}
				if (directoryUnicode != IntPtr.Zero)
				{
					Marshal.FreeHGlobal(directoryUnicode);
				}
			}
		}

		/// <summary>マウスの位置(物理ピクセル)。</summary>
		public static void GetCursor(out int x, out int y)
		{
			ShellNative.GetCursorPos(out var point);
			x = point.X;
			y = point.Y;
		}
	}
}
