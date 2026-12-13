using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;

namespace StudyDocumentManager.Services;

/// <summary>
/// Fluent 2 / Windows 11 の通知に合わせたトースト。表示面は白地にヘアライン境界だけを使い、
/// 重要度は 20px アイコンの前景色でのみ表す。
/// </summary>
public sealed class ToastService : IToastService
{
    private const int MaxVisible = 3;
    private const int EnterDurationMs = 200;
    private const int ExitDurationMs = 170;
    private const int CountdownTickMs = 100;
    private const int ActionDurationMs = 8000;

    private Panel? _container;
    private readonly Queue<ToastEntry> _queue = new();
    private int _visibleCount;

    // Avalonia 11.2 には reduced-motion のプラットフォーム API がないため、
    // 環境変数で初期化し、テストからも切り替えられる単純なフラグにする。
    internal static bool ReducedMotion { get; set; } =
        Environment.GetEnvironmentVariable("SDM_REDUCED_MOTION") == "1";

    public void Show(string message, ToastType type = ToastType.Info, int durationMs = 5000)
    {
        Dispatch(() => ShowInternalAsync(new ToastEntry(message, type, durationMs, null, null)));
    }

    public void Show(string message, ToastType type, int durationMs, string actionLabel, Action? onAction)
    {
        Dispatch(() => ShowInternalAsync(new ToastEntry(message, type, durationMs, actionLabel, onAction)));
    }

    private static void Dispatch(Func<Task> work)
    {
        Dispatcher.UIThread.Post(() => _ = RunSafelyAsync(work));
    }

