using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StudyDocumentManager.Models;

namespace StudyDocumentManager.Views;

public partial class Dashboard : UserControl
{
    private bool _syncing;
    private bool _initialized;
    private PropertyChangedEventHandler? _vmPropertyChangedHandler;

    public Dashboard()
    {
        InitializeComponent();

        DetachedFromVisualTree += (_, _) => DetachVmHandler();
        DetachedFromLogicalTree += (_, _) => DetachVmHandler();

        var dgv = this.FindControl<DataGrid>("dgvDocuments");
        var cboSubject = this.FindControl<ComboBox>("cboSubject");
        var cboType = this.FindControl<ComboBox>("cboType");
        var cboStatus = this.FindControl<ComboBox>("cboStatus");

        // ダブルクリックでファイルを開く
        if (dgv != null)
        {
            dgv.DoubleTapped += (s, e) =>
            {
                if (DataContext is DashboardModel vm && vm.SelectedDocument != null)
                    vm.OpenFileCommand.Execute(null);
            };

            // キーボード操作: Enter で開く、Delete でごみ箱へ、Space で重要フラグを切り替え
            dgv.KeyDown += (s, e) =>
            {
                if (DataContext is not DashboardModel vm || vm.SelectedDocument == null) return;

                if (e.Key == Avalonia.Input.Key.Enter)
                {
                    e.Handled = true;
                    vm.OpenFileCommand.Execute(null);
                }
                else if (e.Key == Avalonia.Input.Key.Delete)
                {
                    e.Handled = true;
                    vm.DeleteDocumentCommand.Execute(null);
                }
                else if (e.Key == Avalonia.Input.Key.Space)
                {
                    e.Handled = true;
                    vm.ToggleImportantCommand.Execute(null);
                }
                else if (e.Key == Avalonia.Input.Key.F2)
                {
                    // F2 で選択行の Name セルをインライン編集開始（Windows Explorer 流儀）
                    if (dgv.SelectedItem is Core.Entities.StudyDocument doc)
                    {
                        e.Handled = true;
                        dgv.CurrentColumn = dgv.Columns[0];
                        dgv.BeginEdit();
                    }
                }
            };

            dgv.SelectionChanged += (s, e) =>
            {
                if (_syncing) return;
                if (DataContext is DashboardModel vm)
                    vm.SelectedDocument = dgv.SelectedItem as Core.Entities.StudyDocument;
            };

            // 編集終了時: Enter なら改名を確定、Escape/フォーカス喪失ならキャンセル。
            // 編集中 TextBox の現在値を取得し、対象文書と合わせて確定コマンドへ渡す。
            dgv.CellEditEnded += (s, e) =>
            {
                if (DataContext is not DashboardModel vm) return;
                if (e.EditAction != DataGridEditAction.Commit) return;
                if (dgv.SelectedItem is not Core.Entities.StudyDocument doc) return;

                var newName = FindEditingTextBox(dgv)?.Text;
                vm.RenameDocumentCommand.Execute(new DashboardModel.RenameDocumentRequest(doc, newName));
            };
        }

        if (cboSubject != null)
        {
            cboSubject.SelectionChanged += (s, e) =>
            {
                if (_syncing) return;
                if (DataContext is DashboardModel vm && cboSubject.SelectedItem is string sel)
                    vm.SelectedSubject = sel;
            };
        }

        if (cboType != null)
        {
            cboType.SelectionChanged += (s, e) =>
            {
                if (_syncing) return;
                if (DataContext is DashboardModel vm && cboType.SelectedItem is string sel)
                    vm.SelectedType = sel;
            };
        }

        if (cboStatus != null)
        {
            cboStatus.SelectionChanged += (s, e) =>
            {
                if (_syncing) return;
                if (DataContext is DashboardModel vm && cboStatus.SelectedItem is StatusOption option)
                    vm.SelectedStatus = option.Value;
            };
        }

        // Loaded はレイアウト後に発火するため、ここで初期化すると以前 StackOverflowException を
        // 引き起こした DataGrid のレイアウトループを回避できる。ガードにより初期化は 1 回だけになる。
        Loaded += (_, _) =>
        {
            if (_initialized) return;
            _initialized = true;
            InitializeData(dgv, cboSubject, cboType, cboStatus);
        };
    }

