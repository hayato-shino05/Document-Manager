using System.Diagnostics;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace StudyDocumentManager.DesktopSmokeTests;

[Collection(DesktopTestCollection.Name)]
public sealed class UiaAccessibilityMatrixTests
{
    private static readonly TimeSpan UiTimeout = TimeSpan.FromSeconds(10);
    private readonly DesktopAppFixture _fixture;

    public UiaAccessibilityMatrixTests(DesktopAppFixture fixture) => _fixture = fixture;

    private UIA3Automation Automation => _fixture.Automation;

    [Fact]
    public void メインウィンドウのハンドルとシェルルートを取得できる()
    {
        _fixture.ResetToDashboard();
        var handle = _fixture.MainWindowHandle;
        Assert.NotEqual(IntPtr.Zero, handle);
        Assert.Equal(_fixture.ProcessId, _fixture.Window.Properties.ProcessId.Value);
        Assert.True(_fixture.EnsureForeground(), "Could not bring the app to the foreground.");
        _fixture.MainWindow.AssertRootVisible("Screen_Dashboard");
    }

    [Fact]
    public void ツールバーとメニューのUIA名とコントロール種別が有効である()
    {
        _fixture.ResetToDashboard();
        var expectations = new (string AutomationId, ControlType ControlType)[]
        {
            ("Toolbar_Add", ControlType.Button),
            ("Toolbar_Open", ControlType.Button),
            ("Toolbar_Import", ControlType.Button),
            ("Toolbar_Refresh", ControlType.Button),
            ("Toolbar_Language", ControlType.Button),
            ("Menu_File", ControlType.MenuItem),
            ("Menu_Organize", ControlType.MenuItem),
            ("Menu_Import", ControlType.MenuItem),
            ("Menu_Maintenance", ControlType.MenuItem),
            ("Menu_Analytics", ControlType.MenuItem),
            ("Menu_Help", ControlType.MenuItem)
        };

        Assert.True(_fixture.EnsureForeground(), "Could not bring the app to the foreground.");
        foreach (var (automationId, expectedControlType) in expectations)
        {
            var element = _fixture.MainWindow.FindByAutomationId(automationId);
            Assert.Equal(expectedControlType, element.ControlType);
            UiaProbe.AssertElementLooksActionable(element, automationId);
            Assert.False(element.Properties.IsOffscreen.Value, $"'{automationId}' is offscreen.");
        }

        // Back はサブ画面でのみ表示されるため、AddEdit へ遷移して確認する。
        _fixture.MainWindow.InvokeButton("Toolbar_Add");
        _fixture.MainWindow.WaitForAutomationId("Screen_AddEdit", UiTimeout, requireVisible: true);
        var back = _fixture.MainWindow.FindByAutomationId("Toolbar_Back");
        Assert.Equal(ControlType.Button, back.ControlType);
        UiaProbe.AssertElementLooksActionable(back, "Toolbar_Back");
        _fixture.MainWindow.InvokeButton("Toolbar_Back");
        _fixture.MainWindow.AssertRootVisible("Screen_Dashboard");
    }

    // Win32 UIA では Avalonia 11.2 が LiveSetting を公開しない (measured)。XAML の
    // AutomationProperties.LiveSetting は headless 側 (VisualAccessibilityPhase16Tests) で検証し、
    // ここではスクリーンリーダーが読める Name 付き Text 要素として存在することを確認する。
    [Fact]
    public void ステータスバーとダッシュボードのステータスがアクセシブルなテキストである()
    {
        _fixture.ResetToDashboard();

        var shellStatus = _fixture.MainWindow.FindByAutomationId("Shell_StatusText");
        Assert.Equal(ControlType.Text, shellStatus.ControlType);
        Assert.False(string.IsNullOrWhiteSpace(shellStatus.Name));

        var dashboardStatus = _fixture.MainWindow.FindByAutomationId("Dashboard_StatusText");
        Assert.Equal(ControlType.Text, dashboardStatus.ControlType);
        Assert.False(string.IsNullOrWhiteSpace(dashboardStatus.Name));
    }

