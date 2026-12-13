using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace UPP
{
	/// <summary>
	/// スクロールバーのつまみの最小の長さを守るため、Track に渡す ViewportSize を大きくする。
	/// Track はつまみの MinHeight/MinWidth を見ずに長さを決める(下限はシステムの矢印ボタンの半分ほど)ので、
	/// 行の多い一覧ではつまみが数ピクセルになる。Track はこの ViewportSize でつまみの長さと位置、ドラッグの量を計算するので、
	/// つまみを動かしたときのスクロール量もこれに合う。ScrollBar 自身の ViewportSize(ページ送りの量)は変えない。
	/// 値: Minimum、Maximum、ViewportSize、Track の長さ(縦なら ActualHeight、横なら ActualWidth)。
	/// </summary>
	public sealed class ScrollThumbLengthConverter : IMultiValueConverter
	{
		/// <summary>つまみの最小の長さ(Thumb の Padding を含む)。</summary>
		public double MinLength { get; set; } = 28;

		public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
		{
			if (values == null || values.Length < 4 || !(values[2] is double viewport))
			{
				return 0.0;
			}
			if (!(values[0] is double minimum) || !(values[1] is double maximum) || !(values[3] is double trackLength))
			{
				return viewport;
			}
			var range = maximum - minimum;
			if (double.IsNaN(viewport) || viewport < 0 || range <= 0 || trackLength <= MinLength)
			{
				return viewport;
			}
			// Track のつまみの長さは trackLength * viewport / (range + viewport)。
			if (trackLength * viewport / (range + viewport) >= MinLength)
			{
				return viewport;
			}
			return MinLength * range / (trackLength - MinLength);
		}

		public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
		{
			throw new NotSupportedException();
		}
	}
}
