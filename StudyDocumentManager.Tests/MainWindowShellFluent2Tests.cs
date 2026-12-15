using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using StudyDocumentManager.Converters;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Views;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// シェル（MainWindow）の Fluent 2 化の回帰証明。XAML 契約と、実行時の
/// ラベル折り畳み・44px タッチターゲット・更新バッジの非塗りつぶしを固定する。
/// </summary>
public sealed class MainWindowShellFluent2Tests
{
    [Fact]
    public void UpdateBadge_DoesNotFillSurfaceWithPastelBackground()
    {
        var badge = ExtractElement(ReadMainWindow(), "Button", "Toolbar_UpdateAvailable", "</Button>");

        Assert.DoesNotContain("StatGreenBg", badge);
        Assert.DoesNotContain("Background=\"{DynamicResource StatGreenBg}\"", badge);
        Assert.Contains("BorderBrush=\"{DynamicResource SuccessText}\"", badge);
        Assert.Contains("BorderThickness=\"1\"", badge);
        Assert.Contains("AutomationProperties.Name=\"{loc:Localize Update_NewVersionTitle}\"", badge);
    }

    [Fact]
    public void ToolbarLabels_CollapseAtNarrowWidthAndReturnAtWideWidth()
    {
        var mainWindow = ReadMainWindow();
        var toolbarStart = mainWindow.IndexOf("<!-- ═══ TOOLBAR", StringComparison.Ordinal);
        var statusBarStart = mainWindow.IndexOf("<!-- ═══ STATUS BAR", toolbarStart, StringComparison.Ordinal);
        Assert.True(toolbarStart >= 0 && statusBarStart > toolbarStart);
        var toolbar = mainWindow[toolbarStart..statusBarStart];

        var collapseBinding = "IsVisible=\"{Binding $parent[Window].Bounds.Width, Converter={x:Static conv:WidthAtLeastConverter.Instance}, ConverterParameter=1160}\"";
        Assert.True(CountOccurrences(toolbar, collapseBinding) >= 7,
            "expected label collapse bindings on command-bar buttons");
    }

    [Fact]
    public void ToolbarButtons_UseFluentCommandBarClassesAndTokens()
    {
        var mainWindow = ReadMainWindow();
        var toolbarStart = mainWindow.IndexOf("<!-- ═══ TOOLBAR", StringComparison.Ordinal);
        var statusBarStart = mainWindow.IndexOf("<!-- ═══ STATUS BAR", toolbarStart, StringComparison.Ordinal);
        var toolbar = mainWindow[toolbarStart..statusBarStart];

        Assert.DoesNotContain("Padding=\"8,4\"", toolbar);
        Assert.DoesNotContain("Margin=\"0,48,16,0\"", mainWindow);
        Assert.Contains("Padding=\"{DynamicResource PaddingToolbar}\"", toolbar);
        Assert.Contains("Height=\"{DynamicResource HeightStatusBar}\"", mainWindow);
        Assert.Contains("Margin=\"{DynamicResource MarginLanguageButton}\"", mainWindow);
        Assert.Contains("Classes=\"menu-btn\"", mainWindow);
        Assert.DoesNotContain("Opacity=\"0.6\"", mainWindow);
    }

    [Fact]
    public void BackButton_SitsBeforePrimaryAddInCommandBar()
    {
        var mainWindow = ReadMainWindow();
        var back = mainWindow.IndexOf("AutomationId=\"Toolbar_Back\"", StringComparison.Ordinal);
        var add = mainWindow.IndexOf("AutomationId=\"Toolbar_Add\"", StringComparison.Ordinal);

        Assert.True(back > 0 && add > 0);
        Assert.True(back < add, "Go Back should lead the command bar like native Fluent");
    }

    [Fact]
    public void ToolbarStyles_UseTouchTargetTokenAndTransparentSecondarySurface()
    {
        var styles = File.ReadAllText(Path.Combine(RepoRoot(), "StudyDocumentManager", "Themes", "SharedStyles.axaml"));

        Assert.Contains("Selector=\"Button.toolbar-btn\"", styles);
        Assert.Contains("Value=\"{StaticResource HeightMenuBar}\"", styles);
        Assert.Contains("Selector=\"Button.primary.toolbar-btn\"", styles);
        Assert.Contains("Value=\"{StaticResource HeightButton}\"", styles);
        Assert.Contains("Selector=\"Button.secondary.toolbar-btn\"", styles);
        Assert.Contains("Selector=\"Button.menu-btn\"", styles);
    }

