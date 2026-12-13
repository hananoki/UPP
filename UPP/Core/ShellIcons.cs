using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace UPP.Core
{
	/// <summary>
	/// エクスプローラと同じ小さいアイコン。ほとんどは拡張子ごとに決まるので拡張子で覚えておき、
	/// 中身でアイコンが変わるもの(.exe、.lnk など)だけファイルごとに取る。画面のスレッドから呼ぶ。
	/// </summary>
	static class ShellIcons
	{
		const uint ShgfiIcon = 0x100;
		const uint ShgfiSmallIcon = 0x1;
		const uint ShgfiUseFileAttributes = 0x10;
		const uint FileAttributeDirectory = 0x10;
		const uint FileAttributeNormal = 0x80;

		static readonly HashSet<string> PerFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
		{
			".exe", ".ico", ".lnk", ".url", ".cur", ".ani", ".scr", ".msc",
		};

		static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

		public static ImageSource Folder => Get(null, true);

		public static ImageSource Get(string path, bool isDir)
		{
			string key;
			string query;
			uint flags = ShgfiIcon | ShgfiSmallIcon;
			uint attributes;
			if (isDir)
			{
				key = "<dir>";
				query = "folder";
				attributes = FileAttributeDirectory;
				flags |= ShgfiUseFileAttributes;
			}
			else
			{
				var extension = "";
				try
				{
					extension = Path.GetExtension(path) ?? "";
				}
				catch (ArgumentException)
				{
				}
				attributes = FileAttributeNormal;
				if (PerFile.Contains(extension))
				{
					key = path;
					query = path;
				}
				else
				{
					// 実際のファイルを見ずに、拡張子の関連付けだけで決める(速い)。
					key = extension.Length > 0 ? extension : "<file>";
					query = "file" + extension;
					flags |= ShgfiUseFileAttributes;
				}
			}
			if (cache.TryGetValue(key, out var image))
			{
				return image;
			}
			image = Load(query, attributes, flags);
			cache[key] = image;
			return image;
		}

		static ImageSource Load(string path, uint attributes, uint flags)
		{
			var info = new SHFILEINFO();
			try
			{
				ShellNative.SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), flags);
				if (info.hIcon == IntPtr.Zero)
				{
					return null;
				}
				var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
				source.Freeze();
				return source;
			}
			catch (Exception)
			{
				return null;
			}
			finally
			{
				if (info.hIcon != IntPtr.Zero)
				{
					ShellNative.DestroyIcon(info.hIcon);
				}
			}
		}
	}
}
