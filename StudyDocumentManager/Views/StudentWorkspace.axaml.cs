using Avalonia.Controls;

namespace StudyDocumentManager.Views;

public partial class StudentWorkspace : UserControl
{
    private IDisposable? _datePlaceholders;

    public StudentWorkspace()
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