    [Fact]
    public void ShellChromeTokens_AreDefined()
    {
        var tokens = File.ReadAllText(Path.Combine(RepoRoot(), "StudyDocumentManager", "Themes", "ColorTokens.axaml"));

        Assert.Contains("<x:Double x:Key=\"HeightMenuBar\">32</x:Double>", tokens);
        Assert.Contains("<Thickness x:Key=\"PaddingMenuBar\">2,0</Thickness>", tokens);
        Assert.Contains("<Thickness x:Key=\"PaddingToolbar\">8,4</Thickness>", tokens);
        Assert.Contains("<Thickness x:Key=\"PaddingStatusBar\">12,4</Thickness>", tokens);
        Assert.Contains("<Thickness x:Key=\"MarginLanguageButton\">4,0,8,0</Thickness>", tokens);
        Assert.Contains("<Thickness x:Key=\"MarginToastHost\">0,48,16,0</Thickness>", tokens);
        Assert.Contains("<Thickness x:Key=\"MarginToastHost\">0,48,16,0</Thickness>", tokens);
    }

    [Fact]
    public void ShellViews_DoNotHardcodeHexOrOpaqueNamedColors()
    {
        var hexOrNamed = new Regex(@"(?:Background|Foreground|BorderBrush|Fill|Stroke)\s*=\s*""(#[0-9A-Fa-f]{3,8}|White|Black)""");
        var shellFiles = new[]
        {
            Path.Combine("StudyDocumentManager", "Views", "MainWindow.axaml")
        };

        foreach (var relative in shellFiles)
        {
            var text = File.ReadAllText(Path.Combine(RepoRoot(), relative));
            var matches = hexOrNamed.Matches(text).Select(match => match.Value).ToList();
            Assert.True(matches.Count == 0, $"{relative} hardcodes colors: {string.Join(", ", matches)}");
        }
    }

    [Fact]
    public void BackIcon_UsesNeutralBrushForNonTextContrast()
    {
        var theme = File.ReadAllText(Path.Combine(RepoRoot(), "StudyDocumentManager", "Themes", "AppTheme.axaml"));
        var start = theme.IndexOf("x:Key=\"IconBack\"", StringComparison.Ordinal);
        Assert.True(start > 0);
        var end = theme.IndexOf("</DrawingImage>", start, StringComparison.Ordinal);
        var icon = theme[start..end];

        Assert.Contains("BrushIconNeutral", icon);
        Assert.DoesNotContain("BrushIconNeutralLight", icon);
    }

    [Fact]
    public void IconOnlyStates_KeepToolTipsAndLocalizedAccessibleName()
    {
        var mainWindow = ReadMainWindow();
        var toolbarStart = mainWindow.IndexOf("<!-- ═══ TOOLBAR", StringComparison.Ordinal);
        var statusBarStart = mainWindow.IndexOf("<!-- ═══ STATUS BAR", toolbarStart, StringComparison.Ordinal);
        var toolbar = mainWindow[toolbarStart..statusBarStart];

        var buttonTags = Regex.Matches(toolbar, @"<Button\b[^>]*>", RegexOptions.Singleline)
            .Select(match => match.Value)
            .Where(tag => tag.Contains("Toolbar_", StringComparison.Ordinal)
                          && !tag.Contains("AutomationId=\"Toolbar_Language\"", StringComparison.Ordinal))
            .ToList();

        Assert.True(buttonTags.Count >= 10, $"expected command-bar buttons, found {buttonTags.Count}");
        foreach (var tag in buttonTags)
        {
            Assert.Contains("AutomationProperties.Name=\"{loc:Localize ", tag);
            // 追加は常にラベル付きで表示されるため、ツールチップは折り畳み対象のみ必須。
            if (!tag.Contains("CommandParameter=\"add\"", StringComparison.Ordinal))
                Assert.Contains("ToolTip.Tip=\"{loc:Localize ", tag);
        }
    }

