using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Models.Items;

namespace StudyDocumentManager.Views;

/// <summary>
/// Document picker dialog — shows searchable checklist of documents.
/// Returns the list of selected documents, or null if cancelled.
/// </summary>
public partial class AddToCollectionDialog : Window
{
    // ─── Data ───────────────────────────────────────────────────────
    private readonly AddToCollectionDialogState _state;
    private readonly ILocalizationService _loc;
    private bool _updatingHeader;

    /// <summary>Documents selected by the user. Null = cancelled.</summary>
    public List<StudyDocument>? Result { get; private set; }

    // ────────────────────────────────────────────────────────────────
    /// <summary>Parameterless constructor required by Avalonia XAML loader (AVLN3001).</summary>
    public AddToCollectionDialog()
    {
        InitializeComponent();
        _loc = null!;
        _state = new AddToCollectionDialogState([], _loc);
    }

    public AddToCollectionDialog(
        IEnumerable<StudyDocument> allDocuments,
        IEnumerable<int> alreadyInCollection,
        string collectionName,
        ILocalizationService loc) : this()
    {
        _loc = loc;

        // LocalizeExtension はアタッチ時にコード側で設定済みの非空値を上書きしないため、
        // ここで collectionName 入りのタイトルを設定し、言語変更時も同じ書式で更新する。
        void RefreshTitle() => TitleLabel.Text = string.Format(loc["Collection_AddToTitle"], collectionName);
        RefreshTitle();
        loc.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => loc.LanguageChanged -= OnLanguageChanged;

        void OnLanguageChanged(object? sender, EventArgs e) => RefreshTitle();

        var excluded = alreadyInCollection.ToHashSet();
        var items = allDocuments
            .Where(d => !excluded.Contains(d.Id))
            .OrderBy(d => d.Name)
            .Select(d => new SelectableDocumentItem(d))
            .ToList();

        _state = new AddToCollectionDialogState(items, loc);
        DocumentList.ItemsSource = _state.VisibleItems;

        // 選択状態に依存するラベル（件数・すべて選択）も言語切替時に作り直す。
        loc.LanguageChanged += OnSelectionLabelsChanged;
        Closed += (_, _) => loc.LanguageChanged -= OnSelectionLabelsChanged;

        void OnSelectionLabelsChanged(object? sender, EventArgs e)
        {
            _state.ApplyFilter(SearchBox.Text ?? string.Empty);
            SyncStateToView();
        }

        SearchBox.TextChanged += OnSearchChanged;
        SelectAllBtn.Click    += OnSelectAllClicked;
        ConfirmButton.Click   += OnConfirmClicked;
        CancelButton.Click    += OnCancelClicked;
        HeaderCheckBox.IsCheckedChanged += OnHeaderCheckChanged;

        Opened += (_, _) =>
        {
            SearchBox.Focus();
            _state.ApplyFilter(string.Empty);
            SyncStateToView();
        };
    }


    // ─── Search / Filter ────────────────────────────────────────────
    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        _state.ApplyFilter(SearchBox.Text ?? string.Empty);
        SyncStateToView();
    }

    // ─── Select All (header checkbox + button) ──────────────────────
    private void OnSelectAllClicked(object? sender, RoutedEventArgs e)
    {
        _state.ToggleSelectAllVisible();
        SyncStateToView();
    }

    private void OnHeaderCheckChanged(object? sender, RoutedEventArgs e)
    {
        if (_updatingHeader)
            return;

        _state.SetHeaderSelection(HeaderCheckBox.IsChecked == true);
        SyncStateToView();
    }

    // ─── Footer / Confirm button ─────────────────────────────────────
    private void OnItemSelectionChanged(object? sender, RoutedEventArgs e)
        => Dispatcher.UIThread.Post(SyncStateToView, DispatcherPriority.Background);

    // ─── Confirm / Cancel ───────────────────────────────────────────
    private void OnConfirmClicked(object? sender, RoutedEventArgs e)
    {
        Result = _state.GetSelectedDocuments();
        Close();
    }

    private void SyncStateToView()
    {
        CountLabel.Text = _state.CountText;
        SelectedCountBadge.Text = _state.SelectedCountText;
        ConfirmButton.IsEnabled = _state.CanConfirm;
        SelectAllBtn.Content = _state.SelectAllButtonText;

        _updatingHeader = true;
        HeaderCheckBox.IsChecked = _state.HeaderCheckState;
        _updatingHeader = false;
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Result = null;
        Close();
    }
}