    [Fact]
    public void 空状態と検索でステータステキストが更新される()
    {
        _fixture.ResetToDashboard();
        var status = _fixture.MainWindow.FindByAutomationId("Dashboard_StatusText");
        var seededStatus = status.Name;
        Assert.False(string.IsNullOrWhiteSpace(seededStatus));

        var searchInput = _fixture.MainWindow.FindByAutomationId("Dashboard_SearchInput").AsTextBox();
        searchInput.Text = "zzz-no-such-document";
        _fixture.MainWindow.InvokeButton("Dashboard_Search");

        var emptyState = _fixture.MainWindow.WaitForAutomationId("Dashboard_EmptyStateMessage", UiTimeout, requireVisible: true);
        Assert.False(string.IsNullOrWhiteSpace(emptyState.Name));

        var filteredStatus = _fixture.MainWindow.WaitUntil(
            () => _fixture.MainWindow.FindByAutomationId("Dashboard_StatusText").Name,
            name => !string.IsNullOrWhiteSpace(name) && name != seededStatus,
            UiTimeout,
            "検索後のステータステキスト");
        Assert.NotEqual(seededStatus, filteredStatus);

        // 空状態では詳細フィルターボタンが非表示なので、検索欄を消して再検索で戻す。
        searchInput = _fixture.MainWindow.FindByAutomationId("Dashboard_SearchInput").AsTextBox();
        searchInput.Focus();
        searchInput.Text = string.Empty;
        _fixture.MainWindow.InvokeButton("Dashboard_Search");
        _fixture.MainWindow.WaitForAutomationId("Dashboard_DocumentGrid", UiTimeout, requireVisible: true);
    }

    [Fact]
    public void タブ移動とシフトタブ移動でフォーカスが往復する()
    {
        _fixture.ResetToDashboard();
        _fixture.MainWindow.InvokeButton("Toolbar_Add");
        _fixture.MainWindow.WaitForAutomationId("Screen_AddEdit", UiTimeout, requireVisible: true);

        var screen = _fixture.MainWindow.FindByAutomationId("Screen_AddEdit");
        screen.Focus();
        Task.Delay(150).GetAwaiter().GetResult();
        var focused = Automation.FocusedElement();
        Assert.NotNull(focused);

        Keyboard.Type(VirtualKeyShort.TAB);
        Task.Delay(150).GetAwaiter().GetResult();
        var second = Automation.FocusedElement();
        Assert.NotNull(second);
        Assert.False(SameElement(focused!, second!), "Tab did not move focus to another element.");

        Keyboard.Press(VirtualKeyShort.SHIFT);
        Keyboard.Type(VirtualKeyShort.TAB);
        Keyboard.Release(VirtualKeyShort.SHIFT);

        UiaProbe.WaitForFocusedElement(focused!, UiTimeout);

        _fixture.MainWindow.InvokeButton("Toolbar_Back");
        _fixture.MainWindow.AssertRootVisible("Screen_Dashboard");
    }

    [Fact]
    public void エスケープで破棄確認を開き取り消すと編集画面に留まる()
    {
        _fixture.ResetToDashboard();
        _fixture.MainWindow.InvokeButton("Toolbar_Add");
        _fixture.MainWindow.WaitForAutomationId("Screen_AddEdit", UiTimeout, requireVisible: true);

        Assert.NotNull(MakeDirtyAndOpenDiscardDialog());
        var cancel = FindDialogButton("キャンセル");
        cancel.Click();
        Assert.True(WaitUntil(() => FindDialog("未保存の変更") is null, UiTimeout), "Cancel did not close the discard dialog.");
        _fixture.MainWindow.WaitForAutomationId("Screen_AddEdit", UiTimeout, requireVisible: true);

        // 破棄を確定すると Dashboard に戻る。キャンセル後は破棄確認を再度開く。
        Assert.NotNull(MakeDirtyAndOpenDiscardDialog());
        FindDialogButton("破棄する").Click();
        _fixture.MainWindow.WaitForAutomationId("Screen_Dashboard", UiTimeout, requireVisible: true);
    }

