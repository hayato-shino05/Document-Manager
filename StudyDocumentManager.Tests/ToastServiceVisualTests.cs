using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Services;
using Xunit;

namespace StudyDocumentManager.Tests;

public sealed class ToastServiceVisualTests
{
    [Fact]
    public void Source_RemovesAccentStripAndTintedBadge()
    {
        var source = ReadToastServiceSource();

        Assert.DoesNotContain("accentStrip", source, StringComparison.Ordinal);
        Assert.DoesNotContain("iconBadge", source, StringComparison.Ordinal);
        Assert.DoesNotContain("badgeBg", source, StringComparison.Ordinal);
        // 過去のパステル背景をトースト面に使わない。
        Assert.DoesNotContain("GetBrush(\"ToastSuccessBrush\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("GetBrush(\"ToastInfoBrush\"", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Source_UsesFluentSurfaceTokensAndSingleShadow()
    {
        var source = ReadToastServiceSource();

        Assert.Contains("CardBackground", source, StringComparison.Ordinal);
        Assert.Contains("CardBorder", source, StringComparison.Ordinal);
        Assert.Contains("RadiusMd", source, StringComparison.Ordinal);
        Assert.Contains("PaddingToast", source, StringComparison.Ordinal);
        Assert.Contains("WidthToast", source, StringComparison.Ordinal);
        Assert.Contains("ToastShadowColor", source, StringComparison.Ordinal);
        Assert.Contains("BrushIconNeutral", source, StringComparison.Ordinal);
        Assert.Contains("Blur = 16", source, StringComparison.Ordinal);
        // 重要度はアイコンだけ。タイトル/本文は重要度で色を変えない。
        Assert.Contains("TextPrimary", source, StringComparison.Ordinal);
        Assert.Contains("TextSecondary", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Source_HasNoAsyncVoidAnimation()
    {
        var source = ReadToastServiceSource();
        Assert.DoesNotContain("async void", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ToastType.Info, 5000, false, 5000)]
    [InlineData(ToastType.Success, 5000, false, 5000)]
    [InlineData(ToastType.Warning, 5000, true, 8000)]
    [InlineData(ToastType.Info, 5000, true, 8000)]
    [InlineData(ToastType.Success, 5000, true, 8000)]
    public void ResolveDuration_UsesSpecDurations(ToastType type, int requested, bool hasAction, int expected)
    {
        Assert.Equal(expected, ToastService.ResolveDuration(type, requested, hasAction));
    }

    [Fact]
    public void ResolveDuration_ErrorWithAction_NeverAutoDismisses()
    {
        Assert.Equal(Timeout.Infinite, ToastService.ResolveDuration(ToastType.Error, 5000, true));
    }

    [AvaloniaFact]
    public async Task Show_QueuesBeyondThree_NewestAtBottom_AndDrainsOnClose()
    {
        var app = Application.Current!;
        var lifetimeField = typeof(Application).GetField(
            "_applicationLifetime", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var lifetime = new ClassicDesktopStyleApplicationLifetime();
        var window = new Window { Width = 600, Height = 400, Content = new StackPanel() };
        lifetime.MainWindow = window;
        lifetimeField.SetValue(app, lifetime);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var service = new ToastService();
            service.Show("one", ToastType.Info, 60000);
            service.Show("two", ToastType.Success, 60000);
            service.Show("three", ToastType.Warning, 60000);
            service.Show("four", ToastType.Info, 60000);
            await WaitUntilAsync(() => VisibleToasts(window).Count == 3, TimeSpan.FromSeconds(6));

            var root = (Panel)window.Content!;
            var overlay = root.Children.OfType<StackPanel>().Single();
            Assert.Equal(HorizontalAlignment.Right, overlay.HorizontalAlignment);
            Assert.Equal(VerticalAlignment.Bottom, overlay.VerticalAlignment);
            Assert.Equal(8, overlay.Spacing);
            Assert.Equal(new Thickness(0, 0, 16, 44), overlay.Margin);

            var visible = VisibleToasts(window);
            Assert.Equal(3, visible.Count);
            Assert.Equal("one", ToastText(visible[0]));
            Assert.Equal("three", ToastText(visible[2]));

            var close = FindButton(visible[0], "Toast_Close");
            Assert.NotNull(close);
            close!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

            await WaitUntilAsync(() => VisibleToasts(window).Count == 3 && ToastText(VisibleToasts(window)[2]) == "four",
                TimeSpan.FromSeconds(6));

            Assert.Equal("four", ToastText(VisibleToasts(window)[2]));
        }
        finally
        {
            foreach (var owned in window.OwnedWindows.ToList())
                owned.Close();
            lifetimeField.SetValue(app, null);
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ActionButton_InvokesCallbackAndDismisses()
    {
        var app = Application.Current!;
        var lifetimeField = typeof(Application).GetField(
            "_applicationLifetime", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var lifetime = new ClassicDesktopStyleApplicationLifetime();
        var window = new Window { Width = 600, Height = 400, Content = new StackPanel() };
        lifetime.MainWindow = window;
        lifetimeField.SetValue(app, lifetime);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var service = new ToastService();
            var invoked = 0;
            service.Show("undo?", ToastType.Error, 5000, "Undo", () => invoked++);
            await WaitUntilAsync(() => VisibleToasts(window).Count == 1, TimeSpan.FromSeconds(6));

            var action = FindButton(VisibleToasts(window)[0], "Toast_Action");
            Assert.NotNull(action);
            action!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

            await WaitUntilAsync(() => VisibleToasts(window).Count == 0, TimeSpan.FromSeconds(6));
            Assert.Equal(1, invoked);
        }
        finally
        {
            foreach (var owned in window.OwnedWindows.ToList())
                owned.Close();
            lifetimeField.SetValue(app, null);
            window.Close();
        }
    }

    [Fact]
    public void Icons_UseRoundStrokeGeometryOnTwentyGrid()
    {
        var icons = File.ReadAllText(FindProductFile("Themes", "AppTheme.axaml"));

        foreach (var key in new[] { "IconToastInfo", "IconToastSuccess", "IconToastWarning", "IconToastError" })
            Assert.Contains($"x:Key=\"{key}\"", icons, StringComparison.Ordinal);

        Assert.Contains("Thickness=\"1.6\" LineCap=\"Round\"", icons, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task HoveredToast_PausesCountdown_ThenDismissesAfterPointerLeaves()
    {
        var app = Application.Current!;
        var lifetimeField = typeof(Application).GetField(
            "_applicationLifetime", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var lifetime = new ClassicDesktopStyleApplicationLifetime();
        var window = new Window { Width = 600, Height = 400, Content = new StackPanel() };
        lifetime.MainWindow = window;
        lifetimeField.SetValue(app, lifetime);

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var service = new ToastService();
            service.Show("hover me", ToastType.Info, 400);
            await WaitUntilAsync(() => VisibleToasts(window).Count == 1, TimeSpan.FromSeconds(6));

            var toast = VisibleToasts(window)[0];
            var center = toast.TranslatePoint(new Point(toast.Bounds.Width / 2, toast.Bounds.Height / 2), window)
                ?? new Point(0, 0);
            window.MouseMove(center, Avalonia.Input.RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            await Task.Delay(900);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(VisibleToasts(window));

            window.MouseMove(new Point(5, 5), Avalonia.Input.RawInputModifiers.None);
            await WaitUntilAsync(() => VisibleToasts(window).Count == 0, TimeSpan.FromSeconds(6));
        }
        finally
        {
            lifetimeField.SetValue(app, null);
            window.Close();
        }
    }

    private static string FindProductFile(params string[] segments)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine([directory.FullName, "StudyDocumentManager", .. segments]);
            if (File.Exists(candidate))
                return candidate;
        }

        throw new FileNotFoundException("Could not locate product file.");
    }

    private static List<Border> VisibleToasts(Window window)
    {
        if (window.Content is not Panel root)
            return [];
        return root.Children.OfType<StackPanel>()
            .SelectMany(panel => panel.Children.OfType<Border>())
            .ToList();
    }

    private static string ToastText(Border toast)
    {
        var grid = (Grid)toast.Child!;
        var content = grid.Children.OfType<StackPanel>().Single();
        return content.Children.OfType<TextBlock>().Last().Text ?? string.Empty;
    }

    private static Button? FindButton(Control root, string automationId)
    {
        foreach (var child in root.GetVisualDescendants())
        {
            if (child is Button button
                && Avalonia.Automation.AutomationProperties.GetAutomationId(button) == automationId)
            {
                return button;
            }
        }
        return null;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition())
                return;
            await Task.Delay(50);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), "Condition was not met before timeout.");
    }

    private static string ReadToastServiceSource()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "StudyDocumentManager", "Services", "ToastService.cs");
            if (File.Exists(candidate))
                return File.ReadAllText(candidate);
        }

        throw new FileNotFoundException("Could not locate ToastService.cs.");
    }
}
