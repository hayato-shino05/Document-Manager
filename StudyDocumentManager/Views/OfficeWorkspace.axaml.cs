using Avalonia.Controls;

namespace StudyDocumentManager.Views;

public partial class OfficeWorkspace : UserControl
{
    private IDisposable? _datePlaceholders;

    public OfficeWorkspace()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => _datePlaceholders ??= DatePickerPlaceholderResources.Attach(Resources);
        DetachedFromVisualTree += (_, _) =>
        {
            _datePlaceholders?.Dispose();
            _datePlaceholders = null;
        };
    }
}