    [Fact]
    public void 追加フォームの既定ボタンがEnterで保存する()
    {
        _fixture.ResetToDashboard();
        _fixture.MainWindow.InvokeButton("Toolbar_Add");
        _fixture.MainWindow.WaitForAutomationId("Screen_AddEdit", UiTimeout, requireVisible: true);

        var nameBox = _fixture.MainWindow.FindByAutomationId("txtName").AsTextBox();
        nameBox.Focus();
        Task.Delay(200).GetAwaiter().GetResult();
        nameBox.Text = "Keyboard default button check";
        Task.Delay(400).GetAwaiter().GetResult();
        Assert.False(string.IsNullOrWhiteSpace(nameBox.Text));

        Keyboard.Type(VirtualKeyShort.RETURN);

        var saveDialog = WaitForDialog("成功", UiTimeout);
        Assert.NotNull(saveDialog);
        Keyboard.Type(VirtualKeyShort.RETURN);
        Assert.True(WaitUntil(() => FindDialog("成功") is null, UiTimeout), "Enter did not close the save result dialog.");
        _fixture.MainWindow.WaitForAutomationId("Screen_Dashboard", UiTimeout, requireVisible: true);
    }

    [Fact]
    public void 破棄確認ダイアログのボタンがUIA名を持つ()
    {
        _fixture.ResetToDashboard();
        _fixture.MainWindow.InvokeButton("Toolbar_Add");
        _fixture.MainWindow.WaitForAutomationId("Screen_AddEdit", UiTimeout, requireVisible: true);

        var dialog = MakeDirtyAndOpenDiscardDialog();
        Assert.NotNull(dialog);

        var buttons = dialog!.FindAllDescendants(cf => cf.ByControlType(ControlType.Button));
        Assert.NotEmpty(buttons);
        foreach (var button in buttons)
            Assert.False(string.IsNullOrWhiteSpace(button.Name), "Discard dialog exposes a button without a UIA Name.");

        FindDialogButton("キャンセル").Click();
        Assert.True(WaitUntil(() => FindDialog("未保存の変更") is null, UiTimeout), "Cancel did not close the discard dialog.");
        _fixture.MainWindow.WaitForAutomationId("Screen_AddEdit", UiTimeout, requireVisible: true);
        _fixture.ResetToDashboard();
    }

    [Fact]
    public void ツールバーから主要画面へ遷移して戻れる()
    {
        _fixture.ResetToDashboard();

        // メニュー項目のクリックは FlaUI/UIA3 で Avalonia の popup に届かない (measured)。
        // ここでは UIA Invoke が機能する toolbar 経由で到達できる画面だけを対象にする。
        var routes = new (string ToolbarId, string Screen)[]
        {
            ("Toolbar_Add", "Screen_AddEdit"),
            ("Toolbar_Import", "Screen_BatchImport"),
            ("Toolbar_Report", "Screen_Report"),
            ("Toolbar_TreeMap", "Screen_TreeMap"),
            ("Toolbar_StudentWorkspace", "Screen_StudentWorkspace"),
            ("Toolbar_OfficeWorkspace", "Screen_OfficeWorkspace")
        };

        foreach (var (toolbarId, screen) in routes)
        {
            _fixture.MainWindow.InvokeButton(toolbarId);
            _fixture.MainWindow.WaitForAutomationId(screen, UiTimeout, requireVisible: true);

            var root = _fixture.MainWindow.FindByAutomationId(screen);
            Assert.False(root.Properties.IsOffscreen.Value, $"'{screen}' is offscreen after navigation.");

            _fixture.MainWindow.InvokeButton("Toolbar_Back");
            _fixture.MainWindow.AssertRootVisible("Screen_Dashboard");
        }
    }

