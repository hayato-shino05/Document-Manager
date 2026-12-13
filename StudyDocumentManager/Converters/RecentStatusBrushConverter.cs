using System;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace StudyDocumentManager.Converters;

// RecentFiles の状態列: ファイル有無を前景色で区別する。テキストも併用するため色単独に依存しない。
// 色は ColorTokens.axaml のトークンを参照し、ここでは値を持たない
public class RecentStatusBrushConverter : IValueConverter
{
    public static readonly RecentStatusBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value is true ? "SuccessBrush" : "DangerBrush";
        return Application.Current?.TryGetResource(key, null, out var resource) == true
            ? resource
            : AvaloniaProperty.UnsetValue;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Avalonia.Data.BindingOperations.DoNothing;
}
