using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace UPP
{
	/// <summary>ツールバーのボタン。アイコン(16x16の図形)と文字を並べる。見た目は Styles.xaml。</summary>
	public class IconButton : Button
	{
		public static readonly DependencyProperty IconProperty =
			DependencyProperty.Register(nameof(Icon), typeof(Geometry), typeof(IconButton), new PropertyMetadata(null));

		/// <summary>true なら図形を塗りつぶす。false なら線で描く。</summary>
		public static readonly DependencyProperty IconFilledProperty =
			DependencyProperty.Register(nameof(IconFilled), typeof(bool), typeof(IconButton), new PropertyMetadata(false));

		public static readonly DependencyProperty IconBrushProperty =
			DependencyProperty.Register(nameof(IconBrush), typeof(Brush), typeof(IconButton), new PropertyMetadata(null));

		/// <summary>メニューを開くボタンの ▼。</summary>
		public static readonly DependencyProperty ShowChevronProperty =
			DependencyProperty.Register(nameof(ShowChevron), typeof(bool), typeof(IconButton), new PropertyMetadata(false));

		/// <summary>押したままの状態(「エラーと警告のみ」など)。</summary>
		public static readonly DependencyProperty IsCheckedProperty =
			DependencyProperty.Register(nameof(IsChecked), typeof(bool), typeof(IconButton), new PropertyMetadata(false));

		public Geometry Icon
		{
			get => (Geometry)GetValue(IconProperty);
			set => SetValue(IconProperty, value);
		}

		public bool IconFilled
		{
			get => (bool)GetValue(IconFilledProperty);
			set => SetValue(IconFilledProperty, value);
		}

		public Brush IconBrush
		{
			get => (Brush)GetValue(IconBrushProperty);
			set => SetValue(IconBrushProperty, value);
		}

		public bool ShowChevron
		{
			get => (bool)GetValue(ShowChevronProperty);
			set => SetValue(ShowChevronProperty, value);
		}

		public bool IsChecked
		{
			get => (bool)GetValue(IsCheckedProperty);
			set => SetValue(IsCheckedProperty, value);
		}

		/// <summary>ContextMenu をボタンの下に開く。メニューのボタンは左クリックで開く。</summary>
		public void OpenMenu()
		{
			if (ContextMenu == null)
			{
				return;
			}
			ContextMenu.PlacementTarget = this;
			ContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
			ContextMenu.IsOpen = true;
		}
	}
}
