using System.Collections.ObjectModel;
using Microsoft.Data.Sqlite;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Services;

namespace StudyDocumentManager.Models;

public partial class ImportInboxModel : ModelBase, IDisposable
{
    private readonly IImportInboxRepository _repository;
    private readonly IProcessLauncherService _processLauncher;
    private readonly INavigationService _navigationService;
    private readonly ILocalizationService _loc;
    private readonly IDroppedFileImportService? _importService;
    private readonly IBulkOperationRepository? _bulkRepository;

    [ObservableProperty] private ObservableCollection<ImportInboxItem> _items = [];
    [ObservableProperty] private ImportInboxState? _stateFilter;
    [ObservableProperty] private StateFilterOption? _selectedStateOption;
    [ObservableProperty] private bool _includeProcessed;
    [ObservableProperty] private ImportInboxItem? _selectedItem;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string _bulkSubject = string.Empty;
    [ObservableProperty] private string _bulkType = string.Empty;
    public ObservableCollection<ImportInboxItem> SelectedItems { get; } = [];

    public ImportInboxModel(IImportInboxRepository repository, IProcessLauncherService processLauncher, INavigationService navigationService, ILocalizationService loc, IDroppedFileImportService? importService = null, IBulkOperationRepository? bulkRepository = null)
    {
        _repository = repository;
        _processLauncher = processLauncher;
        _navigationService = navigationService;
        _loc = loc;
        _importService = importService;
        _bulkRepository = bulkRepository;
        _loc.LanguageChanged += OnLanguageChanged;
        UpdateStateLabels();
        SelectedStateOption = StateOptions[0];
        Refresh();
    }

