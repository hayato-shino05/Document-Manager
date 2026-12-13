using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StudyDocumentManager.Core.Entities;

namespace StudyDocumentManager.Models;

// パフォーマンスと空状態の拡張。本体 DashboardModel.cs は別エージェントと共有するため
// この partial にのみ追加する。
public partial class DashboardModel
{
    // DB に文書はあるが現在のフィルタ結果が 0 件のとき true。
    // このとき IsEmptyState は false のままとし、フィルタ用空状態のみを立てる。
    [ObservableProperty] private bool _isFilterEmptyResult;

    /// <summary>
    /// フィルタ解除して全件表示に戻す。フィルタ結果 0 件の空状態ボタンから呼ぶ。
    /// Refresh() はフィルタを保持するため、ここでは明示的にリセットしてから再適用する。
    /// </summary>
    [RelayCommand]
    private void ClearFilterToShowAll()
    {
        _isLoadingData = true;
        try
        {
            SearchKeyword = string.Empty;
            SelectedSubject = FILTER_ALL_SUBJECTS_KEY;
            SelectedType = FILTER_ALL_TYPES_KEY;
            SelectedStatus = FILTER_ALL_STATUS_KEY;
            IsAdvancedFilterVisible = false;
            IsDateFilterEnabled = false;
            FilterFromDate = null;
            FilterToDate = null;
            IsSizeFilterEnabled = false;
            FilterMinSize = 0;
            FilterMaxSize = 100;
            IsImportantOnly = false;
        }
        finally
        {
            _isLoadingData = false;
        }
        // ガードを外した直後に呼ぶ（_isLoadingData 下では ApplyFilters が no-op になる）
        _isApplyingFilters = true;
        try
        {
            ApplyFiltersCore();
        }
        finally
        {
            _isApplyingFilters = false;
        }
    }

    // UpdateVisibleState はフィルタ結果 0 件で IsEmptyState = true にするため、
    // ここで「DB に文書がある」場合だけ IsEmptyState を false へ戻し、
    // 代わりにフィルタ用空状態フラグを立てる。DB 空なら従来どおり IsEmptyState が残る。
    partial void OnIsEmptyStateChanged(bool value)
    {
        if (value && !IsDatabaseEmpty)
        {
            // フィルタ結果 0 件: IsEmptyState は結果 0 件のままとし、専用フラグのみ立てる
            IsFilterEmptyResult = true;
            StateMessage = string.Empty;
        }
        else
        {
            IsFilterEmptyResult = false;
            // DB 空のときは従来どおり空状態メッセージを表示する
            if (value && IsDatabaseEmpty)
                StateMessage = _loc["Dashboard_EmptyState"];
        }
    }

    /// <summary>
    /// 大量データ読み込みを UI スレッド外で実行する。DB 読み取りのみ Task.Run で行い、
    /// ObservableProperty への反映は UI スレッドへ Post して行う。
    /// </summary>
    public Task LoadDataAsync()
    {
        IsLoading = true;
        return Task.Run(() =>
        {
            // バックグラウンドでは DB 読み取りと集計のみ。UI 状態は触らない。
            List<StudyDocument> docs;
            List<string> subjects;
            List<string> types;
            int deletedCount;
            try
            {
                docs = _repository.GetAll();
                subjects = _categoryRepo.GetAllSubjects();
                types = _categoryRepo.GetAllTypes();
                deletedCount = _recycleBinRepo.GetDeletedDocumentCount();
            }
            catch
            {
                ApplyLoadError();
                return;
            }

            ApplyLoadedData(docs, subjects, types, deletedCount);
        });
    }

