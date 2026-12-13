using System;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace StudyDocumentManager.Converters;

/// <summary>
/// テーマブラシのトークンキーを共有の <see cref="DeadlineBrushResources.GetBrush"/> 経由で
/// ブラシへ解決し、両コンバータが同じ結果になるようにする。
/// </summary>
public sealed class ThemeBrushConverter : IValueConverter
{
    public static readonly ThemeBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string key || string.IsNullOrEmpty(key))
            return AvaloniaProperty.UnsetValue;

        return DeadlineBrushResources.GetBrush(key) ?? AvaloniaProperty.UnsetValue;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Avalonia.Data.BindingOperations.DoNothing;
}
