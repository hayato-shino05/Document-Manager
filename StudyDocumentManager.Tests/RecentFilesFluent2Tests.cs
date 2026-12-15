using System;
using System.IO;
using Xunit;

namespace StudyDocumentManager.Tests;

// RecentFiles 画面の Fluent 2 リデザイン検証。XAML ソースの文字列アサーションで契約を守る
public class RecentFilesFluent2Tests
{
    private static string ReadViewXaml()
    {
        return File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "StudyDocumentManager", "Views", "RecentFiles.axaml"));
    }

    [Fact]
    public void CountBadge_UsesGhostPill_NoTintedBackground()
    {
        var xaml = ReadViewXaml();

        // 統計バッジは塗りつぶしの StatBlueBg を使わない（tinted-card soup 防止）
        Assert.DoesNotContain("StatBlueBg", xaml);
        Assert.Contains("RecentFiles_CountFormat", xaml);
    }

    [Fact]
    public void BottomButtons_KeepAutomationIdsAndClasses()
    {
        var xaml = ReadViewXaml();

        Assert.Contains("Classes=\"secondary\" AutomationProperties.AutomationId=\"RecentFiles_Refresh\"", xaml);
        Assert.Contains("Classes=\"danger\" AutomationProperties.AutomationId=\"RecentFiles_ClearHistory\"", xaml);
    }

    [Fact]
    public void EmptyState_KeepsAutomationIdAndLiveSetting()
    {
        var xaml = ReadViewXaml();

        Assert.Contains("AutomationProperties.AutomationId=\"RecentFiles_EmptyState\"", xaml);
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", xaml);
    }

    [Fact]
    public void StatusColumn_KeepsStatusDisplayBinding()
    {
        var xaml = ReadViewXaml();

        // 状態列は StatusDisplay を表示し続ける（言語切替・UIA 契約）
        Assert.Contains("StatusDisplay", xaml);
        Assert.Contains("RecentStatusBrushConverter", xaml);
    }
}