    private void ApplyLoadedData(List<StudyDocument> docs, List<string> subjects, List<string> types, int deletedCount)
    {
        _isLoadingData = true;
        try
        {
            _allDocuments.Clear();
            _allDocuments.AddRange(docs);
            _availableSubjects = [..subjects];
            _availableTypes = [..types];

            ApplyStats(docs, categoryFromSet: false);
            DeletedCount = deletedCount;

            Subjects = [FILTER_ALL_SUBJECTS_KEY, ..subjects];
            Types = [FILTER_ALL_TYPES_KEY, ..types];
            SelectedSubject = FILTER_ALL_SUBJECTS_KEY;
            SelectedType = FILTER_ALL_TYPES_KEY;
            SelectedStatus = FILTER_ALL_STATUS_KEY;
            Documents = docs.ToList();
            BuildCategoryTree(docs, subjects, types);

            HasLoadError = false;
            UpdateGreeting();
            SetLocalizedStatus("Status_ShownSummary", Documents.Count, TotalDocuments, Documents.Sum(d => d.FileSize ?? 0));
            NotifyStatPropertiesChanged();
            IsEmptyState = docs.Count == 0;
        }
        finally
        {
            _isLoadingData = false;
            OnPropertyChanged(nameof(IsDatabaseEmpty));
            IsLoading = false;
        }

        if (_pendingSavedSearch != null)
        {
            var pending = _pendingSavedSearch;
            _pendingSavedSearch = null;
            ApplySavedSearch(pending);
        }
    }

    private void ApplyLoadError()
    {
        _isLoadingData = true;
        try
        {
            Documents = [];
            HasLoadError = true;
            IsEmptyState = false;
            StateMessage = _loc["Dashboard_LoadError"];
            SetLocalizedStatus("Dashboard_LoadError");
            NotifyStatPropertiesChanged();
        }
        finally
        {
            _isLoadingData = false;
            IsLoading = false;
        }
    }

    /// <summary>
    /// フィルタ適用のうち DB 問い合わせ部分を UI スレッド外で実行する。
    /// 結果反映は UI スレッドへ Post する。テストでは戻り値が Task であることを確認する。
    /// </summary>
    public Task ApplyFiltersAsync()
    {
        if (_isLoadingData || _isApplyingFilters) return Task.CompletedTask;
        _isApplyingFilters = true;
        return Task.Run(() =>
        {
            try
            {
                var results = ComputeFilterResults();
                UpdateVisibleState(results);
            }
            finally
            {
                _isApplyingFilters = false;
            }
        });
    }

    private List<StudyDocument> ComputeFilterResults()
    {
        string keyword = SearchKeyword?.Trim() ?? "";
        string subject = SelectedSubject == FILTER_ALL_SUBJECTS_KEY ? "" : SelectedSubject;
        string type = SelectedType == FILTER_ALL_TYPES_KEY ? "" : SelectedType;
        DateTime? fromDate = IsDateFilterEnabled && FilterFromDate.HasValue ? FilterFromDate.Value.DateTime : null;
        DateTime? toDate = IsDateFilterEnabled && FilterToDate.HasValue ? FilterToDate.Value.DateTime : null;
        double? minSize = IsSizeFilterEnabled ? FilterMinSize : null;
        double? maxSize = IsSizeFilterEnabled ? FilterMaxSize : null;
        bool? isImportant = IsImportantOnly ? true : null;
        string? status = SelectedStatus == FILTER_ALL_STATUS_KEY ? null : SelectedStatus;
        bool hasFilter = !string.IsNullOrEmpty(subject) || !string.IsNullOrEmpty(type)
            || fromDate.HasValue || toDate.HasValue || minSize.HasValue || maxSize.HasValue
            || isImportant.HasValue || !string.IsNullOrEmpty(keyword)
            || status != null;

        return !hasFilter
            ? _repository.GetAll()
            : status != null
                ? _repository.SearchAdvancedWithStatus(keyword, subject, type, fromDate, toDate, minSize, maxSize, isImportant, status)
                : _repository.SearchAdvancedWithNotes(keyword, subject, type, fromDate, toDate, minSize, maxSize, isImportant);
    }
}
