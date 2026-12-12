using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// QA D-08: Dashboard 画面では Dashboard_StatusText とシェルのステータスが
/// 「合計」表示として二重になるため、シェル側は Dashboard 以外でのみ表示されることを固定する。
/// </summary>
public sealed class MainWindowStatusBarTests
{
    [Fact]
    public void ShellStatusText_HiddenOnDashboard_AndKeepsLiveRegionContract()
    {
        var mainWindow = LoadMainWindow();
        var section = SectionOf(mainWindow, "Shell_StatusText");

        Assert.Contains("IsVisible=\"{Binding !CanRefresh}\"", section);
        Assert.Contains("AutomationProperties.AutomationId=\"Shell_StatusText\"", section);
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", section);
        Assert.Contains("Text=\"{Binding StatusText}\"", section);
    }

    [Fact]
    public void Shell_HasSingleStatusTextElement()
    {
        var mainWindow = LoadMainWindow();

        Assert.Equal(1, CountOccurrences(mainWindow, "AutomationProperties.AutomationId=\"Shell_StatusText\""));
        Assert.Equal(1, CountOccurrences(mainWindow, "{Binding StatusText}"));
    }

    [Fact]
    public void Dashboard_KeepsOwnStatusLiveRegion()
    {
        var dashboard = File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Views", "Dashboard.axaml"));

        Assert.Contains("AutomationProperties.AutomationId=\"Dashboard_StatusText\"", dashboard);
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", dashboard);
    }

    private static int CountOccurrences(string text, string pattern) =>
        Regex.Matches(text, Regex.Escape(pattern)).Count;

    private static string SectionOf(string xaml, string automationId)
    {
        var index = xaml.IndexOf(automationId, StringComparison.Ordinal);
        Assert.True(index > 0, $"'{automationId}' is not declared.");
        var start = Math.Max(0, index - 400);
        var end = Math.Min(xaml.Length, index + 400);
        return xaml[start..end];
    }

    private static string LoadMainWindow() =>
        File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Views", "MainWindow.axaml"));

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
