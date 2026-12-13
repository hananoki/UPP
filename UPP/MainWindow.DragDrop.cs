using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using UPP.Core;

namespace UPP
{
	/// <summary>
	/// ドラッグ&ドロップ。一覧から外へ出せて、外から一覧とツリーのフォルダへ入れられる。
	/// </summary>
	public partial class MainWindow
	{
		Point fileDragStart;
		FileRow fileDragRow;
		bool fileDragArmed;
		/// <summary>複数選んだ項目をつかんだ。ドラッグせずに離したら、その項目だけを選ぶ。</summary>
		bool fileClickPending;
		/// <summary>この一覧から始めたドラッグの項目。ドラッグ中だけ設定する。</summary>
		string[] draggingPaths;
		RowBase dropTargetRow;

		void FileList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
		{
			fileDragArmed = false;
			fileClickPending = false;
			if (e.ClickCount != 1)
			{
				return;
			}
			var item = FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject);
			if (!(item?.DataContext is FileRow row))
			{
				return;
			}
			fileDragArmed = true;
			fileDragStart = e.GetPosition(FileList);
			fileDragRow = row;
			if (item.IsSelected && FileList.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
			{
				// 押した時点で選択を1つにすると、複数の項目をまとめてドラッグできない。
				fileClickPending = true;
				e.Handled = true;
				item.Focus();
			}
		}

