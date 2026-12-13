using System.IO;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Views;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Win32 UIA では Avalonia 11.2 が LiveSetting を公開しないため、Issue #64 の
/// status/error/empty state がライブリージョンとして宣言されていることを headless 側で固定する。
/// </summary>
public sealed class Issue64LiveRegionTests
{
    [Fact]
    public void ShellAndDashboardStatusText_DeclarePoliteLiveRegions()
    {
        var mainWindow = LoadView("MainWindow.axaml");
        Assert.Contains("AutomationProperties.AutomationId=\"Shell_StatusText\"", mainWindow);
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", mainWindow);

        var dashboard = LoadView("Dashboard.axaml");
        Assert.Contains("AutomationProperties.AutomationId=\"Dashboard_StatusText\"", dashboard);
        Assert.Contains("AutomationProperties.AutomationId=\"Dashboard_LoadErrorState\"", dashboard);
        Assert.Contains("AutomationProperties.AutomationId=\"Dashboard_EmptyStateMessage\"", dashboard);

        var errorBlock = SectionOf(dashboard, "Dashboard_LoadErrorState");
        Assert.Contains("AutomationProperties.LiveSetting=\"Assertive\"", errorBlock);
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", SectionOf(dashboard, "Dashboard_EmptyStateMessage"));
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", SectionOf(dashboard, "Dashboard_StatusText"));
    }

    [Fact]
    public void ImportInboxEmptyState_DeclaresPoliteLiveRegion()
    {
        var importInbox = LoadView("ImportInbox.axaml");
        Assert.Contains("AutomationProperties.AutomationId=\"ImportInbox_EmptyState\"", importInbox);
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", SectionOf(importInbox, "ImportInbox_EmptyState"));
    }

    [AvaloniaFact]
    public void DashboardStatusText_ExposesAutomationIdAndLiveSettingAtRuntime()
    {
        var localization = App.Services!.GetRequiredService<LocalizationService>();
        Application.Current!.Resources["Loc"] = localization;
        var model = App.Services!.GetRequiredService<DashboardModel>();

        var view = new Dashboard { DataContext = model };
        var window = new Window { Content = view };
        try
        {
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            var status = view.GetVisualDescendants().OfType<TextBlock>()
                .SingleOrDefault(block => AutomationProperties.GetAutomationId(block) == "Dashboard_StatusText");
            Assert.NotNull(status);
            Assert.Equal(Avalonia.Automation.AutomationLiveSetting.Polite,
                status!.GetValue(AutomationProperties.LiveSettingProperty));
            Assert.False(string.IsNullOrWhiteSpace(status.Text));
        }
        finally
        {
            window.Close();
        }
    }

    private static string SectionOf(string xaml, string automationId)
    {
        var index = xaml.IndexOf(automationId, StringComparison.Ordinal);
        Assert.True(index > 0, $"'{automationId}' is not declared.");
        var start = Math.Max(0, index - 400);
        var end = Math.Min(xaml.Length, index + 400);
        return xaml[start..end];
    }

    private static string LoadView(string fileName) =>
        File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Views", fileName));

    private static string GetSourceFilePath(params string[] pathSegments)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "StudyDocumentManager.sln")))
                return Path.Combine(directory.FullName, Path.Combine(pathSegments));
        }

        throw new DirectoryNotFoundException("Could not locate the solution root.");
    }
}