    public IReadOnlyList<StateFilterOption> StateOptions { get; } = [new(null, "All"), new(ImportInboxState.Pending, "Pending"), new(ImportInboxState.Held, "Held"), new(ImportInboxState.Failed, "Failed"), new(ImportInboxState.MissingMetadata, "MissingMetadata"), new(ImportInboxState.Ambiguous, "Ambiguous"), new(ImportInboxState.Processed, "Processed")];
    public sealed class StateFilterOption(ImportInboxState? state, string label)
    {
        public ImportInboxState? State { get; } = state;
        public string Label { get; private set; } = label;
        public void SetLabel(string label) => Label = label;
        public override string ToString() => Label;
    }
    partial void OnSelectedStateOptionChanged(StateFilterOption? value) { StateFilter = value?.State; }
    public bool HasItems => Items.Count > 0;
    public bool IsEmpty => Items.Count == 0;
    public bool HasSelection => SelectedItem != null || SelectedItems.Count > 0;
    public bool CanRetry => SelectedItem?.State is not ImportInboxState.Processed and not null;
    public bool CanResolveHeld => SelectedItem?.State == ImportInboxState.Held;
    public bool CanBulkEdit => SelectedItems.Any(item => item.DocumentId.HasValue) && (!string.IsNullOrWhiteSpace(BulkSubject) || !string.IsNullOrWhiteSpace(BulkType));
    partial void OnSelectedItemChanged(ImportInboxItem? value)
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanRetry));
        OnPropertyChanged(nameof(CanResolveHeld));
        RetrySelectedCommand.NotifyCanExecuteChanged();
        ResolveHeldCommand.NotifyCanExecuteChanged();
    }
    partial void OnBulkTypeChanged(string value) => NotifyBulkEditState();
    partial void OnBulkSubjectChanged(string value) => NotifyBulkEditState();
    public void AddSelected(ImportInboxItem item) { if (!SelectedItems.Contains(item)) SelectedItems.Add(item); NotifyBulkEditState(); OnPropertyChanged(nameof(HasSelection)); }
    public void RemoveSelected(ImportInboxItem item) { SelectedItems.Remove(item); NotifyBulkEditState(); OnPropertyChanged(nameof(HasSelection)); }
    private void NotifyBulkEditState() { OnPropertyChanged(nameof(CanBulkEdit)); ApplyBulkMetadataCommand.NotifyCanExecuteChanged(); }
    partial void OnIncludeProcessedChanged(bool value) => Refresh();
    partial void OnStateFilterChanged(ImportInboxState? value) => Refresh();
    public void Dispose() => _loc.LanguageChanged -= OnLanguageChanged;
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        UpdateStateLabels();
        Refresh();
    }

    private void UpdateStateLabels()
    {
        foreach (var option in StateOptions)
            option.SetLabel(option.State is null ? _loc["ImportInbox_All"] : _loc[$"ImportInbox_State_{option.State}"]);
        foreach (var item in Items)
        {
            item.StateLabel = _loc[$"ImportInbox_State_{item.State}"];
            item.FailureLabel = FailureCodeToLabel(item.FailureCode);
        }
        OnPropertyChanged(nameof(StateOptions));
    }

    private string FailureCodeToLabel(string? failureCode) => failureCode switch
    {
        "FileError" => _loc["BatchImport_FileError"],
        "PermissionError" => _loc["BatchImport_PermissionError"],
        "DatabaseError" => _loc["BatchImport_DatabaseError"],
        "ImportFailed" => _loc["BatchImport_ItemFailed"],
        _ => string.Empty
    };

    [RelayCommand]
    private void Refresh()
    {
        var source = _repository.GetAll(IncludeProcessed);
        foreach (var item in source)
        {
            item.StateLabel = _loc[$"ImportInbox_State_{item.State}"];
            item.FailureLabel = FailureCodeToLabel(item.FailureCode);
        }
        Items = new ObservableCollection<ImportInboxItem>(StateFilter is null ? source : source.Where(i => i.State == StateFilter));
        SelectedItems.Clear();
        SelectedItem = null;
        NotifyBulkEditState();
        StatusText = FormatStatus();
        ErrorMessage = string.Empty;
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasSelection));
    }

    [RelayCommand]
    private void ApplyBulkMetadata()
    {
        var ids = SelectedItems.Where(item => item.DocumentId.HasValue).Select(item => item.DocumentId!.Value).Distinct().ToList();
        if (_bulkRepository is null || ids.Count == 0 || (string.IsNullOrWhiteSpace(BulkSubject) && string.IsNullOrWhiteSpace(BulkType))) return;
        var outcome = _bulkRepository.BulkEditMetadata(ids, new BulkEditChanges { Subject = string.IsNullOrWhiteSpace(BulkSubject) ? null : BulkSubject.Trim(), Type = string.IsNullOrWhiteSpace(BulkType) ? null : BulkType.Trim() });
        foreach (var item in SelectedItems.Where(item => item.DocumentId.HasValue))
        {
            var documentId = item.DocumentId!.Value;
            if (!outcome.FailedIds.Contains(documentId))
            {
                if (!string.IsNullOrWhiteSpace(BulkSubject)) item.Subject = BulkSubject.Trim();
                if (!string.IsNullOrWhiteSpace(BulkType)) item.Type = BulkType.Trim();
                // まず状態を（現在の行と照合して）更新し、遷移が受理された後で
                // メタデータを書く。古いスナップショットが書き込まれないようにする。
                if (!_repository.UpdateState(item.Id, ImportInboxState.Processed))
                    continue;
                _repository.Update(item);
            }
        }
        Refresh();
        StatusText = outcome.FailedIds.Count == 0
            ? string.Format(_loc["BE_Result_AllSuccess"], outcome.Succeeded, outcome.Requested)
            : string.Format(_loc["BE_Result_Partial"], outcome.Succeeded, outcome.Requested);
    }

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private void RetrySelected()
    {
        if (SelectedItem is null) return;
        // 処理済みの行は再取り込みしない。成功済みの文書が既に保存されている状態で
        // 再保存すると重複になるだけなので、Processed を Held へ降格させない。
        if (SelectedItem.State == ImportInboxState.Processed)
        {
            ErrorMessage = _loc["Msg_Error"];
            return;
        }
        if (!File.Exists(SelectedItem.SourcePath))
        {
            ErrorMessage = _loc["ImportInbox_SourceMissing"];
            return;
        }
        if (_importService is null) return;
        DocumentImportOutcome outcome;
        string? failureCode = null;
        var document = new StudyDocument();
        try
        {
            document = _importService.BuildDocumentFromPath(SelectedItem.SourcePath);
            outcome = _importService.SaveDocument(document);
        }
        catch (IOException)
        {
            outcome = DocumentImportOutcome.Failed;
            failureCode = "FileError";
        }
        catch (UnauthorizedAccessException)
        {
            outcome = DocumentImportOutcome.Failed;
            failureCode = "PermissionError";
        }
        catch (SqliteException)
        {
            outcome = DocumentImportOutcome.Failed;
            failureCode = "DatabaseError";
        }
        catch (Exception)
        {
            outcome = DocumentImportOutcome.Failed;
            failureCode = "ImportFailed";
        }
        var state = outcome switch
        {
            DocumentImportOutcome.Imported => ImportInboxState.Processed,
            DocumentImportOutcome.SkippedDuplicate => ImportInboxState.Held,
            _ => ImportInboxState.Failed
        };
        if (outcome == DocumentImportOutcome.Imported)
        {
            SelectedItem.DocumentId = document.Id;
            SelectedItem.Subject = document.Subject;
            SelectedItem.Type = document.Type;
        }
        // 遷移はリポジトリ側の許可表に照らして現在の DB 状態を条件に書く。拒否された
        // 場合は何も書かない。メタデータも遷移が通った後だけ書く（古い State を
        // 書き戻さないため、Update は状態を扱わない）。Refresh が ErrorMessage を
        // 消すため、後に設定する。
        var transitionRejected = !_repository.UpdateState(SelectedItem.Id, state, failureCode, SelectedItem.State);
        if (!transitionRejected && outcome == DocumentImportOutcome.Imported)
            _repository.Update(SelectedItem);
        Refresh();
        if (transitionRejected)
            ErrorMessage = _loc["Msg_Error"];
    }

    /// <summary>
    /// Held（重複）の行を「解決済み」にする。重複先の文書が既に存在するため
    /// 取り込みは不要、というユーザ判断を記録する唯一の出口。
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanResolveHeld))]
    private void ResolveHeld()
    {
        if (SelectedItem is null) return;
        var transitionRejected = !_repository.UpdateState(SelectedItem.Id, ImportInboxState.Processed);
        Refresh();
        if (transitionRejected)
            ErrorMessage = _loc["Msg_Error"];
    }

    [RelayCommand]
    private void RevealSelected()
    {
        if (SelectedItem is null || !File.Exists(SelectedItem.SourcePath))
        {
            ErrorMessage = _loc["ImportInbox_SourceMissing"];
            return;
        }
        _processLauncher.RevealInExplorer(SelectedItem.SourcePath);
    }

    [RelayCommand]
    private void GoBack() => _navigationService.NavigateTo("dashboard");

    private string FormatStatus() => string.Format(_loc["ImportInbox_Status"], Items.Count);
}
