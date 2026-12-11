using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Data;
using Avalonia.Data.Converters;
using StudyDocumentManager.Core.Interfaces;

namespace StudyDocumentManager.Converters;

/// <summary>
/// Note type filter value ("all", "general", ...) をローカライズ済み表示ラベルへ変換する。
/// "all" は PersonalNote_FilterAll、それ以外は Note_Type_{Type} を解決する。
/// </summary>
public sealed class NoteTypeLabelConverter : IValueConverter
{
    public static readonly NoteTypeLabelConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string type &&
            Application.Current?.Resources["Loc"] is ILocalizationService loc)
        {
            return type == "all" ? loc["PersonalNote_FilterAll"] : loc[$"Note_Type_{type}"];
        }

        return value?.ToString() ?? string.Empty;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}