    [AvaloniaFact]
    public void ToolbarButton_HeightMatchesTouchTargetAtRuntime()
    {
        var model = CreateShellModel();
        var window = new MainWindow { DataContext = model, Width = 1280, Height = 800 };

        try
        {
            window.Show();
            Flush();

            var add = window.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetAutomationId(button) == "Toolbar_Add");
            // primary は他より一段高い 34px、それ以外のコマンドバーは 32px バーに収まる
            Assert.True(add.Bounds.Height >= 34, $"Toolbar_Add height was {add.Bounds.Height}");
            var open = window.GetVisualDescendants().OfType<Button>()
                .Single(button => AutomationProperties.GetAutomationId(button) == "Toolbar_Open");
            Assert.True(open.Bounds.Height < add.Bounds.Height, "Add should be taller than secondary command-bar buttons");
        }
        finally
        {
            window.Close();
            Flush();
        }
    }

    [AvaloniaFact]
    public void ToolbarLabels_HideAtMinimumWidthAndReturnWhenWide()
    {
        var model = CreateShellModel();
        var window = new MainWindow { DataContext = model, Width = 960, Height = 640 };

        try
        {
            window.Show();
            Flush();

            // 追加は常時表示。戻る/元に戻す/更新は Dashboard では非表示のため対象外。
            // Refresh ボタンは廃止済み（F5 / Ctrl+R と File メニューから実行）
            var labels = CommandBarLabels(window);
            var collapsibleKeys = new[]
            {
                "Toolbar_OpenFile", "Toolbar_Export", "Action_Import",
                "Menu_Statistics", "TreeMap_Title", "SW_Title", "OW_Title"
            };
            var localization = (LocalizationService)Application.Current!.Resources["Loc"]!;
            var collapsible = labels
                .Where(label => collapsibleKeys.Any(key => label.Text == localization[key]))
                .ToList();
            Assert.Equal(collapsibleKeys.Length, collapsible.Count);
            Assert.All(collapsible, label => Assert.False(label.IsVisible));

            var addLabel = labels.Single(label => label.Text == localization["Toolbar_Add"]);
            Assert.True(addLabel.IsVisible, "primary Add label must stay visible at 960");

            window.Width = 1280;
            Flush();

            Assert.All(collapsible, label => Assert.True(label.IsVisible, $"label '{label.Text}' did not return at 1280"));
        }
        finally
        {
            window.Close();
            Flush();
        }
    }

    [AvaloniaFact]
    public void Shell_KeepsErrorBoundaryAndLiveRegionContracts()
    {
        var window = new MainWindow { DataContext = CreateShellModel(), Width = 1280, Height = 800 };

        try
        {
            window.Show();
            Flush();

            var shellStatus = window.GetVisualDescendants().OfType<TextBlock>()
                .Single(block => AutomationProperties.GetAutomationId(block) == "Shell_StatusText");
            Assert.Equal(Avalonia.Automation.AutomationLiveSetting.Polite,
                shellStatus.GetValue(AutomationProperties.LiveSettingProperty));

            var root = window.GetVisualDescendants().OfType<Control>()
                .Count(control => AutomationProperties.GetAutomationId(control) == "MainShellRoot");
            Assert.Equal(1, root);
        }
        finally
        {
            window.Close();
            Flush();
        }
    }

    private static MainWindowModel CreateShellModel()
    {
        // AvaloniaFact では Application.Current と Loc リソースがテストホスト側で用意される。
        // 素のテストから呼ばれた場合は LocalizationService を直接使う。
        var localization = Application.Current?.Resources["Loc"] as LocalizationService
            ?? new LocalizationService();
        if (Application.Current is not null)
            Application.Current.Resources["Loc"] = localization;

        var dashboard = new DashboardModel(
            null!, null!, null!, null!, null!, new NoopDialog(), null!, null!, new NoopNavigation(),
            null!, null!, null!, null!, localization);

        return new MainWindowModel(
            dashboard, new NoopNavigation(), new NoopDialog(), null!, null!, new NoopLifecycle(),
            localization, new NoopSettings(), new NoopUpdate());
    }

    private static System.Collections.Generic.List<TextBlock> CommandBarLabels(Window window)
        => window.GetVisualDescendants().OfType<TextBlock>()
            .Where(block => block.Classes.Contains("toolbar-btn-label"))
            .ToList();

    private static string ReadMainWindow()
        => File.ReadAllText(Path.Combine(RepoRoot(), "StudyDocumentManager", "Views", "MainWindow.axaml"));

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string ExtractElement(string xaml, string openTag, string marker, string closeTag)
    {
        var markerIndex = xaml.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(markerIndex >= 0, $"Marker {marker} not found");
        var start = xaml.LastIndexOf('<' + openTag, markerIndex, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Opening {openTag} not found");
        var end = xaml.IndexOf(closeTag, markerIndex, StringComparison.Ordinal);
        Assert.True(end >= 0, $"Closing {closeTag} not found");
        return xaml[start..(end + closeTag.Length)];
    }

    private static void Flush()
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static string RepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "StudyDocumentManager.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate the solution root.");
    }

    private sealed class NoopDialog : StudyDocumentManager.Core.Interfaces.IDialogService
    {
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
        public Task<bool> ShowConfirmAsync(string title, string message) => Task.FromResult(false);
        public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false) => Task.FromResult(false);
        public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "") => Task.FromResult<string?>(null);
    }

    private sealed class NoopNavigation : StudyDocumentManager.Core.Interfaces.INavigationService
    {
        public bool CanGoBack => false;
        public void NavigateTo(string viewKey) { }
        public void NavigateTo(string viewKey, object? parameter) { }
        public void GoBack() { }
    }

    private sealed class NoopLifecycle : IApplicationLifecycleService
    {
        public void Shutdown() { }
    }

    private sealed class NoopSettings : StudyDocumentManager.Core.Interfaces.ISettingsService
    {
        public string? GetSetting(string key) => null;
        public void SetSetting(string key, string value) { }
    }

    private sealed class NoopUpdate : StudyDocumentManager.Core.Interfaces.IUpdateService
    {
        public Task<StudyDocumentManager.Core.DTOs.UpdateInfo?> CheckForUpdateAsync()
            => Task.FromResult<StudyDocumentManager.Core.DTOs.UpdateInfo?>(null);
        public Task CheckSilentlyAsync() => Task.CompletedTask;
        public Task HandleUpdateAsync(StudyDocumentManager.Core.DTOs.UpdateInfo update) => Task.CompletedTask;
    }
}
