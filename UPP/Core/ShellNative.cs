using System;
using System.Runtime.InteropServices;

namespace UPP.Core
{
	/* シェル連携(右クリックメニュー、ファイル操作、アイコン、フォルダ選択)で使う COM と Win32 の宣言。 */

	[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	interface IShellItem
	{
		void BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid riid, out IntPtr result);
		void GetParent(out IShellItem parent);
		void GetDisplayName(uint sigdn, out IntPtr name);
		void GetAttributes(uint mask, out uint attributes);
		void Compare(IShellItem other, uint hint, out int order);
	}

	/// <summary>使う所(GetUIObjectOf)まで順番どおりに宣言する。</summary>
	[ComImport, Guid("000214E6-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	interface IShellFolder
	{
		[PreserveSig]
		int ParseDisplayName(IntPtr hwnd, IntPtr bindContext, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr eaten, out IntPtr pidl, IntPtr attributes);
		[PreserveSig]
		int EnumObjects(IntPtr hwnd, int flags, out IntPtr enumIdList);
		[PreserveSig]
		int BindToObject(IntPtr pidl, IntPtr bindContext, ref Guid riid, out IntPtr result);
		[PreserveSig]
		int BindToStorage(IntPtr pidl, IntPtr bindContext, ref Guid riid, out IntPtr result);
		[PreserveSig]
		int CompareIDs(IntPtr lParam, IntPtr pidl1, IntPtr pidl2);
		[PreserveSig]
		int CreateViewObject(IntPtr hwndOwner, ref Guid riid, out IntPtr result);
		[PreserveSig]
		int GetAttributesOf(uint count, IntPtr pidls, ref uint attributes);
		[PreserveSig]
		int GetUIObjectOf(IntPtr hwndOwner, uint count, [MarshalAs(UnmanagedType.LPArray)] IntPtr[] pidls, ref Guid riid, IntPtr reserved, out IntPtr result);
	}

	[ComImport, Guid("000214E4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	interface IContextMenu
	{
		[PreserveSig]
		int QueryContextMenu(IntPtr menu, uint index, uint firstId, uint lastId, uint flags);
		[PreserveSig]
		int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
		[PreserveSig]
		int GetCommandString(UIntPtr command, uint type, IntPtr reserved, IntPtr name, uint length);
	}

	/// <summary>COM のインターフェースの継承は、基底のメソッドも順番どおりに並べ直す。</summary>
	[ComImport, Guid("000214F4-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	interface IContextMenu2
	{
		[PreserveSig]
		int QueryContextMenu(IntPtr menu, uint index, uint firstId, uint lastId, uint flags);
		[PreserveSig]
		int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
		[PreserveSig]
		int GetCommandString(UIntPtr command, uint type, IntPtr reserved, IntPtr name, uint length);
		[PreserveSig]
		int HandleMenuMsg(uint message, IntPtr wParam, IntPtr lParam);
	}

	[ComImport, Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	interface IContextMenu3
	{
		[PreserveSig]
		int QueryContextMenu(IntPtr menu, uint index, uint firstId, uint lastId, uint flags);
		[PreserveSig]
		int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
		[PreserveSig]
		int GetCommandString(UIntPtr command, uint type, IntPtr reserved, IntPtr name, uint length);
		[PreserveSig]
		int HandleMenuMsg(uint message, IntPtr wParam, IntPtr lParam);
		[PreserveSig]
		int HandleMenuMsg2(uint message, IntPtr wParam, IntPtr lParam, out IntPtr result);
	}

	[ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	interface IFileOperation
	{
		[PreserveSig]
		int Advise(IntPtr sink, out uint cookie);
		[PreserveSig]
		int Unadvise(uint cookie);
		[PreserveSig]
		int SetOperationFlags(uint flags);
		[PreserveSig]
		int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
		[PreserveSig]
		int SetProgressDialog(IntPtr dialog);
		[PreserveSig]
		int SetProperties(IntPtr properties);
		[PreserveSig]
		int SetOwnerWindow(IntPtr owner);
		[PreserveSig]
		int ApplyPropertiesToItem(IShellItem item);
		[PreserveSig]
		int ApplyPropertiesToItems(IntPtr items);
		[PreserveSig]
		int RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string newName, IntPtr sink);
		[PreserveSig]
		int RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string newName);
		[PreserveSig]
		int MoveItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string newName, IntPtr sink);
		[PreserveSig]
		int MoveItems(IntPtr items, IShellItem destination);
		[PreserveSig]
		int CopyItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string newName, IntPtr sink);
		[PreserveSig]
		int CopyItems(IntPtr items, IShellItem destination);
		[PreserveSig]
		int DeleteItem(IShellItem item, IntPtr sink);
		[PreserveSig]
		int DeleteItems(IntPtr items);
		[PreserveSig]
		int NewItem(IShellItem destination, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string template, IntPtr sink);
		[PreserveSig]
		int PerformOperations();
		[PreserveSig]
		int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
	}

	[ComImport, Guid("3AD05575-8857-4850-9277-11B85BDB8E09")]
	class FileOperationCom
	{
	}

	[StructLayout(LayoutKind.Sequential)]
	struct POINT
	{
		public int X;
		public int Y;
	}

	/// <summary>文字列はすべて自分で確保したポインタで渡す(ANSI と Unicode の両方の欄がある)。</summary>
	[StructLayout(LayoutKind.Sequential)]
	struct CMINVOKECOMMANDINFOEX
	{
		public int cbSize;
		public uint fMask;
		public IntPtr hwnd;
		public IntPtr lpVerb;
		public IntPtr lpParameters;
		public IntPtr lpDirectory;
		public int nShow;
		public uint dwHotKey;
		public IntPtr hIcon;
		public IntPtr lpTitle;
		public IntPtr lpVerbW;
		public IntPtr lpParametersW;
		public IntPtr lpDirectoryW;
		public IntPtr lpTitleW;
		public POINT ptInvoke;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	struct SHFILEINFO
	{
		public IntPtr hIcon;
		public int iIcon;
		public uint dwAttributes;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
		public string szDisplayName;
		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
		public string szTypeName;
	}

	static class ShellNative
	{
		public const int ErrorCancelled = unchecked((int)0x800704C7);

		[DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
		public static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid riid, out IShellItem item);

		[DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
		public static extern int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr pidl, uint attributesIn, out uint attributesOut);

		[DllImport("shell32.dll", PreserveSig = true)]
		public static extern int SHBindToParent(IntPtr pidl, ref Guid riid, out IntPtr result, out IntPtr lastPidl);

		[DllImport("shell32.dll")]
		public static extern IntPtr ILFindLastID(IntPtr pidl);

		[DllImport("shell32.dll")]
		public static extern void ILFree(IntPtr pidl);

		[DllImport("shell32.dll", PreserveSig = true)]
		public static extern int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr[] items, uint flags);

		[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
		public static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

		[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool SHObjectProperties(IntPtr hwnd, uint type, string name, string page);

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool DestroyIcon(IntPtr icon);

		[DllImport("user32.dll")]
		public static extern IntPtr CreatePopupMenu();

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool DestroyMenu(IntPtr menu);

		[DllImport("user32.dll")]
		public static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr parameters);

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool GetCursorPos(out POINT point);

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool SetForegroundWindow(IntPtr hwnd);

		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		public static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

		/// <summary>パスから IShellItem を作る。作れなければ例外。</summary>
		public static IShellItem CreateItem(string path)
		{
			var iid = typeof(IShellItem).GUID;
			var hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var item);
			if (hr != 0 || item == null)
			{
				throw new InvalidOperationException($"{path} を扱えません: {Marshal.GetExceptionForHR(hr)?.Message}");
			}
			return item;
		}
	}
}
