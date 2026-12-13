using System.Globalization;
using Avalonia;
using Avalonia.Headless.XUnit;
using StudyDocumentManager.Converters;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Services;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// PersonalNote の種別フィルタが、生の内部値ではなくローカライズされたラベルを
/// 表示することを確認する。converter は Application.Current の "Loc" を解決するため
/// Avalonia headless が必要。
/// </summary>
public sealed class NoteTypeLabelConverterTests
{
    [AvaloniaFact]
    public void Convert_AllFilter_UsesTheFilterAllKey()
    {
        var localization = new LocalizationService();
        Application.Current!.Resources["Loc"] = localization;

        var result = NoteTypeLabelConverter.Instance.Convert("all", typeof(string), null, CultureInfo.InvariantCulture);

        Assert.Equal(localization["PersonalNote_FilterAll"], result);
    }

    [AvaloniaFact]
    public void Convert_EveryNoteType_ResolvesItsResourceKey()
    {
        var localization = new LocalizationService();
        Application.Current!.Resources["Loc"] = localization;

        foreach (var type in NoteType.All)
        {
            var result = NoteTypeLabelConverter.Instance.Convert(type, typeof(string), null, CultureInfo.InvariantCulture);

            Assert.Equal(localization[$"Note_Type_{type}"], result);
            // 生の内部値がそのまま表示されないこと（未翻訳フォールバックも含む）。
            Assert.NotEqual(type, result);
        }
    }

    [AvaloniaFact]
    public void Convert_NonStringValue_FallsBackToItsText()
    {
        Application.Current!.Resources["Loc"] = new LocalizationService();

        Assert.Equal(string.Empty,
            NoteTypeLabelConverter.Instance.Convert(null, typeof(string), null, CultureInfo.InvariantCulture));
        Assert.Equal("42",
            NoteTypeLabelConverter.Instance.Convert(42, typeof(string), null, CultureInfo.InvariantCulture));
    }

    [AvaloniaFact]
    public void ConvertBack_IsNotSupported()
    {
        var result = NoteTypeLabelConverter.Instance.ConvertBack("x", typeof(string), null, CultureInfo.InvariantCulture);

        Assert.Same(Avalonia.Data.BindingOperations.DoNothing, result);
    }
}
