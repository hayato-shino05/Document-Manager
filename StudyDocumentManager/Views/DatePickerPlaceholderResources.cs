using System;
using Avalonia;
using Avalonia.Controls;
using StudyDocumentManager.Core.Interfaces;

namespace StudyDocumentManager.Views;

// Fluent テーマの DatePicker は年月日の透かし文字を英語の
// StringDatePickerYearText などで固定表示する。画面リソースで同じキーを
// 上書きし、現在の言語の値で再描画させる。
internal sealed class DatePickerPlaceholderResources : IDisposable
{
    private readonly ILocalizationService _localization;
    private readonly IResourceDictionary _resources;
    private bool _disposed;

    private DatePickerPlaceholderResources(IResourceDictionary resources, ILocalizationService localization)
    {
        _resources = resources;
        _localization = localization;
        _localization.LanguageChanged += OnLanguageChanged;
        Write();
    }

    public static IDisposable? Attach(IResourceDictionary resources)
    {
        var localization = Application.Current?.Resources["Loc"] as ILocalizationService;
        return localization is null ? null : new DatePickerPlaceholderResources(resources, localization);
    }

    private void OnLanguageChanged(object? sender, EventArgs e) => Write();

    private void Write()
    {
        if (_disposed)
            return;

        // DatePicker は日付未選択のときだけ DynamicResource の透かし文字を使う。
        // リソース値の差し替えが DatePicker の再描画を促す。
        _resources["StringDatePickerYearText"] = _localization["AddEdit_DatePickerYearPlaceholder"];
        _resources["StringDatePickerMonthText"] = _localization["AddEdit_DatePickerMonthPlaceholder"];
        _resources["StringDatePickerDayText"] = _localization["AddEdit_DatePickerDayPlaceholder"];
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _localization.LanguageChanged -= OnLanguageChanged;
    }
}