    [Fact]
    public void ウィンドウを最小サイズにしても主要操作が画面内に残る()
    {
        _fixture.ResetToDashboard();
        var handle = _fixture.MainWindowHandle;
        var (left, top, _, _) = UiaProbe.GetWindowBounds(handle);
        UiaProbe.ResizeWindow(handle, 960, 640);
        try
        {
            Task.Delay(500).GetAwaiter().GetResult();
            var root = _fixture.MainWindow.FindByAutomationId("Screen_Dashboard");
            Assert.False(root.Properties.IsOffscreen.Value, "Dashboard root is offscreen at 960x640.");

            foreach (var automationId in new[] { "Toolbar_Add", "Shell_StatusText", "Dashboard_StatusText" })
            {
                var element = _fixture.MainWindow.FindByAutomationId(automationId);
                Assert.False(element.Properties.IsOffscreen.Value, $"'{automationId}' is offscreen at 960x640.");
            }
        }
        finally
        {
            UiaProbe.ResizeWindow(handle, 1280, 800);
            UiaProbe.MoveWindowTo(handle, Math.Max(0, left), Math.Max(0, top));
            Task.Delay(300).GetAwaiter().GetResult();
        }
    }

    [Fact]
    public void DPIスケーリングが異なるモニタへ移動しても破綻しない()
    {
        _fixture.ResetToDashboard();
        var handle = _fixture.MainWindowHandle;
        var monitors = UiaProbe.GetMonitors();
        Assert.NotEmpty(monitors);

        var originalDpi = UiaProbe.GetWindowDpi(handle);
        var (originalLeft, originalTop, _, _) = UiaProbe.GetWindowBounds(handle);
        var measured = new List<(string Device, int Dpi)>();

        try
        {
            foreach (var monitor in monitors.OrderBy(m => m.Dpi))
            {
                UiaProbe.MoveWindowTo(handle, monitor.Left + 40, monitor.Top + 40);
                var measuredDpi = WaitUntilValue(
                    () => UiaProbe.GetWindowDpi(handle),
                    dpi => dpi == monitor.Dpi,
                    UiTimeout,
                    $"DPI {monitor.Dpi} on {monitor.DeviceName}");
                measured.Add((monitor.DeviceName, measuredDpi));

                var root = _fixture.MainWindow.FindByAutomationId("Screen_Dashboard");
                Assert.False(root.Properties.IsOffscreen.Value, $"Dashboard root is offscreen on {monitor.DeviceName}.");
                var toolbar = _fixture.MainWindow.FindByAutomationId("Toolbar_Add");
                Assert.False(toolbar.Properties.IsOffscreen.Value, $"Toolbar_Add is offscreen on {monitor.DeviceName}.");
                Assert.False(string.IsNullOrWhiteSpace(toolbar.Name), $"Toolbar_Add has no UIA Name on {monitor.DeviceName}.");
            }
        }
        finally
        {
            UiaProbe.MoveWindowTo(handle, originalLeft, originalTop);
            WaitUntilValue(() => UiaProbe.GetWindowDpi(handle), dpi => dpi == originalDpi, UiTimeout, "original DPI");
        }

        Assert.Contains(measured, entry => entry.Dpi == 96);
        if (monitors.Count > 1)
            Assert.Contains(measured, entry => entry.Dpi > 96);
    }

