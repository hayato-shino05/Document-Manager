using System.Diagnostics;
using StudyDocumentManager.Core;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Data.Repositories;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Dashboard のパフォーマンスと空状態の分離の証明テスト。
/// (a) seed 5000 件 + フィルタ不 match → IsEmptyState は false のまま、
///      IsFilterEmptyResult = true でフィルタ用空状態が選ばれる
/// (b) DB 空 → 従来どおり IsEmptyState + Dashboard_EmptyStateMessage
/// (c) LoadDataAsync / ApplyFiltersAsync は Task を返し 5000 件でも所定時間内に完了する
/// </summary>
public sealed class DashboardPerfEmptyStateTests : DatabaseTestBase
{
    private const int SeedCount = 5000;

    private DashboardModel CreateModel(IDocumentRepository? repo = null)
        => new(
            repo ?? new DocumentRepository(Db),
            new DocumentRepository(Db),
            new CategoryRepository(Db),
            new CollectionRepository(Db),
            new RecentFileRepository(Db),
            new RecordingDialogService(),
            new StubFileDialogService(),
            new StubCustomDialog(),
            new StubNavigationService(),
            new StubClipboardService(),
            new StubProcessLauncherService(),
            new StubExport(),
            new StubBackup(),
            new StubLocalizationService());

    private void SeedMany(int count)
    {
        for (var i = 0; i < count; i++)
        {
            Assert.True(Repo.Add(new StudyDocument
            {
                Name = $"Doc {i:D5}",
                Subject = i % 2 == 0 ? "Math" : "Physics",
                Type = "PDF",
                FilePath = $@"C:\docs\{i:D5}.pdf",
                CreatedAt = DateTime.Now
            }));
        }
    }

    [Fact]
    public void FilterNoMatch_WithSeededData_SetsFilterEmptyResult_NotLegacyEmptyState()
    {
        SeedMany(SeedCount);
        var model = CreateModel();
        model.Initialize();

        Assert.Equal(SeedCount, model.Documents.Count);
        Assert.False(model.IsEmptyState);
        Assert.False(model.IsFilterEmptyResult);

        model.SearchKeyword = "zzz-no-such-document-zzz";
        model.SearchCommand.Execute(null);

        Assert.Empty(model.Documents);
        Assert.True(model.IsEmptyState, "結果 0 件なので IsEmptyState は立つ");
        Assert.True(model.IsFilterEmptyResult, "DB に文書があるのでフィルタ用空状態を立てる");
        Assert.True(model.IsDatabaseEmpty == false);
        // 従来メッセージは DB 空専用。フィルタ 0 件では StateMessage は空のまま。
        Assert.Equal(string.Empty, model.StateMessage);
    }

    [Fact]
    public void EmptyDatabase_KeepsLegacyEmptyState_AndNoFilterEmptyResult()
    {
        var model = CreateModel();
        model.Initialize();

        Assert.Empty(model.Documents);
        Assert.True(model.IsEmptyState);
        Assert.True(model.IsDatabaseEmpty);
        Assert.False(model.IsFilterEmptyResult);
        Assert.Equal("Dashboard_EmptyState", model.StateMessage);
    }

    [Fact]
    public void ClearFilterToShowAll_RestoresAllDocuments_WhenFilterEmpty()
    {
        SeedMany(100);
        var model = CreateModel();
        model.Initialize();

        model.SearchKeyword = "no-match-keyword";
        model.SearchCommand.Execute(null);
        Assert.True(model.IsFilterEmptyResult);

        // フィルタ解除ボタンは明示的にフィルタをリセットする（Refresh とは別契約）
        model.ClearFilterToShowAllCommand.Execute(null);

        // リセット後はフィルタなしなので全件が再適用される
        Assert.Equal(100, model.Documents.Count);
        Assert.False(model.IsFilterEmptyResult);
        Assert.False(model.IsEmptyState);
        Assert.Equal(string.Empty, model.SearchKeyword);
        Assert.Equal(100, model.TotalDocuments);
    }

    [Fact]
    public void Refresh_KeepsFilter_WhenFilterEmptyResult()
    {
        SeedMany(100);
        var model = CreateModel();
        model.Initialize();

        model.SearchKeyword = "no-match-keyword";
        model.SearchCommand.Execute(null);
        Assert.True(model.IsFilterEmptyResult);

        // Refresh はフィルタを保持する仕様のため、結果 0 件のまま
        model.RefreshCommand.Execute(null);

        Assert.Equal("no-match-keyword", model.SearchKeyword);
        Assert.Empty(model.Documents);
        Assert.True(model.IsFilterEmptyResult);
    }

