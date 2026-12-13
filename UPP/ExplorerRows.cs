using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace UPP
{
	public abstract class RowBase : INotifyPropertyChanged
	{
		public event PropertyChangedEventHandler PropertyChanged;

		protected void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
		{
			if (EqualityComparer<T>.Default.Equals(field, value))
			{
				return;
			}
			field = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
		}

		protected void Notify(string name)
		{
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
		}

		ImageSource icon;
		bool isDropTarget;

		/// <summary>シェルのアイコン(ShellIcons)。</summary>
		public ImageSource Icon
		{
			get => icon;
			set => Set(ref icon, value);
		}

		/// <summary>ドラッグ中にこの行の上にいる(ここへドロップする)。</summary>
		public bool IsDropTarget
		{
			get => isDropTarget;
			set => Set(ref isDropTarget, value);
		}

		/// <summary>
		/// target を source と同じ並びにする。同じ行のオブジェクトは使い回すので、選択やスクロール位置が保たれる。
		/// </summary>
		public static void Sync<T>(ObservableCollection<T> target, IList<T> source) where T : class
		{
			for (var i = 0; i < source.Count; i++)
			{
				if (i < target.Count && ReferenceEquals(target[i], source[i]))
				{
					continue;
				}
				var index = -1;
				for (var j = i + 1; j < target.Count; j++)
				{
					if (ReferenceEquals(target[j], source[i]))
					{
						index = j;
						break;
					}
				}
				if (index >= 0)
				{
					target.Move(index, i);
				}
				else
				{
					target.Insert(i, source[i]);
				}
			}
			while (target.Count > source.Count)
			{
				target.RemoveAt(target.Count - 1);
			}
		}
	}

	/// <summary>
	/// エクスプローラの左のツリーの1行。ツリーは字下げした平らな一覧で表す。
	/// Key は .uproject の行なら ProjectKey、.uproject と同じ所のファイル(.code-workspace)なら FileKeyPrefix + ファイル名、
	/// フォルダならプロジェクトのフォルダからの相対パス。
	/// </summary>
	public sealed class TreeRow : RowBase
	{
		/// <summary>.uproject の行。フォルダのパスには ":" が入らないので、区別できる。</summary>
		public const string ProjectKey = ":project";
		/// <summary>.uproject と同じ所のファイル(.code-workspace)の行の Key の頭。</summary>
		public const string FileKeyPrefix = ":file:";

		string name;
		int level;
		bool hasChildren;
		bool expanded;

		public string Key { get; }
		public bool IsProject { get; }
		/// <summary>.uproject と同じ所のファイル(.code-workspace)の行。</summary>
		public bool IsFile => IsFileKey(Key);
		/// <summary>IsFile の行のファイルのフルパス。</summary>
		public string FilePath { get; set; }
		public string ToolTip { get; set; }

		public TreeRow(string key, bool isProject)
		{
			Key = key;
			IsProject = isProject;
		}

		public static string FileKey(string name)
		{
			return FileKeyPrefix + name;
		}

		public static bool IsFileKey(string key)
		{
			return key != null && key.StartsWith(FileKeyPrefix, StringComparison.Ordinal);
		}

		public string Name
		{
			get => name;
			set => Set(ref name, value);
		}

		public int Level
		{
			get => level;
			set
			{
				Set(ref level, value);
				Notify(nameof(Indent));
			}
		}

		public bool HasChildren
		{
			get => hasChildren;
			set
			{
				Set(ref hasChildren, value);
				Notify(nameof(TwistyVisibility));
			}
		}

		public bool Expanded
		{
			get => expanded;
			set
			{
				Set(ref expanded, value);
				Notify(nameof(TwistyAngle));
			}
		}

		public Thickness Indent => new Thickness((Level - 1) * 14, 0, 0, 0);
		public Visibility TwistyVisibility => HasChildren ? Visibility.Visible : Visibility.Hidden;
		/// <summary>閉じているときは ▶(▼を -90度)、開いているときは ▼。</summary>
		public double TwistyAngle => Expanded ? 0 : -90;
	}

	/// <summary>エクスプローラの右の一覧の1行。</summary>
	public sealed class FileRow : RowBase
	{
		string modified;

		public string Name { get; }
		public bool IsDir { get; }

		public FileRow(string name, bool isDir)
		{
			Name = name;
			IsDir = isDir;
		}

		public string Modified
		{
			get => modified;
			set => Set(ref modified, value);
		}
	}
}
