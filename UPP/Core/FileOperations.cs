using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace UPP.Core
{
	/// <summary>
	/// エクスプローラと同じファイル操作(IFileOperation)。進行状況、上書きの確認、エラーの表示はシェルが出す。
	/// エクスプローラの Ctrl+Z で元に戻せるよう、元に戻す記録も残す。
	/// </summary>
	static class FileOperations
	{
		const uint FofRenameOnCollision = 0x8;
		const uint FofNoConfirmation = 0x10;
		const uint FofAllowUndo = 0x40;
		const uint FofNoConfirmMkdir = 0x200;
		const uint FofWantNukeWarning = 0x4000;
		const uint FofxRecycleOnDelete = 0x00080000;
		const uint FofxAddUndoRecord = 0x20000000;

		const int CopyEngineUserCancelled = unchecked((int)0x80270000);

		/// <summary>ごみ箱へ移す(recycle が false なら完全に削除する)。最後まで行えたら true。</summary>
		/// <remarks>confirmed なら、シェルの確認は出さない(こちらで確認したとき)。ごみ箱に入らないときの警告は出る(FOF_WANTNUKEWARNING)。</remarks>
		public static bool Delete(IntPtr owner, IEnumerable<string> paths, bool recycle, bool confirmed = false)
		{
			var flags = recycle ? FofAllowUndo | FofxRecycleOnDelete | FofxAddUndoRecord | FofWantNukeWarning : FofWantNukeWarning;
			if (confirmed)
			{
				flags |= FofNoConfirmation;
			}
			return Run(owner, flags, paths, (operation, item) => operation.DeleteItem(item, IntPtr.Zero));
		}

		/// <summary>destination(フォルダ)へコピーする。同じフォルダへのコピーは「- コピー」の名前で複製する。</summary>
		public static bool Copy(IntPtr owner, IList<string> paths, string destination)
		{
			var flags = FofAllowUndo | FofxAddUndoRecord | FofNoConfirmMkdir | (paths.Any(path => SameDir(Path.GetDirectoryName(path), destination)) ? FofRenameOnCollision : 0);
			using (var target = new ItemHandle(destination))
			{
				return Run(owner, flags, paths, (operation, item) => operation.CopyItem(item, target.Item, null, IntPtr.Zero));
			}
		}

		/// <summary>destination(フォルダ)へ移動する。すでにそこにある項目は何もしない。</summary>
		public static bool Move(IntPtr owner, IList<string> paths, string destination)
		{
			var targets = paths.Where(path => !SameDir(Path.GetDirectoryName(path), destination)).ToList();
			if (targets.Count == 0)
			{
				return true;
			}
			using (var target = new ItemHandle(destination))
			{
				return Run(owner, FofAllowUndo | FofxAddUndoRecord | FofNoConfirmMkdir, targets, (operation, item) => operation.MoveItem(item, target.Item, null, IntPtr.Zero));
			}
		}

		/// <summary>項目ごとに決めた移動先(フォルダ)へ、1回の操作でまとめて移動する。すでにそこにある項目は何もしない。</summary>
		public static bool MoveEach(IntPtr owner, IList<KeyValuePair<string, string>> moves)
		{
			var targets = moves.Where(move => !SameDir(Path.GetDirectoryName(move.Key), move.Value)).ToList();
			if (targets.Count == 0)
			{
				return true;
			}
			var destinations = new Dictionary<string, ItemHandle>(StringComparer.OrdinalIgnoreCase);
			try
			{
				foreach (var move in targets)
				{
					var key = move.Value.TrimEnd('\\');
					if (!destinations.ContainsKey(key))
					{
						destinations[key] = new ItemHandle(move.Value);
					}
				}
				var destinationOf = targets.ToDictionary(move => move.Key, move => destinations[move.Value.TrimEnd('\\')], StringComparer.OrdinalIgnoreCase);
				return Run(owner, FofAllowUndo | FofxAddUndoRecord | FofNoConfirmMkdir, targets.Select(move => move.Key),
					(operation, item, path) => operation.MoveItem(item, destinationOf[path].Item, null, IntPtr.Zero));
			}
			finally
			{
				foreach (var handle in destinations.Values)
				{
					handle.Dispose();
				}
			}
		}

		/// <summary>名前を変える(name は新しい名前だけ)。</summary>
		public static bool Rename(IntPtr owner, string path, string name)
		{
			return Run(owner, FofAllowUndo | FofxAddUndoRecord, new[] { path }, (operation, item) => operation.RenameItem(item, name, IntPtr.Zero));
		}

		public static bool SameDir(string a, string b)
		{
			return string.Equals((a ?? "").TrimEnd('\\'), (b ?? "").TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
		}

		/// <summary>folder が path 自身かその中か(フォルダを自分の中へ移すのを防ぐ)。</summary>
		public static bool IsSameOrInside(string folder, string path)
		{
			var a = folder.TrimEnd('\\');
			var b = path.TrimEnd('\\');
			return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) || a.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase);
		}

		static bool Run(IntPtr owner, uint flags, IEnumerable<string> paths, Func<IFileOperation, IShellItem, int> add)
		{
			return Run(owner, flags, paths, (operation, item, path) => add(operation, item));
		}

		static bool Run(IntPtr owner, uint flags, IEnumerable<string> paths, Func<IFileOperation, IShellItem, string, int> add)
		{
			var operation = (IFileOperation)new FileOperationCom();
			var items = new List<IShellItem>();
			try
			{
				Check(operation.SetOwnerWindow(owner));
				Check(operation.SetOperationFlags(flags));
				foreach (var path in paths)
				{
					var item = ShellNative.CreateItem(path);
					items.Add(item);
					Check(add(operation, item, path));
				}
				if (items.Count == 0)
				{
					return true;
				}
				var hr = operation.PerformOperations();
				operation.GetAnyOperationsAborted(out var aborted);
				if (hr == ShellNative.ErrorCancelled || hr == CopyEngineUserCancelled || aborted)
				{
					return false;
				}
				Check(hr);
				return true;
			}
			finally
			{
				foreach (var item in items)
				{
					Marshal.FinalReleaseComObject(item);
				}
				Marshal.FinalReleaseComObject(operation);
			}
		}

		static void Check(int hr)
		{
			if (hr < 0)
			{
				throw new IOException($"ファイルを操作できません: {Marshal.GetExceptionForHR(hr)?.Message} (0x{hr:X8})");
			}
		}

		sealed class ItemHandle : IDisposable
		{
			public IShellItem Item { get; }

			public ItemHandle(string path)
			{
				Item = ShellNative.CreateItem(path);
			}

			public void Dispose()
			{
				Marshal.FinalReleaseComObject(Item);
			}
		}
	}
}
