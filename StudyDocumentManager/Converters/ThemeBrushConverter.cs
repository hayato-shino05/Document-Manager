using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace StudyDocumentManager.Converters;

/// <summary>
/// Resolves a theme brush token key to its brush. Theme tokens live in ColorTokens.axaml
/// included via Application.Styles, so the lookup must go through TryFindResource.
/// </summary>
public sealed class ThemeBrushConverter : IValueConverter
{
    public static readonly ThemeBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string key || string.IsNullOrEmpty(key))
            return Avalonia.Data.BindingOperations.DoNothing;

        if (Application.Current?.TryFindResource(key, out var resource) == true && resource is IBrush brush)
            return brush;

        return Avalonia.Data.BindingOperations.DoNothing;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Avalonia.Data.BindingOperations.DoNothing;
}
