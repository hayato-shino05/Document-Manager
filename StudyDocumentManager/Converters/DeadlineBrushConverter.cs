using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using StudyDocumentManager.Core.Interfaces;

namespace StudyDocumentManager.Converters;

internal static class DeadlineBrushResources
{
    public static IBrush? GetBrush(string key)
    {
        // テーマトークンは Application.Styles 経由で読み込む ColorTokens.axaml にあるため、
        // Resources だけの検索では見つからない。TryFindResource はリソースとスタイルの両方を辿る。
        if (Application.Current?.TryFindResource(key, out var value) == true)
            return value as IBrush;

        return null;
    }
}

/// <summary>
/// DateTime? の期限を色付きブラシへ変換する:
/// - 期限超過（期日経過）は赤 (#DC2626)
/// - 3 日以内に期限が来る場合は橙 (#F59E0B)
/// - 7 日以内に期限が来る場合は黄 (#EAB308)
/// - それ以外は透明
/// 旧 WinForms 版 Dashboard の挙動に合わせる。
/// </summary>
public class DeadlineBrushConverter : IValueConverter
{
    public const string DeadlineOverdueBrushKey = "DeadlineOverdueBrush";
    public const string DeadlineUrgentBrushKey = "DeadlineUrgentBrush";
    public const string DeadlineUpcomingBrushKey = "DeadlineUpcomingBrush";

    public static readonly DeadlineBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not DateTime deadline)
            return Brushes.Transparent;

        var daysLeft = (deadline.Date - DateTime.Today).TotalDays;

        if (daysLeft < 0)
            return DeadlineBrushResources.GetBrush(DeadlineOverdueBrushKey) ?? Brushes.Transparent;
        if (daysLeft < 3)
            return DeadlineBrushResources.GetBrush(DeadlineUrgentBrushKey) ?? Brushes.Transparent;
        if (daysLeft < 7)
            return DeadlineBrushResources.GetBrush(DeadlineUpcomingBrushKey) ?? Brushes.Transparent;

        return Brushes.Transparent;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Avalonia.Data.BindingOperations.DoNothing;
}

/// <summary>
/// DateTime? の期限を前景テキスト色へ変換する:
/// - 期限超過・期限間近（濃い背景）は白文字
/// - それ以外は元の色
/// </summary>
public class DeadlineTextConverter : IValueConverter
{
    public const string DeadlineOverdueTextBrushKey = "DeadlineOverdueTextBrush";
    public const string DeadlineUrgentTextBrushKey = "DeadlineUrgentTextBrush";
    public const string DeadlineUpcomingTextBrushKey = "DeadlineUpcomingTextBrush";

    public static readonly DeadlineTextConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        // リセット経路は UnsetValue を返し、リサイクルされた DataGrid セルが前の文書の前景色を
        // 残さないようにする（DoNothing では古い値が保持される）。
        if (value is not DateTime deadline)
            return AvaloniaProperty.UnsetValue;

        var daysLeft = (deadline.Date - DateTime.Today).TotalDays;

        if (daysLeft < 0)
            return DeadlineBrushResources.GetBrush(DeadlineOverdueTextBrushKey) ?? AvaloniaProperty.UnsetValue;
        if (daysLeft < 3)
            return DeadlineBrushResources.GetBrush(DeadlineUrgentTextBrushKey) ?? AvaloniaProperty.UnsetValue;
        if (daysLeft < 7)
            return DeadlineBrushResources.GetBrush(DeadlineUpcomingTextBrushKey) ?? AvaloniaProperty.UnsetValue;

        return AvaloniaProperty.UnsetValue;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Avalonia.Data.BindingOperations.DoNothing;
}

public sealed class DeadlineStatusConverter : IValueConverter
{
    public const string OverdueKey = "Dashboard_DeadlineStatusOverdue";
    public const string UrgentKey = "Dashboard_DeadlineStatusUrgent";
    public const string UpcomingKey = "Dashboard_DeadlineStatusUpcoming";
    public const string ScheduledKey = "Dashboard_DeadlineStatusScheduled";

    public static readonly DeadlineStatusConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = GetStatusKey(value);
        return Application.Current?.Resources["Loc"] is ILocalizationService localization
            ? localization[key]
            : key;
    }

    public static string GetStatusKey(object? value)
    {
        if (value is not DateTime deadline)
            return ScheduledKey;

        var daysLeft = (deadline.Date - DateTime.Today).TotalDays;
        if (daysLeft < 0) return OverdueKey;
        if (daysLeft < 3) return UrgentKey;
        if (daysLeft < 7) return UpcomingKey;
        return ScheduledKey;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Avalonia.Data.BindingOperations.DoNothing;
}

/// <summary>
/// 文書ステータス文字列を TextDecorations へ変換する:
/// - "completed" の文書は打ち消し線（Directive 1）
/// - それ以外のステータスは null
/// </summary>
public sealed class CompletedTextDecorationConverter : IValueConverter
{
    public static readonly CompletedTextDecorationConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string status && string.Equals(status, StudyDocumentManager.Core.Entities.DocumentStatus.Completed, StringComparison.OrdinalIgnoreCase))
        {
            return TextDecorations.Strikethrough;
        }

        return null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Avalonia.Data.BindingOperations.DoNothing;
}

