using FlaUI.Core.AutomationElements;
using Xunit;

namespace StudyDocumentManager.DesktopSmokeTests;

public sealed class MainWindowPage
{
    private readonly Window _window;

    public MainWindowPage(Window window)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
    }

    public AutomationElement FindByAutomationId(string automationId)
    {
        if (string.IsNullOrWhiteSpace(automationId))
            throw new ArgumentException("Automation id は空にできません。", nameof(automationId));

        var element = _window.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
        Assert.True(
            element is not null && element.IsAvailable,
            $"Automation id '{automationId}' が window '{_window.Title}' に見つかりません。");
        return element!;
    }

    public void InvokeButton(string automationId)
    {
        FindByAutomationId(automationId).AsButton().Invoke();
    }

    public void NavigateByAutomationId(string automationId)
    {
        InvokeButton(automationId);
    }

    public void AssertRootVisible(string automationId)
    {
        var element = FindByAutomationId(automationId);
        Assert.False(
            element.Properties.IsOffscreen.Value,
            $"Automation id '{automationId}' が window '{_window.Title}' に表示されていません。");
    }

    public AutomationElement WaitForAutomationId(string automationId, TimeSpan? timeout = null, bool requireVisible = false)
    {
        var waitTimeout = timeout ?? TimeSpan.FromSeconds(5);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        Exception? lastError = null;
        while (stopwatch.Elapsed < waitTimeout)
        {
            try
            {
                var element = _window.FindFirstDescendant(cf => cf.ByAutomationId(automationId));
                if (element is not null
                    && element.IsAvailable
                    && (!requireVisible || !element.Properties.IsOffscreen.Value))
                    return element;
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
            {
                lastError = ex;
            }

            Task.Delay(100).GetAwaiter().GetResult();
        }

        throw new TimeoutException(
            $"Automation id '{automationId}' が {waitTimeout.TotalSeconds:0} 秒以内に表示されませんでした。{lastError?.Message}");
    }

    public T WaitUntil<T>(Func<T> probe, Func<T, bool> condition, TimeSpan timeout, string operation)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        Exception? lastError = null;
        while (stopwatch.Elapsed < timeout)
        {
            try
            {
                var value = probe();
                if (condition(value))
                    return value;
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
            {
                lastError = ex;
            }

            Task.Delay(100).GetAwaiter().GetResult();
        }

        throw new TimeoutException($"{operation} が {timeout.TotalSeconds:0} 秒以内に完了しませんでした。{lastError?.Message}");
    }

    public IReadOnlyList<AutomationElement> FindAllByControlType(FlaUI.Core.Definitions.ControlType controlType)
        => _window.FindAllDescendants(cf => cf.ByControlType(controlType));

    /// <summary>
    /// Avalonia の MenuItem は Win32 UIA で ExpandCollapse を公開しないため、メニュー矩形の中央を
    /// マウスクリックして開き、表示された項目をクリックする。ラベル照合は日本語 UI を前提にする。
    /// </summary>
    public AutomationElement InvokeMenu(string menuAutomationId, string routeKey)
    {
        if (!MenuRouteMap.TryGetValue(routeKey, out var label))
            throw new ArgumentException($"Unknown route key '{routeKey}'.", nameof(routeKey));

        var menu = FindByAutomationId(menuAutomationId);
        _window.SetForeground();
        var menuRect = menu.BoundingRectangle;
        FlaUI.Core.Input.Mouse.Click(new System.Drawing.Point(
            menuRect.X + menuRect.Width / 2,
            menuRect.Y + menuRect.Height / 2));

        try
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            while (stopwatch.Elapsed < TimeSpan.FromSeconds(5))
            {
                var item = _window.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.MenuItem))
                    .FirstOrDefault(candidate =>
                    {
                        try
                        {
                            return string.Equals(candidate.Name, label, StringComparison.Ordinal)
                                   && !candidate.Properties.IsOffscreen.Value;
                        }
                        catch (Exception ex) when (ex is FlaUI.Core.Exceptions.PropertyNotSupportedException or System.Runtime.InteropServices.COMException)
                        {
                            return false;
                        }
                    });
                if (item is not null)
                {
                    var itemRect = item.BoundingRectangle;
                    FlaUI.Core.Input.Mouse.Click(new System.Drawing.Point(
                        itemRect.X + itemRect.Width / 2,
                        itemRect.Y + itemRect.Height / 2));
                    return item;
                }
                Task.Delay(100).GetAwaiter().GetResult();
            }

            throw new TimeoutException($"Menu '{menuAutomationId}' に route '{routeKey}' ({label}) の項目が表示されません。");
        }
        catch
        {
            FlaUI.Core.Input.Keyboard.Type(FlaUI.Core.WindowsAPI.VirtualKeyShort.ESCAPE);
            throw;
        }
    }

    // UI ラベルはローカライズされるため、route key ごとの日本語ラベルを 1 か所だけ持つ。
    public void EnsureDashboard()
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (IsVisible("Screen_Dashboard"))
                return;

            if (DismissTopLevelDialogs())
            {
                WaitFor(IsDashboardVisible, TimeSpan.FromSeconds(3));
                continue;
            }

            var back = _window.FindFirstDescendant(cf => cf.ByAutomationId("Toolbar_Back"));
            if (back is null || TryIsOffscreen(back))
                return;

            try
            {
                back.AsButton().Invoke();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // UIA Invoke はモーダル表示中に種類の分からない COM 例外を投げる。
                // ESC で閉じてから次回 attempt で状態を取り直す。
                FlaUI.Core.Input.Keyboard.Type(FlaUI.Core.WindowsAPI.VirtualKeyShort.ESCAPE);
                Task.Delay(250).GetAwaiter().GetResult();
            }

            WaitFor(IsDashboardVisible, TimeSpan.FromSeconds(4));
        }
    }

    /// <summary>
    /// 前のテストがモーダルを残した場合、UI 操作では復帰できないことがある。
    /// その場合は fixture にプロセス再起動を依頼する (呼び出し側が再取得する)。
    /// </summary>
    public bool RequiresRestart() => !IsDashboardVisible();

    private bool IsDashboardVisible() => IsVisible("Screen_Dashboard");

    private static bool WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            if (condition())
                return true;
            Task.Delay(100).GetAwaiter().GetResult();
        }
        return condition();
    }

    private static bool TryIsOffscreen(AutomationElement element)
    {
        try
        {
            return element.Properties.IsOffscreen.Value;
        }
        catch (Exception ex) when (ex is FlaUI.Core.Exceptions.PropertyNotSupportedException
                                       or System.Runtime.InteropServices.COMException)
        {
            return true;
        }
    }

    private bool IsVisible(string automationId)
        => _window.FindFirstDescendant(cf => cf.ByAutomationId(automationId)) is { IsAvailable: true } element
           && !element.Properties.IsOffscreen.Value;

    private bool DismissTopLevelDialogs()
    {
        var dialogs = _window.Automation.GetDesktop()
            .FindAllChildren(cf => cf.ByProcessId(_window.Properties.ProcessId.Value))
            .Where(candidate => candidate.ControlType == FlaUI.Core.Definitions.ControlType.Window
                                && !string.Equals(candidate.AutomationId, _window.AutomationId, StringComparison.Ordinal))
            .ToList();
        if (dialogs.Count == 0)
            return false;

        FlaUI.Core.Input.Keyboard.Type(FlaUI.Core.WindowsAPI.VirtualKeyShort.ESCAPE);
        Task.Delay(300).GetAwaiter().GetResult();
        return true;
    }

    private static readonly Dictionary<string, string> MenuRouteMap = new(StringComparer.Ordinal)
    {
        ["collections"] = "コレクション",
        ["smartviews"] = "スマートビュー",
        ["student-workspace"] = "学生ワークスペース",
        ["office-workspace"] = "個人業務・契約管理",
        ["import-inbox"] = "インポート受信箱",
        ["watchedfolder"] = "監視フォルダ",
        ["recovery"] = "リカバリーセンター",
        ["bulk-delete"] = "一括削除",
        ["duplicates"] = "重複検出",
        ["integrity"] = "ファイル整合性",
        ["recycle"] = "ゴミ箱",
        ["report"] = "統計",
        ["treemap"] = "文書構成マップ",
        ["categories"] = "カテゴリ管理"
    };
}
