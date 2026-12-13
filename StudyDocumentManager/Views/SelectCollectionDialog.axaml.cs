using Avalonia.Controls;
using Avalonia.Interactivity;
using StudyDocumentManager.Models.Items;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Services;

namespace StudyDocumentManager.Views;

/// <summary>
/// Collection selection dialog with chip-based UI.
/// The "create new" chip reveals an inline name input in the same dialog;
/// confirming it returns <see cref="SelectCollectionDialogState.CreateNewId"/>.
/// </summary>
public partial class SelectCollectionDialog : Window
{
    public int Result { get; private set; } = -1;
    /// <summary>新規作成時に入力されたコレクション名。Result == CreateNewId のときのみ有効。</summary>
    public string? NewCollectionName { get; private set; }

    private readonly SelectCollectionDialogState _state;
    private readonly ILocalizationService _loc;

    private Button? _activeChip;

    public SelectCollectionDialog()
    {
        _loc = null!;
        _state = new SelectCollectionDialogState([], _loc);
    }

    public SelectCollectionDialog(
        string documentName,
        IList<(int Id, string Name, int DocCount)> collections,
        ILocalizationService loc)
    {
        InitializeComponent();
        _loc = loc;
        _state = new SelectCollectionDialogState(collections, loc);

        this.FindControl<TextBlock>("DocNameLabel")!.Text = $"{_loc["Field_Name"]}: \"{documentName}\"";

        var chipsPanel  = this.FindControl<ItemsControl>("ChipsPanel")!;
        var emptyState  = this.FindControl<TextBlock>("EmptyStateText")!;

        if (collections.Count == 0)
        {
            emptyState.IsVisible  = true;
            chipsPanel.IsVisible  = false;
        }
        else
        {
            var items = collections
                .Select(c => new CollectionChipItem(c.Id, c.Name, c.DocCount))
                .ToList();
            chipsPanel.ItemsSource = items;
        }

        var newNameBox = this.FindControl<TextBox>("NewNameBox")!;
        newNameBox.TextChanged += (_, _) => SyncCreateNewState(newNameBox.Text ?? string.Empty);

        this.FindControl<Button>("OkButton")!.Click     += OkClicked;
        this.FindControl<Button>("CancelButton")!.Click += CancelClicked;

        Opened += (_, _) =>
        {
            if (collections.Count == 0)
                this.FindControl<Button>("CreateNewChip")!.Focus();
            else
                chipsPanel.Focus();
        };
    }

    private void OnChipClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button chip || !int.TryParse(chip.Tag?.ToString(), out var id))
            return;

        if (_activeChip != null)
        {
            _activeChip.Classes.Remove("chip-selected");
            _activeChip.Classes.Add("chip");
        }

        chip.Classes.Remove("chip");
        chip.Classes.Add("chip-selected");
        _activeChip = chip;

        _state.Select(id);

        var createNewPanel = this.FindControl<StackPanel>("CreateNewPanel")!;
        var isCreateNew = id == SelectCollectionDialogState.CreateNewId;
        createNewPanel.IsVisible = isCreateNew;

        this.FindControl<TextBlock>("SelectedLabel")!.Text = _state.SelectedLabel;
        this.FindControl<Button>("OkButton")!.IsEnabled    = _state.CanConfirm;

        if (isCreateNew)
        {
            var box = this.FindControl<TextBox>("NewNameBox")!;
            box.Focus();
            SyncCreateNewState(box.Text ?? string.Empty);
        }
    }

    private void SyncCreateNewState(string text)
    {
        if (_state.SelectedId != SelectCollectionDialogState.CreateNewId)
            return;

        var error = _state.ValidateNewName(text);
        var errorText = this.FindControl<TextBlock>("NewNameErrorText")!;
        errorText.Text = error ?? string.Empty;
        errorText.IsVisible = error != null;
        this.FindControl<Button>("OkButton")!.IsEnabled = _state.CanConfirm;
    }

    private void OkClicked(object? sender, RoutedEventArgs e)
    {
        Result = _state.SelectedId;
        if (Result == SelectCollectionDialogState.CreateNewId)
            NewCollectionName = _state.NewCollectionName;
        Close();
    }

    private void CancelClicked(object? sender, RoutedEventArgs e)
    {
        Result = -1;
        Close();
    }
}
