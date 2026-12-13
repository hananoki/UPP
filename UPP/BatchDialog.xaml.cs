using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using UPP.Core;

namespace UPP
{
	/// <summary>バッチとコマンドの追加と編集。欄にはファイルやフォルダをドロップできる。</summary>
	public partial class BatchDialog : Window
	{
		readonly string projectDir;
		readonly bool isCommand;

		/// <summary>保存したときの値。Id は呼び出し側で決める。</summary>
		internal BatchButton Result { get; private set; }

		/// <summary>コマンドのとき、閉じたときの大きさ(最大化していたら元の大きさ)。バッチのときは 0。</summary>
		internal Size ClosedSize { get; private set; }

		/// <summary>isCommand ならコマンド(バッチファイルの欄と引数の欄の代わりに、コマンドの欄を出す)。</summary>
		internal BatchDialog(BatchButton source, string projectDir, bool isCommand)
		{
			InitializeComponent();
			this.projectDir = projectDir;
			this.isCommand = isCommand;
			var kind = isCommand ? "コマンド" : "バッチ";
			Title = source != null ? $"{kind}を編集" : $"{kind}を追加";
			PathBox.Text = source?.Path ?? "";
			LabelBox.Text = source?.Label ?? "";
			ArgsBox.Text = source?.Args ?? "";
			CwdBox.Text = source?.Cwd ?? "";
			CommandBox.Text = source?.Command ?? "";
			if (isCommand)
			{
				PathFields.Visibility = Visibility.Collapsed;
				ArgsFields.Visibility = Visibility.Collapsed;
				CommandFields.Visibility = Visibility.Visible;
				CwdLabel.Text = "作業フォルダ(省略するとプロジェクトのフォルダ)";
				// コマンドは長くなることがあるので、大きさを変えられるようにする。
				ResizeMode = ResizeMode.CanResizeWithGrip;
				MinWidth = 420;
				MinHeight = 360;
				Closing += (sender, e) =>
				{
					var bounds = WindowState == WindowState.Normal ? new Size(ActualWidth, ActualHeight) : RestoreBounds.Size;
					ClosedSize = new Size(Math.Round(bounds.Width), Math.Round(bounds.Height));
				};
			}
			Loaded += (sender, e) =>
			{
				if (isCommand && SizeToContent != SizeToContent.Manual)
				{
					// 覚えた大きさがないときは、中身に合わせて開いた大きさのまま、コマンドの欄が残りを埋めるようにする。
					SizeToContent = SizeToContent.Manual;
					CommandBox.Height = double.NaN;
				}
				var first = isCommand ? LabelBox : PathBox;
				first.Focus();
				first.SelectAll();
			};
		}

		/// <summary>コマンドのとき、覚えた大きさで開く。0 や小さすぎる値なら中身に合わせる。ShowDialog の前に呼ぶ。</summary>
		internal void SetCommandSize(double width, double height)
		{
			if (!isCommand || width < MinWidth || height < MinHeight)
			{
				return;
			}
			var area = SystemParameters.WorkArea;
			SizeToContent = SizeToContent.Manual;
			Width = Math.Min(width, area.Width);
			Height = Math.Min(height, area.Height);
			CommandBox.Height = double.NaN;
		}

		static string FileLabel(string path)
		{
			try
			{
				return Path.GetFileNameWithoutExtension(path.Trim().Trim('"'));
			}
			catch (ArgumentException)
			{
				return "";
			}
		}

		static string Unquote(string text)
		{
			text = text.Trim();
			return text.Length >= 2 && text.StartsWith("\"") && text.EndsWith("\"") ? text.Substring(1, text.Length - 2) : text;
		}

		/// <summary>参照やドロップの初期位置。入力済みのパスがあればその場所、なければプロジェクトのフォルダ。</summary>
		string InitialDir(string current)
		{
			try
			{
				if (!string.IsNullOrWhiteSpace(current))
				{
					var full = ProjectPaths.Resolve(projectDir, Unquote(current));
					if (Directory.Exists(full))
					{
						return full;
					}
					var parent = Path.GetDirectoryName(full);
					if (Directory.Exists(parent))
					{
						return parent;
					}
				}
			}
			catch (Exception)
			{
			}
			return projectDir;
		}

		void ShowError(string message)
		{
			ErrorText.Text = message;
			ErrorText.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
		}

