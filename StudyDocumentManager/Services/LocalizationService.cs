using System.ComponentModel;
using System.Globalization;
using System.Resources;
using StudyDocumentManager.Core;
using StudyDocumentManager.Core.Interfaces;

namespace StudyDocumentManager.Services;

public class LocalizationService : ILocalizationService, INotifyPropertyChanged
{
    private readonly ResourceManager _resourceManager;
    private readonly object _sync = new();
    private CultureInfo _culture;

    private static readonly Dictionary<SupportedLanguage, string> CultureMap = new()
    {
        { SupportedLanguage.Japanese, "ja-JP" },
        { SupportedLanguage.English, "en" },
        { SupportedLanguage.Vietnamese, "vi" },
        { SupportedLanguage.Chinese, "zh" }
    };

    public LocalizationService()
    {
        _resourceManager = new ResourceManager(
            "StudyDocumentManager.Resources.Strings",
            typeof(LocalizationService).Assembly);

        CurrentLanguage = SupportedLanguage.Japanese;
        _culture = new CultureInfo(CultureMap[CurrentLanguage]);
        ApplyCurrentCulture();
    }

    private static readonly CultureInfo JapaneseCulture = new(CultureMap[SupportedLanguage.Japanese]);

    // 翻訳されていないキーは日本語 (中性リソース) から解決する。.NET のカルチャ連鎖は
    // en/vi/zh から ja へ辿らないため、明示的なフォールバックが必要。
    private string Resolve(string key)
    {
        CultureInfo culture;
        lock (_sync)
            culture = _culture;

        if (!culture.Name.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
        {
            var localized = _resourceManager.GetString(key, culture);
            if (!string.IsNullOrEmpty(localized))
                return localized;
        }

        return _resourceManager.GetString(key, JapaneseCulture) ?? $"[{key}]";
    }

    public string this[string key] => Resolve(key);

    public SupportedLanguage CurrentLanguage { get; private set; }

    public void SetLanguage(SupportedLanguage language)
    {
        CultureInfo culture;
        lock (_sync)
        {
            if (CurrentLanguage == language)
                return;

            CurrentLanguage = language;
            culture = new CultureInfo(CultureMap[language]);
            _culture = culture;
        }

        ApplyCurrentCulture(culture);

        // イベントはロック外で発火し、購読側の処理中に SetLanguage が再入してもデッドロックしない。
        LanguageChanged?.Invoke(this, EventArgs.Empty);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private static void ApplyCurrentCulture(CultureInfo culture)
    {
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    private void ApplyCurrentCulture() => ApplyCurrentCulture(_culture);

    public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } =
        Enum.GetValues<SupportedLanguage>().ToList().AsReadOnly();

    public event EventHandler? LanguageChanged;
    public event PropertyChangedEventHandler? PropertyChanged;
}