    [Fact]
    public async Task LoadDataAsync_With5000Documents_CompletesWithinThreshold()
    {
        SeedMany(SeedCount);
        var model = CreateModel();

        var watch = Stopwatch.StartNew();
        var task = model.LoadDataAsync();
        Assert.IsAssignableFrom<Task>(task);
        // テスト環境（Avalonia 未初期化）では Task.Run 内で同期適用される
        await task;
        await Task.Delay(100);
        watch.Stop();

        Assert.Equal(SeedCount, model.Documents.Count);
        Assert.False(model.IsLoading);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5),
            $"LoadDataAsync for {SeedCount} docs took {watch.ElapsedMilliseconds} ms (threshold 5000 ms)");
    }

    [Fact]
    public async Task ApplyFiltersAsync_With5000Documents_ReturnsCorrectCountWithinThreshold()
    {
        SeedMany(SeedCount);
        var model = CreateModel();
        model.Initialize();

        model.SearchKeyword = "Doc 00001"; // 1 件だけ一致
        var watch = Stopwatch.StartNew();
        var task = model.ApplyFiltersAsync();
        Assert.IsAssignableFrom<Task>(task);
        await task;
        watch.Stop();

        Assert.Single(model.Documents);
        Assert.Equal("Doc 00001", model.Documents[0].Name);
        Assert.False(model.IsFilterEmptyResult);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5),
            $"ApplyFiltersAsync for {SeedCount} docs took {watch.ElapsedMilliseconds} ms (threshold 5000 ms)");
    }

    [Fact]
    public async Task ApplyFiltersAsync_NoMatch_SetsFilterEmptyResultWithinThreshold()
    {
        SeedMany(SeedCount);
        var model = CreateModel();
        model.Initialize();

        model.SearchKeyword = "zzz-no-match";
        var watch = Stopwatch.StartNew();
        await model.ApplyFiltersAsync();
        watch.Stop();

        Assert.Empty(model.Documents);
        // DB に文書があるのでフィルタ用空状態が立つ（IsEmptyState は結果 0 件を意味する）
        Assert.True(model.IsEmptyState);
        Assert.True(model.IsFilterEmptyResult);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5),
            $"ApplyFiltersAsync no-match for {SeedCount} docs took {watch.ElapsedMilliseconds} ms (threshold 5000 ms)");
    }

    [Fact]
    public void View_DeclaresFilterEmptyState_AndKeepsLegacyEmptyStateIds()
    {
        var xaml = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..",
                "StudyDocumentManager", "Views", "Dashboard.axaml"));

        // 従来の空状態 id は維持
        Assert.Contains("AutomationProperties.AutomationId=\"Dashboard_EmptyStateMessage\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"Dashboard_EmptyState_AddButton\"", xaml);
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", xaml);
        // 新しいフィルタ 0 件状態
        Assert.Contains("AutomationProperties.AutomationId=\"Dashboard_EmptyFilterResultMessage\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"Dashboard_EmptyFilter_ClearButton\"", xaml);
        Assert.Contains("{loc:Localize Dashboard_EmptyFilterResult}", xaml);
        Assert.Contains("Command=\"{Binding ClearFilterToShowAllCommand}\"", xaml);
        // DataGrid は内部の ScrollViewer と DataGridRowsPresenter により行仮想化される構成を維持
        Assert.Contains("Name=\"dgvDocuments\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"Dashboard_DocumentGrid\"", xaml);
    }

    [Fact]
    public void Resx_AllFourLanguages_HaveEmptyFilterResultKey()
    {
        foreach (var file in new[] { "Strings.resx", "Strings.en.resx", "Strings.vi.resx", "Strings.zh.resx" })
        {
            var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..",
                "StudyDocumentManager", "Resources", file);
            var content = File.ReadAllText(path);
            Assert.Contains("name=\"Dashboard_EmptyFilterResult\"", content, StringComparison.Ordinal);
        }
    }

    private sealed class StubCustomDialog : ICustomDialogService
    {
        public Task<string?> ShowChangeCategoryAsync(string documentName, IList<string> existingCategories, string currentCategory)
            => Task.FromResult<string?>(null);
        public Task<(int SelectedId, string? NewCollectionName)> ShowSelectCollectionAsync(string documentName, IList<(int Id, string Name, int DocCount)> collections)
            => Task.FromResult((-1, (string?)null));
        public Task<List<StudyDocument>?> ShowDocumentPickerAsync(string collectionName, IEnumerable<StudyDocument> allDocuments, IEnumerable<int> alreadyInCollection)
            => Task.FromResult<List<StudyDocument>?>(null);
        public Task<StudyDocumentManager.Core.DTOs.AddDocumentDraft?> ShowAddDocumentAsync(string filePath, IList<string> subjects, IList<string> types)
            => Task.FromResult<StudyDocumentManager.Core.DTOs.AddDocumentDraft?>(null);
    }

    private sealed class StubExport : IExportService
    {
        public Task<ExportResult> ExportCsvAsync(IReadOnlyList<StudyDocument> documents, string? suggestedFileName)
            => Task.FromResult(new ExportResult(true));
    }

    private sealed class StubBackup : IBackupService
    {
        public Task<(bool Success, string? Path, string? Error)> BackupAsync() => Task.FromResult((true, (string?)null, (string?)null));
        public Task<(bool Success, string? Error)> RestoreAsync() => Task.FromResult((true, (string?)null));
    }
}
