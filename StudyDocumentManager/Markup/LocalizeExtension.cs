using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using StudyDocumentManager.Services;

namespace StudyDocumentManager.Markup;

/// <summary>
/// XAML markup extension for real-time localization.
/// Usage: {loc:Localize Menu_File}
/// </summary>
public class LocalizeExtension : MarkupExtension
{
    public string Key { get; }

    public LocalizeExtension(string key) => Key = key;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (Application.Current?.Resources.TryGetResource("Loc", null, out var res) != true
            || res is not LocalizationService loc)
        {
            return $"[{Key}]";
        }

        // IProvideValueTarget でターゲットを取得し、言語変更時に直接 SetValue で更新
        if (serviceProvider.GetService(typeof(IProvideValueTarget)) is IProvideValueTarget pvt
            && pvt.TargetObject is AvaloniaObject ao
            && pvt.TargetProperty is AvaloniaProperty ap)
        {
            // この拡張が最後に適用した値。コードビハインドが独自の値を設定した場合は
            // 現在値が一致しないため、アタッチ時や言語変更時に上書きしない。
            object? applied = loc[Key];

            void ApplyLocalizedValue()
            {
                var current = ao.GetValue(ap);
                if (current is not null && (current is not string || ((string)current).Length > 0)
                    && !Equals(current, applied))
                    return;

                applied = loc[Key];
                ao.SetValue(ap, (object)applied);
            }

            void OnLanguageChanged(object? sender, EventArgs e)
            {
                if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
                    ApplyLocalizedValue();
                else
                    Avalonia.Threading.Dispatcher.UIThread.Post(ApplyLocalizedValue);
            }

            loc.LanguageChanged += OnLanguageChanged;

            if (ao is Control ctrl)
            {
                ctrl.DetachedFromVisualTree += (_, _) => loc.LanguageChanged -= OnLanguageChanged;
                ctrl.AttachedToVisualTree += (_, _) =>
                {
                    loc.LanguageChanged -= OnLanguageChanged;
                    loc.LanguageChanged += OnLanguageChanged;
                    ApplyLocalizedValue();
                };
            }
        }

        // 初期値を返す（string型なのでキャスト問題なし）
        return loc[Key];
    }
}
