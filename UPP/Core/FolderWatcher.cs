using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Threading;

namespace UPP.Core
{
	/// <summary>
	/// プロジェクトのフォルダ配下を監視し、中身が変わったフォルダを Interval ごとにまとめて知らせる。
	/// パスは .uproject のあるフォルダからの相対で、区切りは \。ルート自身は ""。
	/// ビルド中などに大量の通知が来ても、Interval より多くは知らせない。
	/// 通知が多すぎて取りこぼしたときは、null(すべて読み直す)を知らせる。
	/// </summary>
	sealed class FolderWatcher : IDisposable
	{
		static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(300);

		readonly string root;
		readonly FileSystemWatcher watcher;
		readonly DispatcherTimer timer;
		readonly Action<ICollection<string>> changed;
		readonly object gate = new object();
		HashSet<string> pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		bool overflow;
		bool scheduled;
		volatile bool disposed;

		/// <summary>changed は画面のスレッドで呼ばれる。監視できなければ例外。</summary>
		public FolderWatcher(string root, Dispatcher dispatcher, Action<ICollection<string>> changed)
		{
			this.root = root.TrimEnd('\\');
			this.changed = changed;
			timer = new DispatcherTimer(Interval, DispatcherPriority.Background, (sender, e) => Flush(), dispatcher);
			timer.Stop();
			watcher = new FileSystemWatcher(this.root)
			{
				IncludeSubdirectories = true,
				NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
				InternalBufferSize = 64 * 1024,
			};
			watcher.Created += OnChanged;
			watcher.Deleted += OnChanged;
			watcher.Changed += OnChanged;
			watcher.Renamed += OnRenamed;
			watcher.Error += OnError;
			watcher.EnableRaisingEvents = true;
		}

		void Add(string fullPath)
		{
			var dir = Path.GetDirectoryName(fullPath);
			if (dir == null)
			{
				return;
			}
			string relative;
			if (string.Equals(dir.TrimEnd('\\'), root, StringComparison.OrdinalIgnoreCase))
			{
				relative = "";
			}
			else if (dir.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
			{
				relative = dir.Substring(root.Length + 1);
			}
			else
			{
				return;
			}
			lock (gate)
			{
				pending.Add(relative);
			}
		}

		void OnChanged(object sender, FileSystemEventArgs e)
		{
			Add(e.FullPath);
			Kick();
		}

		void OnRenamed(object sender, RenamedEventArgs e)
		{
			Add(e.OldFullPath);
			Add(e.FullPath);
			Kick();
		}

		void OnError(object sender, ErrorEventArgs e)
		{
			lock (gate)
			{
				overflow = true;
			}
			Kick();
		}

		/// <summary>
		/// 最初の通知から Interval 待ってまとめる。待っている間の通知は同じ回にまとまる。
		/// 画面のスレッドへ頼むのは1回分だけにし、ビルド中の大量の通知で画面を詰まらせない。
		/// </summary>
		void Kick()
		{
			lock (gate)
			{
				if (scheduled)
				{
					return;
				}
				scheduled = true;
			}
			timer.Dispatcher.BeginInvoke(new Action(() =>
			{
				if (!disposed)
				{
					timer.Start();
				}
			}), DispatcherPriority.Background);
		}

		void Flush()
		{
			timer.Stop();
			HashSet<string> dirs;
			bool all;
			lock (gate)
			{
				dirs = pending;
				all = overflow;
				pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
				overflow = false;
				scheduled = false;
			}
			if (disposed)
			{
				return;
			}
			if (all)
			{
				changed(null);
			}
			else if (dirs.Count > 0)
			{
				changed(dirs);
			}
		}

		public void Dispose()
		{
			disposed = true;
			watcher.EnableRaisingEvents = false;
			watcher.Dispose();
			timer.Stop();
		}
	}
}