		void BrowsePathButton_Click(object sender, RoutedEventArgs e)
		{
			var dialog = new OpenFileDialog
			{
				Filter = "バッチファイル (*.bat;*.cmd)|*.bat;*.cmd",
				InitialDirectory = InitialDir(PathBox.Text),
			};
			if (dialog.ShowDialog(this) == true)
			{
				PathBox.Text = dialog.FileName;
				if (string.IsNullOrWhiteSpace(LabelBox.Text))
				{
					LabelBox.Text = FileLabel(dialog.FileName);
				}
			}
		}

		void BrowseCwdButton_Click(object sender, RoutedEventArgs e)
		{
			try
			{
				var path = Shell.PickFolder(this, "作業フォルダを選択してください", InitialDir(CwdBox.Text));
				if (path != null)
				{
					CwdBox.Text = path;
				}
			}
			catch (Exception error)
			{
				ShowError($"フォルダを選べません: {error.Message}");
			}
		}

		void PathBox_LostFocus(object sender, RoutedEventArgs e)
		{
			if (string.IsNullOrWhiteSpace(LabelBox.Text) && !string.IsNullOrWhiteSpace(PathBox.Text))
			{
				LabelBox.Text = FileLabel(PathBox.Text);
			}
		}

		void PathBox_TextChanged(object sender, TextChangedEventArgs e)
		{
			PathPlaceholder.Visibility = PathBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
		}

		void CwdBox_TextChanged(object sender, TextChangedEventArgs e)
		{
			CwdPlaceholder.Visibility = CwdBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
		}

		/* ドロップ。TextBox は文字列のドロップしか受けないので、ファイルは Preview で受ける。 */

		static string FirstDropped(DragEventArgs e)
		{
			if (!e.Data.GetDataPresent(DataFormats.FileDrop))
			{
				return null;
			}
			var files = e.Data.GetData(DataFormats.FileDrop) as string[];
			return files != null && files.Length > 0 ? files[0] : null;
		}

		void FileBox_PreviewDragOver(object sender, DragEventArgs e)
		{
			var box = (TextBox)sender;
			var path = FirstDropped(e);
			e.Effects = path != null ? DragDropEffects.Copy : DragDropEffects.None;
			box.SetResourceReference(BorderBrushProperty, path != null ? "AccentBrush" : "LineBrush");
			e.Handled = true;
		}

		void FileBox_PreviewDragLeave(object sender, DragEventArgs e)
		{
			((TextBox)sender).SetResourceReference(BorderBrushProperty, "LineBrush");
		}

		void PathBox_PreviewDrop(object sender, DragEventArgs e)
		{
			PathBox.SetResourceReference(BorderBrushProperty, "LineBrush");
			var path = FirstDropped(e);
			if (path == null)
			{
				return;
			}
			e.Handled = true;
			var extension = Path.GetExtension(path);
			if (!string.Equals(extension, ".bat", StringComparison.OrdinalIgnoreCase) && !string.Equals(extension, ".cmd", StringComparison.OrdinalIgnoreCase))
			{
				ShowError("バッチファイル(.bat または .cmd)をドロップしてください。");
				return;
			}
			ShowError("");
			PathBox.Text = path;
			LabelBox.Text = FileLabel(path);
		}

		void CwdBox_PreviewDrop(object sender, DragEventArgs e)
		{
			CwdBox.SetResourceReference(BorderBrushProperty, "LineBrush");
			var path = FirstDropped(e);
			if (path == null)
			{
				return;
			}
			e.Handled = true;
			ShowError("");
			CwdBox.Text = path;
		}

		void SaveButton_Click(object sender, RoutedEventArgs e)
		{
			if (isCommand)
			{
				SaveCommand();
				return;
			}
			var label = LabelBox.Text.Trim();
			var path = ProjectPaths.ToRelative(Unquote(PathBox.Text), projectDir);
			if (label.Length == 0 || path.Length == 0)
			{
				ShowError("バッチファイルとボタン名を入力してください。");
				return;
			}
			Result = new BatchButton
			{
				Label = label,
				Path = path,
				Args = ArgsBox.Text.Trim(),
				Cwd = ProjectPaths.ToRelative(Unquote(CwdBox.Text), projectDir),
			};
			DialogResult = true;
		}

		void SaveCommand()
		{
			var label = LabelBox.Text.Trim();
			// 前後の空行だけ除く(行の中の字下げは残す)。
			var command = CommandBox.Text.Trim('\r', '\n');
			if (label.Length == 0 || command.Trim().Length == 0)
			{
				ShowError("ボタン名とコマンドを入力してください。");
				return;
			}
			Result = new BatchButton
			{
				Label = label,
				Command = command,
				Cwd = ProjectPaths.ToRelative(Unquote(CwdBox.Text), projectDir),
			};
			DialogResult = true;
		}
	}
}