    private void InitializeData(DataGrid? dgv, ComboBox? cboSubject, ComboBox? cboType, ComboBox? cboStatus)
    {
        if (DataContext is not DashboardModel vm) return;

        // ViewModel のプロパティ変更を購読する（DetachedFromVisualTree で購読解除）
        _vmPropertyChangedHandler = (sender, args) => OnVmPropertyChanged(sender, args, dgv, cboSubject, cboType, cboStatus);
        vm.PropertyChanged += _vmPropertyChangedHandler;

        // データを初期化する（vm.Documents、vm.Subjects、vm.Types を設定）
        vm.Initialize();

        // UI コントロールを同期する
        SyncAll(vm, dgv, cboSubject, cboType, cboStatus);
    }

    private void DetachVmHandler()
    {
        if (DataContext is DashboardModel vm)
            vm.PropertyChanged -= _vmPropertyChangedHandler;
        _vmPropertyChangedHandler = null;
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs args,
        DataGrid? dgv, ComboBox? cboSubject, ComboBox? cboType, ComboBox? cboStatus)
    {
        if (sender is not DashboardModel vm) return;
        if (_syncing) return;

        _syncing = true;
        try
        {
            switch (args.PropertyName)
            {
                case nameof(DashboardModel.Documents):
                    if (dgv != null)
                    {
                        dgv.ItemsSource = vm.Documents;
                        dgv.SelectedItem = vm.SelectedDocument;
                    }
                    break;
                case nameof(DashboardModel.SelectedDocument):
                    if (dgv != null) dgv.SelectedItem = vm.SelectedDocument;
                    break;
                case nameof(DashboardModel.Subjects):
                    SyncComboBox(cboSubject, vm.Subjects, vm.SelectedSubject);
                    break;
                case nameof(DashboardModel.Types):
                    SyncComboBox(cboType, vm.Types, vm.SelectedType);
                    break;
                case nameof(DashboardModel.SelectedSubject):
                    if (cboSubject != null) cboSubject.SelectedItem = vm.SelectedSubject;
                    break;
                case nameof(DashboardModel.SelectedType):
                    if (cboType != null) cboType.SelectedItem = vm.SelectedType;
                    break;
                case nameof(DashboardModel.StatusOptions):
                    SyncStatusComboBox(cboStatus, vm.StatusOptions, vm.SelectedStatus);
                    break;
                case nameof(DashboardModel.SelectedStatus):
                    if (cboStatus != null)
                        cboStatus.SelectedItem = FindStatusOption(vm.StatusOptions, vm.SelectedStatus);
                    break;
            }
        }
        finally { _syncing = false; }
    }

    private void SyncAll(DashboardModel vm, DataGrid? dgv, ComboBox? cboSubject, ComboBox? cboType, ComboBox? cboStatus)
    {
        _syncing = true;
        try
        {
            if (dgv != null) dgv.ItemsSource = vm.Documents;
            SyncComboBox(cboSubject, vm.Subjects, vm.SelectedSubject);
            SyncComboBox(cboType, vm.Types, vm.SelectedType);
            SyncStatusComboBox(cboStatus, vm.StatusOptions, vm.SelectedStatus);
        }
        finally { _syncing = false; }
    }

    private static void SyncComboBox(ComboBox? cbo, System.Collections.IEnumerable items, object? selectedItem)
    {
        if (cbo == null) return;
        cbo.ItemsSource = items;
        cbo.SelectedItem = selectedItem;
    }

    private static void SyncStatusComboBox(ComboBox? cbo, List<StatusOption> options, string selectedValue)
    {
        if (cbo == null) return;
        cbo.ItemsSource = options;
        cbo.SelectedItem = FindStatusOption(options, selectedValue);
    }

    private static StatusOption? FindStatusOption(List<StatusOption> options, string value)
        => options.FirstOrDefault(o => o.Value == value);

    /// <summary>編集中セル内の TextBox を探す。編集が既に終わっていれば null。</summary>
    private static TextBox? FindEditingTextBox(DataGrid grid)
        => grid.GetVisualDescendants().OfType<DataGridRow>()
            .SelectMany(r => r.GetVisualDescendants().OfType<TextBox>())
            .FirstOrDefault();
}
