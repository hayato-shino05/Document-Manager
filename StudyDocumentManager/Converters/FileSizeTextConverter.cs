using System;
using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace StudyDocumentManager.Converters;

/// <summary>
/// 容量セル用フォーマッタ。FileSize があるときだけ "0.00 MB" を出し、
/// null（欠損ファイルなど）のときは空文字にして単独の "MB" が残らないようにする。
/// </summary>
public sealed class FileSizeTextConverter : IValueConverter
{
    public static readonly FileSizeTextConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is double size)
            return string.Format(CultureInfo.InvariantCulture, "{0:F2} MB", size);

        return string.Empty;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}
