using System;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace StudyDocumentManager.Converters;

/// <summary>
/// 幅がしきい値以上のときだけ true を返す。狭いウィンドウでフィルターのラベルだけを
/// 畳むために使う。値が読めない場合はラベルを残す（情報欠落を優先しない）。
/// </summary>
public sealed class WidthAtLeastConverter : IValueConverter
{
    public static readonly WidthAtLeastConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is double width
            && parameter is string text
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var minWidth))
        {
            return width >= minWidth;
        }

        return true;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}