		void FileList_PreviewMouseMove(object sender, MouseEventArgs e)
		{
			if (!fileDragArmed || e.LeftButton != MouseButtonState.Pressed)
			{
				return;
			}
			var position = e.GetPosition(FileList);
			if (Math.Abs(position.X - fileDragStart.X) < SystemParameters.MinimumHorizontalDragDistance
				&& Math.Abs(position.Y - fileDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
			{
				return;
			}
			fileDragArmed = false;
			fileClickPending = false;
			StartFileDrag();
		}

		void FileList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
		{
			if (fileClickPending && fileDragRow != null && fileRows.Contains(fileDragRow))
			{
				FileList.SelectedItem = fileDragRow;
			}
			fileDragArmed = false;
			fileClickPending = false;
		}

		void StartFileDrag()
		{
			var paths = SelectedFilePaths();
			if (paths.Length == 0)
			{
				return;
			}
			// 一覧の範囲選択のためのマウスの捕捉を外してから、ドラッグを始める。
			Mouse.Capture(null);
			draggingPaths = paths;
			try
			{
				DragDrop.DoDragDrop(FileList, new DataObject(DataFormats.FileDrop, paths), DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
			}
			catch (Exception error)
			{
				Toast(error.Message);
			}
			finally
			{
				draggingPaths = null;
				SetDropTarget(null);
			}
		}

		void SetDropTarget(RowBase row)
		{
			if (dropTargetRow == row)
			{
				return;
			}
			if (dropTargetRow != null)
			{
				dropTargetRow.IsDropTarget = false;
			}
			dropTargetRow = row;
			if (row != null)
			{
				row.IsDropTarget = true;
			}
		}

		/// <summary>プロジェクトの外の .uproject 1つだけなら、ウィンドウの処理(プロジェクトを開く)に任せる。</summary>
		bool LeaveToWindow(string[] files)
		{
			if (draggingPaths != null || files.Length != 1 || !ProjectPaths.IsProjectFile(files[0]))
			{
				return false;
			}
			return project == null || !FileOperations.IsSameOrInside(Path.GetDirectoryName(files[0]) ?? "", ProjectDir);
		}

		static bool SameDrive(string a, string b)
		{
			try
			{
				return string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase);
			}
			catch (Exception)
			{
				return false;
			}
		}

		/// <summary>エクスプローラと同じ決め方。Ctrl でコピー、Shift で移動、どちらもなければ同じドライブなら移動、違えばコピー。</summary>
		static DragDropEffects ChooseDropEffect(DragEventArgs e, string[] files, string target)
		{
			if (files.Any(path => FileOperations.IsSameOrInside(target, path)))
			{
				return DragDropEffects.None;
			}
			DragDropEffects effect;
			if ((e.KeyStates & DragDropKeyStates.ControlKey) != 0)
			{
				effect = DragDropEffects.Copy;
			}
			else if ((e.KeyStates & DragDropKeyStates.ShiftKey) != 0)
			{
				effect = DragDropEffects.Move;
			}
			else
			{
				effect = SameDrive(files[0], target) ? DragDropEffects.Move : DragDropEffects.Copy;
			}
			if ((e.AllowedEffects & effect) == 0)
			{
				effect = (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy
					: (e.AllowedEffects & DragDropEffects.Move) != 0 ? DragDropEffects.Move
					: DragDropEffects.None;
			}
			if (effect == DragDropEffects.Move && files.All(path => FileOperations.SameDir(Path.GetDirectoryName(path), target)))
			{
				return DragDropEffects.None;
			}
			return effect;
		}

		/// <summary>target は相対パスのフォルダ。null ならここには落とせない。</summary>
		void HandleDragOver(DragEventArgs e, string target, RowBase row)
		{
			var files = DroppedFiles(e);
			if (project == null || files == null || files.Length == 0 || LeaveToWindow(files))
			{
				SetDropTarget(null);
				return;
			}
			e.Handled = true;
			var effect = DragDropEffects.None;
			if (target != null)
			{
				try
				{
					effect = ChooseDropEffect(e, files, FullPath(target));
				}
				catch (Exception)
				{
					effect = DragDropEffects.None;
				}
			}
			e.Effects = effect;
			SetDropTarget(effect != DragDropEffects.None ? row : null);
		}

		void HandleDrop(DragEventArgs e, string target)
		{
			SetDropTarget(null);
			var files = DroppedFiles(e);
			if (project == null || files == null || files.Length == 0 || LeaveToWindow(files))
			{
				return;
			}
			e.Handled = true;
			e.Effects = DragDropEffects.None;
			if (target == null)
			{
				return;
			}
			DragDropEffects effect;
			try
			{
				effect = ChooseDropEffect(e, files, FullPath(target));
			}
			catch (Exception error)
			{
				Toast(error.Message);
				return;
			}
			if (effect == DragDropEffects.None)
			{
				return;
			}
			// 移動はこちらで行うので、ドラッグ元には何もしなかったと返す(ドラッグ元が元のファイルを消さないように)。
			e.Effects = effect == DragDropEffects.Copy ? DragDropEffects.Copy : DragDropEffects.None;
			var list = files.ToList();
			var move = effect == DragDropEffects.Move;
			// ドラッグ元(エクスプローラなど)を待たせないよう、ドロップを終えてから行う。
			Dispatcher.BeginInvoke(new Action(() => TransferFiles(list, target, move)), DispatcherPriority.Background);
		}

		/// <summary>一覧のフォルダの行の上ならそのフォルダ、ほかは表示中のフォルダ。</summary>
		string FileDropTarget(DragEventArgs e, out RowBase row)
		{
			row = null;
			if (FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject)?.DataContext is FileRow fileRow && fileRow.IsDir)
			{
				var path = FileTree.Join(listPath, fileRow.Name);
				var dragged = draggingPaths != null && draggingPaths.Any(item => FileOperations.SameDir(item, FullPath(path)));
				if (!dragged)
				{
					row = fileRow;
					return path;
				}
			}
			return listPath;
		}

		void FileList_DragOver(object sender, DragEventArgs e)
		{
			var target = FileDropTarget(e, out var row);
			HandleDragOver(e, target, row);
		}

		void FileList_Drop(object sender, DragEventArgs e)
		{
			HandleDrop(e, FileDropTarget(e, out _));
		}

		void Explorer_DragLeave(object sender, DragEventArgs e)
		{
			SetDropTarget(null);
		}

		/// <summary>ツリーの行の上ならそのフォルダ(.uproject の行はプロジェクトのフォルダ)。行の外とファイル(.code-workspace)の行には落とせない。</summary>
		static string TreeDropTarget(DragEventArgs e, out RowBase row)
		{
			row = null;
			if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext is TreeRow treeRow && !treeRow.IsFile)
			{
				row = treeRow;
				return treeRow.IsProject ? "" : treeRow.Key;
			}
			return null;
		}

		void FolderTree_DragOver(object sender, DragEventArgs e)
		{
			var target = TreeDropTarget(e, out var row);
			HandleDragOver(e, target, row);
		}

		void FolderTree_Drop(object sender, DragEventArgs e)
		{
			HandleDrop(e, TreeDropTarget(e, out _));
		}
	}
}
