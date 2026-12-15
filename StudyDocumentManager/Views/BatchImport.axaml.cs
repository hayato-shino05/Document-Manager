using System;
using System.ComponentModel;
using System.Linq;
using Avalonia.Controls;
using StudyDocumentManager.Models;

namespace StudyDocumentManager.Views;

public partial class BatchImport : UserControl
{
    public BatchImport()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is BatchImportModel oldModel)
            oldModel.PropertyChanged -= OnModelPropertyChanged;
        if (DataContext is BatchImportModel newModel)
            newModel.PropertyChanged += OnModelPropertyChanged;
    }

    // DataGridColumn はビジュアルツリー外のため DataContext 継承が効かない。
    // 失敗行があるときだけ Failure 列を出し、0 件なら幅を返して FileName 列を広げる。
    private void OnModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BatchImportModel.HasFailedItems))
            ApplyFailureColumnVisibility();
    }

    private void ApplyFailureColumnVisibility()
    {
        // DataGridColumn はビジュアルツリー外で DataContext 継承も FindControl も効かないため、
        // SortMemberPath で列を特定して表示を切り替える。
        if (DataContext is not BatchImportModel model)
            return;
        var grid = this.FindControl<DataGrid>("FileGrid");
        if (grid is null)
            return;
        foreach (var column in grid.Columns)
        {
            if (column.SortMemberPath == "FailureReason")
                column.IsVisible = model.HasFailedItems;
        }
    }
}