    // Show は void を保つ必要があるため、タスクはここで握りつぶさずログに残す。
    private static async Task RunSafelyAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            CrashLogger.Log("toast", ex);
        }
    }

    private async Task ShowInternalAsync(ToastEntry entry)
    {
        EnsureContainer();
        if (_container == null)
            return;

        if (_visibleCount >= MaxVisible)
        {
            _queue.Enqueue(entry);
            return;
        }

        await PresentAsync(entry);
    }

    private async Task PresentAsync(ToastEntry entry)
    {
        if (_container == null)
            return;

        _visibleCount++;
        using var countdown = new CancellationTokenSource();
        var toast = BuildToast(entry, countdown);

        _container.Children.Add(toast);
        try
        {
            await AnimateEnterAsync(toast);

            var durationMs = ResolveDuration(entry.Type, entry.DurationMs, entry.OnAction != null);
            if (durationMs > 0)
                await WaitWhilePausedAsync(toast, durationMs, countdown.Token);
            else
                await WaitForCancelAsync(countdown.Token);

            await AnimateExitAsync(toast);
        }
        finally
        {
            _container?.Children.Remove(toast);
            _visibleCount--;

            if (_queue.Count > 0)
            {
                var next = _queue.Dequeue();
                _ = RunSafelyAsync(() => PresentAsync(next));
            }
        }
    }

    // ホバー中またはキーボード フォーカス中は経過時間を進めない。
    private static async Task WaitWhilePausedAsync(Border toast, int durationMs, CancellationToken token)
    {
        var elapsed = 0;
        while (elapsed < durationMs)
        {
            try
            {
                await Task.Delay(CountdownTickMs, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (toast.IsPointerOver || toast.IsKeyboardFocusWithin)
                continue;

            elapsed += CountdownTickMs;
        }
    }

    private static async Task WaitForCancelAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(Timeout.Infinite, token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>自動消滅までの時間を決める。0 以下は自動消滅なし。</summary>
    internal static int ResolveDuration(ToastType type, int durationMs, bool hasAction)
    {
        if (!hasAction)
            return durationMs;

        // 判断を要するエラーは自動で消さない。
        return type == ToastType.Error ? Timeout.Infinite : ActionDurationMs;
    }

    private Border BuildToast(ToastEntry entry, CancellationTokenSource countdown)
    {
        var (iconKey, titleKey, titleFallback, liveSetting) = ResolveSeverity(entry.Type);

        var icon = new Image
        {
            Width = GetDouble("SizeToastIcon", 20),
            Height = GetDouble("SizeToastIcon", 20),
            Source = GetImage(iconKey),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 0, 0)
        };
        Grid.SetColumn(icon, 0);

        var titleBlock = new TextBlock
        {
            Text = GetLocalized(titleKey, titleFallback),
            Foreground = GetBrush("TextPrimary", Brushes.Black),
            FontSize = GetDouble("FontSizeMd", 14),
            FontWeight = FontWeight.SemiBold
        };

        var messageBlock = new TextBlock
        {
            Text = entry.Message,
            Foreground = GetBrush("TextSecondary", Brushes.DimGray),
            FontSize = GetDouble("FontSizeSm", 13),
            FontWeight = FontWeight.Normal,
            TextWrapping = TextWrapping.Wrap
        };

        var content = new StackPanel
        {
            Spacing = GetDouble("Space1", 4),
            Margin = new Thickness(GetDouble("Space4", 12), 0, GetDouble("Space3", 8), 0),
            Children = { titleBlock, messageBlock }
        };

        if (!string.IsNullOrWhiteSpace(entry.ActionLabel) && entry.OnAction != null)
        {
            var actionButton = BuildActionButton(entry.ActionLabel, entry.OnAction, countdown);
            content.Children.Add(actionButton);
        }

        Grid.SetColumn(content, 1);

        var closeButton = BuildCloseButton(countdown);
        Grid.SetColumn(closeButton, 2);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Children = { icon, content, closeButton }
        };

        var toast = new Border
        {
            Background = GetBrush("CardBackground", Brushes.White),
            BorderBrush = GetBrush("CardBorder", new SolidColorBrush(Color.Parse("#E5E5E5"))),
            BorderThickness = new Thickness(1),
            CornerRadius = GetCornerRadius("RadiusMd", new CornerRadius(6)),
            Padding = GetThickness("PaddingToast", new Thickness(12)),
            Width = GetDouble("WidthToast", 360),
            HorizontalAlignment = HorizontalAlignment.Right,
            BoxShadow = new BoxShadows(new BoxShadow
            {
                OffsetX = 0,
                OffsetY = 4,
                Blur = 16,
                Spread = 0,
                Color = GetColor("ToastShadowColor", Color.FromArgb(0x1F, 0, 0, 0))
            }),
            Opacity = ReducedMotion ? 1 : 0,
            RenderTransform = new TranslateTransform(ReducedMotion ? 0 : 8, 0),
            Child = grid
        };

        AutomationProperties.SetAutomationId(toast, "Toast_Item");
        AutomationProperties.SetLiveSetting(toast, liveSetting);
        toast.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            countdown.Cancel();
            e.Handled = true;
        };

        return toast;
    }

    private Button BuildActionButton(string label, Action onAction, CancellationTokenSource countdown)
    {
        var button = new Button
        {
            Content = label,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = GetBrush("AccentBrush", Brushes.RoyalBlue),
            FontSize = GetDouble("FontSizeSm", 13),
            FontWeight = FontWeight.Medium,
            Padding = new Thickness(10, 4, 10, 4),
            CornerRadius = GetCornerRadius("RadiusSm", new CornerRadius(4)),
            MinHeight = 26,
            HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        button.Classes.Add("ghost");
        AutomationProperties.SetAutomationId(button, "Toast_Action");
        button.Click += (_, _) =>
        {
            try
            {
                onAction();
            }
            catch (Exception ex)
            {
                CrashLogger.Log("toast-action", ex);
            }

            countdown.Cancel();
        };
        return button;
    }

    private Button BuildCloseButton(CancellationTokenSource countdown)
    {
        var glyph = new Avalonia.Controls.Shapes.Path
        {
            Stroke = GetBrush("BrushIconNeutral", new SolidColorBrush(Color.Parse("#606060"))),
            StrokeThickness = 1.5,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Stretch = Stretch.None,
            // 1.5px ストロークの角が切れないよう、グリフ寸法に 2px の余白を足す。
            Width = GetDouble("SizeToastCloseGlyph", 8) + 2,
            Height = GetDouble("SizeToastCloseGlyph", 8) + 2,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Data = new GeometryGroup
            {
                Children =
                {
                    new LineGeometry(new Point(1, 1), new Point(9, 9)),
                    new LineGeometry(new Point(9, 1), new Point(1, 9))
                }
            }
        };

        var button = new Button
        {
            Content = glyph,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Width = GetDouble("SizeToastClose", 28),
            Height = GetDouble("SizeToastClose", 28),
            CornerRadius = GetCornerRadius("RadiusSm", new CornerRadius(4)),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top
        };
        button.Classes.Add("ghost");
        AutomationProperties.SetAutomationId(button, "Toast_Close");
        AutomationProperties.SetName(button, GetLocalized("Action_Close", "Close"));
        button.Click += (_, _) => countdown.Cancel();
        return button;
    }

    private async Task AnimateEnterAsync(Border toast)
    {
        var transform = (TranslateTransform)toast.RenderTransform!;
        try
        {
            if (ReducedMotion)
            {
                await RunAsync(toast, new Setter(Visual.OpacityProperty, 0.0), new Setter(Visual.OpacityProperty, 1.0),
                    TimeSpan.FromMilliseconds(120), new CubicEaseOut());
            }
            else
            {
                await RunAsync(toast,
                    new Setter(Visual.OpacityProperty, 0.0), new Setter(Visual.OpacityProperty, 1.0),
                    TimeSpan.FromMilliseconds(EnterDurationMs), new CubicEaseOut(),
                    new Setter(TranslateTransform.XProperty, 8.0), new Setter(TranslateTransform.XProperty, 0.0));
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            toast.Opacity = 1;
            transform.X = 0;
        }
    }

    private async Task AnimateExitAsync(Border toast)
    {
        var transform = (TranslateTransform)toast.RenderTransform!;
        try
        {
            if (ReducedMotion)
            {
                await RunAsync(toast, new Setter(Visual.OpacityProperty, 1.0), new Setter(Visual.OpacityProperty, 0.0),
                    TimeSpan.FromMilliseconds(120), new CubicEaseIn());
            }
            else
            {
                await RunAsync(toast,
                    new Setter(Visual.OpacityProperty, 1.0), new Setter(Visual.OpacityProperty, 0.0),
                    TimeSpan.FromMilliseconds(ExitDurationMs), new CubicEaseIn(),
                    new Setter(TranslateTransform.YProperty, 0.0), new Setter(TranslateTransform.YProperty, 4.0));
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            toast.Opacity = 0;
            transform.Y = 4;
        }
    }

    // Border 自身をアニメーション対象にする。TransformAnimator は対象を Visual として扱うため、
    // TranslateTransform を直接対象にすると InvalidCastException になる。
    private static async Task RunAsync(Animatable target, Setter fromOpacity, Setter toOpacity, TimeSpan duration, Easing easing, Setter? fromSlide = null, Setter? toSlide = null)
    {
        var from = new KeyFrame { Cue = new Cue(0), Setters = { fromOpacity } };
        var to = new KeyFrame { Cue = new Cue(1), Setters = { toOpacity } };
        if (fromSlide != null && toSlide != null)
        {
            from.Setters.Add(fromSlide);
            to.Setters.Add(toSlide);
        }

        var animation = new Animation
        {
            Duration = duration,
            Easing = easing,
            Children = { from, to }
        };

        // キャンセルはタイマー スレッドから UI バインディングを破棄してしまうため使わない。
        // 完了しない場合は待つのをやめ、残ったタスクの例外だけ観測して放置する。
        var animationTask = animation.RunAsync(target);
        if (await Task.WhenAny(animationTask, Task.Delay(duration + TimeSpan.FromMilliseconds(200))) != animationTask)
        {
            _ = animationTask.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            return;
        }

        await animationTask;
    }

    private void EnsureContainer()
    {
        if (_container != null)
            return;

        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return;

        var window = desktop.MainWindow;
        if (window == null)
            return;

        // 名前スコープを持たないウィンドウ（テストや動的構築）では FindControl が
        // InvalidOperationException を投げるため、視覚ツリー走査へフォールバックする。
        StackPanel? host = null;
        try
        {
            host = window.FindControl<StackPanel>("ToastHost");
        }
        catch (InvalidOperationException)
        {
        }

        host ??= window.GetVisualDescendants().OfType<StackPanel>().FirstOrDefault(panel => panel.Name == "ToastHost");
        if (host != null)
        {
            _container = host;
            ConfigureContainer(host);
            return;
        }

        if (window.Content is not Panel rootPanel)
            return;

        var overlay = new StackPanel();
        ConfigureContainer(overlay);
        rootPanel.Children.Add(overlay);
        _container = overlay;
    }

    // 右下 16px、ステータスバー 28px の上 16px。新しいトーストは末尾に追加され下端に来る。
    private static void ConfigureContainer(StackPanel panel)
    {
        panel.HorizontalAlignment = HorizontalAlignment.Right;
        panel.VerticalAlignment = VerticalAlignment.Bottom;
        panel.Spacing = GetDouble("Space3", 8);
        panel.Margin = new Thickness(
            0,
            0,
            GetDouble("Space5", 16),
            GetDouble("HeightStatusBar", 28) + GetDouble("Space5", 16));
        panel.ZIndex = 1000;
        panel.IsHitTestVisible = true;
    }

    private static (string IconKey, string TitleKey, string TitleFallback, AutomationLiveSetting LiveSetting) ResolveSeverity(ToastType type)
    {
        return type switch
        {
            ToastType.Success => ("IconToastSuccess", "Toast_TitleSuccess", "Success", AutomationLiveSetting.Polite),
            ToastType.Error => ("IconToastError", "Toast_TitleError", "Error", AutomationLiveSetting.Assertive),
            ToastType.Warning => ("IconToastWarning", "Toast_TitleWarning", "Warning", AutomationLiveSetting.Assertive),
            _ => ("IconToastInfo", "Toast_TitleInfo", "Info", AutomationLiveSetting.Polite),
        };
    }

    private static object? FindResource(string key)
    {
        if (Application.Current?.TryFindResource(key, out var value) == true)
            return value;
        return null;
    }

    private static IBrush GetBrush(string key, IBrush fallback)
        => FindResource(key) as IBrush ?? fallback;

    private static IImage? GetImage(string key)
        => FindResource(key) as IImage;

    private static double GetDouble(string key, double fallback)
        => FindResource(key) is double value ? value : fallback;

    private static CornerRadius GetCornerRadius(string key, CornerRadius fallback)
        => FindResource(key) is CornerRadius value ? value : fallback;

    private static Thickness GetThickness(string key, Thickness fallback)
        => FindResource(key) is Thickness value ? value : fallback;

    private static Color GetColor(string key, Color fallback)
        => FindResource(key) is Color value ? value : fallback;

    private static string GetLocalized(string key, string fallback)
    {
        try
        {
            if (Application.Current?.TryGetResource("Loc", null, out var resource) == true
                && resource is ILocalizationService loc)
            {
                return loc[key];
            }
        }
        catch
        {
            // ローカライズ未初期化時はフォールバックを使う。
        }
        return fallback;
    }

    private sealed record ToastEntry(string Message, ToastType Type, int DurationMs, string? ActionLabel, Action? OnAction);
}