    [Fact]
    public void 一括インポート画面の操作ボタンがUIA名を持つ()
    {
        _fixture.ResetToDashboard();
        _fixture.MainWindow.InvokeButton("Toolbar_Import");
        _fixture.MainWindow.WaitForAutomationId("Screen_BatchImport", UiTimeout, requireVisible: true);

        var buttons = _fixture.MainWindow.FindAllByControlType(ControlType.Button)
            .Where(button => !string.IsNullOrWhiteSpace(button.AutomationId) && button.AutomationId.StartsWith("BatchImport_", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(buttons);
        foreach (var button in buttons)
            Assert.False(string.IsNullOrWhiteSpace(button.Name), $"'{button.AutomationId}' has no UIA Name.");

        _fixture.MainWindow.InvokeButton("Toolbar_Back");
        _fixture.MainWindow.AssertRootVisible("Screen_Dashboard");
    }

    // Avalonia のダイアログは Win32 の独立トップレベルとして列挙されない。
    // process 配下の descendant Window から、Shell 以外のウィンドウを dialog として扱う。
    // (タイトル文字列はコンソール encoding の影響を受けるため比較に使わない)
    /// <summary>
    /// AddEdit を dirty にして Escape で破棄確認を開く。UIA の値設定だけでは
    /// TextChanged が発火しない場合があるため、実キー入力も併用する。
    /// </summary>
    private AutomationElement? MakeDirtyAndOpenDiscardDialog()
    {
        var nameBox = _fixture.MainWindow.FindByAutomationId("txtName").AsTextBox();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            _fixture.EnsureForeground();
            nameBox.Focus();
            Task.Delay(200).GetAwaiter().GetResult();
            if (string.IsNullOrWhiteSpace(nameBox.Text))
                Keyboard.Type("dirty");
            Task.Delay(200).GetAwaiter().GetResult();
            Keyboard.Type(VirtualKeyShort.ESCAPE);

            var dialog = WaitForDialog("未保存の変更", TimeSpan.FromSeconds(4));
            if (dialog is not null)
                return dialog;
        }

        return WaitForDialog("未保存の変更", UiTimeout);
    }

    private AutomationElement FindDialogButton(string label)
    {
        var dialog = FindDialog("未保存の変更")
            ?? throw new InvalidOperationException("Discard dialog is not open.");
        return dialog.FindFirstDescendant(cf => cf.ByName(label))
            ?? throw new InvalidOperationException($"Discard dialog has no '{label}' button.");
    }

    private AutomationElement? FindDialog(string title)
    {
        _ = title;

        // 非表示の OnboardingDialog 等がツリーに残るため、まず可視 Window を探す。
        // 各 Window のプロパティは stale だと PropertyNotSupported を投げるので個別に保護する。
        var windows = new List<AutomationElement>();
        foreach (var element in Automation.GetDesktop().FindAllDescendants(cf => cf.ByProcessId(_fixture.ProcessId)))
        {
            try
            {
                if (element.ControlType != ControlType.Window)
                    continue;
            }
            catch (Exception ex) when (ex is COMException or FlaUI.Core.Exceptions.PropertyNotSupportedException)
            {
                continue;
            }
            windows.Add(element);
        }

        var dialogs = windows.Where(IsDialogWindow).ToList();
        return dialogs.FirstOrDefault(IsVisible) ?? dialogs.FirstOrDefault();
    }

    private bool IsDialogWindow(AutomationElement window)
    {
        try
        {
            return !string.Equals(window.AutomationId, "Shell_MainWindow", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is COMException or FlaUI.Core.Exceptions.PropertyNotSupportedException)
        {
            // プロパティが取れない Window は Shell ではないので dialog 候補として扱う。
            return true;
        }
    }

    private static bool IsVisible(AutomationElement element)
    {
        try { return !element.Properties.IsOffscreen.Value; }
        catch (Exception ex) when (ex is COMException or FlaUI.Core.Exceptions.PropertyNotSupportedException) { return false; }
    }

    private AutomationElement? WaitForDialog(string title, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            var dialog = FindDialog(title);
            if (dialog is not null && dialog.IsAvailable)
                return dialog;
            Task.Delay(100).GetAwaiter().GetResult();
        }
        return null;
    }

    private static bool WaitUntil(Func<bool> probe, TimeSpan timeout)
    {
        return WaitUntilValue(() =>
        {
            try
            {
                return probe();
            }
            catch (Exception ex) when (ex is InvalidOperationException or COMException)
            {
                return false;
            }
        }, value => value, timeout, "condition") is true;
    }

    private static T WaitUntilValue<T>(Func<T> probe, Func<T, bool> condition, TimeSpan timeout, string operation)
    {
        var stopwatch = Stopwatch.StartNew();
        Exception? lastError = null;
        while (stopwatch.Elapsed < timeout)
        {
            try
            {
                var value = probe();
                if (condition(value))
                    return value;
            }
            catch (Exception ex) when (ex is InvalidOperationException or COMException or TimeoutException)
            {
                lastError = ex;
            }
            Task.Delay(100).GetAwaiter().GetResult();
        }

        throw new TimeoutException($"{operation} が {timeout.TotalSeconds:0} 秒以内に完了しませんでした。{lastError?.Message}");
    }

    private static bool SameElement(AutomationElement left, AutomationElement right)
    {
        if (!string.IsNullOrEmpty(left.AutomationId) && left.AutomationId == right.AutomationId)
            return true;
        return left.BoundingRectangle == right.BoundingRectangle && left.ControlType == right.ControlType;
    }
}
