using Avalonia.Controls;
using StudyDocumentManager.Models;

namespace StudyDocumentManager.Views;

public partial class OnboardingDialog : Window
{
    public OnboardingDialog()
    {
        InitializeComponent();

        // 戻る/次へ/開始はツアータブ専用。参照タブでは文脈が合わないため隠す（Skip は閉じる手段として残す）。
        Tabs.SelectionChanged += (_, _) => UpdateFooterNavVisibility();
        UpdateFooterNavVisibility();

        Opened += (_, _) =>
        {
            var target = this.FindControl<Button>("NextButton")
                         ?? this.FindControl<Button>("FinishButton")
                         ?? this.FindControl<Button>("SkipButton");
            target?.Focus();
        };
    }

    public OnboardingDialog(OnboardingModel model) : this()
    {
        DataContext = model;
        model.Completed += OnCompleted;
    }

    // 参照タブ（機能ガイド/ショートカット）ではツアー用ナビゲーションを隠す。未バインド時 (-1) は表示する。
    private void UpdateFooterNavVisibility() => FooterNav.IsVisible = Tabs.SelectedIndex <= 0;

    private void OnCompleted(object? sender, EventArgs e)
    {
        if (sender is OnboardingModel model)
            model.Completed -= OnCompleted;
        Close();
    }
}
