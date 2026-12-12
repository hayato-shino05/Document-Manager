using System.Diagnostics;
using System.Runtime.InteropServices;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;

namespace StudyDocumentManager.DesktopSmokeTests;

internal static class UiaProbe
{
    private const int PerMonitorAwareV2 = -4;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hwnd, out WindowRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int width, int height, bool repaint);

    [DllImport("user32.dll")]
    private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDpiAwarenessContext();

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clipRect, EnumMonitorProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo monitorInfo);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int dpiType, out uint dpiX, out uint dpiY);

    private delegate bool EnumMonitorProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    internal readonly record struct DesktopMonitor(string DeviceName, int Left, int Top, int Width, int Height, int Dpi)
    {
        public int ScalingPercent => (int)Math.Round(Dpi / 96.0 * 100);
    }

    public static int GetWindowDpi(IntPtr hwnd) => (int)GetDpiForWindow(hwnd);

    public static (int Left, int Top, int Width, int Height) GetWindowBounds(IntPtr hwnd)
    {
        if (!GetWindowRect(hwnd, out var rect))
            throw new InvalidOperationException($"GetWindowRect failed for window 0x{hwnd.ToInt64():X}.");
        return (rect.Left, rect.Top, rect.Width, rect.Height);
    }

    public static void MoveWindowTo(IntPtr hwnd, int left, int top)
    {
        var (_, _, width, height) = GetWindowBounds(hwnd);
        if (!SetWindowPos(hwnd, IntPtr.Zero, left, top, width, height, SwpNoSize | SwpNoZOrder | SwpNoActivate))
            throw new InvalidOperationException($"SetWindowPos failed for window 0x{hwnd.ToInt64():X}.");
    }

    public static void ResizeWindow(IntPtr hwnd, int width, int height)
    {
        var (left, top, _, _) = GetWindowBounds(hwnd);
        if (!MoveWindow(hwnd, left, top, width, height, repaint: true))
            throw new InvalidOperationException($"MoveWindow failed for window 0x{hwnd.ToInt64():X}.");
    }

    public static IDisposable UsePerMonitorAwareThread()
    {
        var previous = SetThreadDpiAwarenessContext(new IntPtr(PerMonitorAwareV2));
        return new ThreadDpiAwarenessScope(previous);
    }

    public static IReadOnlyList<DesktopMonitor> GetMonitors()
    {
        using var dpiScope = UsePerMonitorAwareThread();
        var monitors = new List<DesktopMonitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
            {
                var dpi = GetDpiForMonitor(monitor, 0, out var dpiX, out _) == 0 ? (int)dpiX : 96;
                monitors.Add(new DesktopMonitor(
                    info.DeviceName,
                    info.Monitor.Left,
                    info.Monitor.Top,
                    info.Monitor.Right - info.Monitor.Left,
                    info.Monitor.Bottom - info.Monitor.Top,
                    dpi));
            }
            return true;
        }, IntPtr.Zero);
        return monitors;
    }

    public static int GetThreadDpi() => (int)GetDpiForWindow(IntPtr.Zero);

    public static void Focus(AutomationElement element)
    {
        element.Focus();
        WaitForFocusedElement(element, TimeSpan.FromSeconds(5));
    }

    public static void WaitForFocusedElement(AutomationElement expected, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            var focused = expected.Automation.FocusedElement();
            if (focused is not null && SameElement(focused, expected))
                return;
            Task.Delay(50).GetAwaiter().GetResult();
        }

        var actual = expected.Automation.FocusedElement();
        throw new TimeoutException(
            $"Expected focus on '{expected.AutomationId}' but focused element is '{actual?.AutomationId}' ('{actual?.Name}').");
    }

    public static bool SameElement(AutomationElement left, AutomationElement right)
    {
        if (left.AutomationId == right.AutomationId && !string.IsNullOrEmpty(left.AutomationId))
            return true;
        if (left.BoundingRectangle == right.BoundingRectangle
            && left.ControlType == right.ControlType
            && left.Name == right.Name)
            return true;
        try
        {
            return left.Equals(right);
        }
        catch (COMException)
        {
            return false;
        }
    }

    public static void AssertElementLooksActionable(AutomationElement element, string automationId)
    {
        if (element.ControlType is not (ControlType.Button or ControlType.SplitButton or ControlType.MenuItem or ControlType.ListItem or ControlType.TabItem))
            throw new InvalidOperationException($"'{automationId}' exposes ControlType '{element.ControlType}' instead of an actionable control.");
        if (string.IsNullOrWhiteSpace(element.Name) || element.Name.Contains("Avalonia.Controls", StringComparison.Ordinal))
            throw new InvalidOperationException($"'{automationId}' exposes a non-accessible UIA Name '{element.Name}'.");
    }

    private sealed class ThreadDpiAwarenessScope(IntPtr previous) : IDisposable
    {
        public void Dispose() => SetThreadDpiAwarenessContext(previous);
    }
}
