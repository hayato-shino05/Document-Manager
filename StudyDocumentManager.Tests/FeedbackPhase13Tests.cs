using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using StudyDocumentManager.Core;
using StudyDocumentManager.Core.DTOs;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Views;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>Phase 13 / G4: フィードバック、操作ラベル、アフォーダンス、未保存変更ガード。</summary>
public sealed class FeedbackPhase13Tests
{
    [Fact]
    public void DialogService_DefaultConfirmLabels_NoLongerUseSaveText()
    {
        var source = ReadSource("StudyDocumentManager", "Services", "DialogService.cs");

        Assert.DoesNotContain("_loc[\"Action_Save\"]", source);
        Assert.Contains("_loc[\"Dialog_Confirm\"]", source);
        Assert.Contains("_loc[\"Action_Close\"]", source);
    }

    [Fact]
    public void BatchImport_CancelButton_LabelFollowsActionInsteadOfCancelKey()
    {
        var xaml = ReadSource("StudyDocumentManager", "Views", "BatchImport.axaml");
        var buttonStart = xaml.IndexOf("AutomationProperties.AutomationId=\"BatchImport_Cancel\"", StringComparison.Ordinal);

        Assert.True(buttonStart >= 0);
        var button = xaml.Substring(buttonStart, Math.Min(400, xaml.Length - buttonStart));

        Assert.Contains("CancelButtonText", button);
        Assert.DoesNotContain("AddEdit_BtnCancel", button);

        var model = new BatchImportModel(
            new RecordingConfirmDialog(), new NoopFileDialog(), new RecordingNavigation(),
            new LocalizationStub(), new NoopDroppedFileImportService());
        Assert.Equal("Action_Close", model.CancelButtonText);

        model.Files.Add(new FileImportItem { FileName = "a", FilePath = "a.pdf", IsSelected = true });
        Assert.Equal("Action_Close", model.CancelButtonText);
    }

    [Fact]
    public void RecycleBin_RestoreConfirm_UsesRestoreActionLabel()
    {
        var source = ReadSource("StudyDocumentManager", "Models", "RecycleBinModel.cs");

        Assert.Contains("_loc[\"Action_Restore\"]", source);
    }

    [Fact]
    public async Task AddEdit_Cancel_WithDirtyForm_RequiresDiscardConfirmation()
    {
        var dialog = new RecordingConfirmDialog { ConfirmResult = false };
        var navigation = new RecordingNavigation();
        var model = CreateAddEditModel(dialog, navigation);
        model.Name = "Draft";

        await model.CancelCommand.ExecuteAsync(null);

        Assert.Empty(navigation.Routes);
        Assert.Single(dialog.Confirms);
        Assert.Equal("Note_Discard", dialog.Confirms[0].ConfirmText);

        dialog.ConfirmResult = true;
        await model.CancelCommand.ExecuteAsync(null);

        Assert.Equal(["dashboard"], navigation.Routes);
    }

    [Fact]
    public async Task MainWindow_Navigate_WithDirtyAddEdit_BlocksNavigationUntilConfirmed()
    {
        var shell = CreateShell(out var dialog, out var navigation);
        var addEdit = CreateAddEditModel(dialog, navigation);
        addEdit.Name = "Draft";
        shell.CurrentView = addEdit;

        Assert.True(shell.HasUnsavedChanges);

        dialog.ConfirmResult = false;
        await shell.NavigateCommand.ExecuteAsync("categories");

        Assert.Empty(navigation.Routes);
        Assert.Single(dialog.Confirms);

        dialog.ConfirmResult = true;
        await shell.NavigateCommand.ExecuteAsync("categories");

        Assert.Equal(["categories"], navigation.Routes);
    }

    [Fact]
    public async Task MainWindow_GoBack_WithDirtyAddEdit_BlocksBackUntilConfirmed()
    {
        var shell = CreateShell(out var dialog, out var navigation);
        navigation.CanGoBackResult = true;
        var addEdit = CreateAddEditModel(dialog, navigation);
        addEdit.Name = "Draft";
        shell.CurrentView = addEdit;

        dialog.ConfirmResult = false;
        await shell.GoBackCommand.ExecuteAsync(null);

        Assert.Equal(0, navigation.GoBackCalls);

        dialog.ConfirmResult = true;
        await shell.GoBackCommand.ExecuteAsync(null);

        Assert.Equal(1, navigation.GoBackCalls);
    }

    [Fact]
    public async Task MainWindow_Navigate_FromCleanForm_DoesNotAskConfirmation()
    {
        var shell = CreateShell(out var dialog, out var navigation);
        shell.CurrentView = CreateAddEditModel(dialog, navigation);

        await shell.NavigateCommand.ExecuteAsync("categories");

        Assert.Empty(dialog.Confirms);
        Assert.Equal(["categories"], navigation.Routes);
    }

    [Fact]
    public async Task MainWindow_Exit_WithDirtyForm_RequiresConfirmationBeforeShutdown()
    {
        var shell = CreateShell(out var dialog, out var navigation, out var lifecycle);
        var addEdit = CreateAddEditModel(dialog, navigation);
        addEdit.Name = "Draft";
        shell.CurrentView = addEdit;

        dialog.ConfirmResult = false;
        await shell.ExitAppCommand.ExecuteAsync(null);
        Assert.Equal(0, lifecycle.ShutdownCalls);

        dialog.ConfirmResult = true;
        await shell.ExitAppCommand.ExecuteAsync(null);
        Assert.Equal(1, lifecycle.ShutdownCalls);
    }

    [Fact]
    public void MainWindow_Refresh_IsOnlyEnabledOnDashboard()
    {
        var shell = CreateShell(out _, out _);

        Assert.True(shell.RefreshCommand.CanExecute(null));

        shell.CurrentView = new PlainViewModel();
        Assert.False(shell.RefreshCommand.CanExecute(null));
    }

    [Fact]
    public void AddEdit_IsDirty_TracksFieldEdits()
    {
        var model = CreateAddEditModel(new RecordingConfirmDialog(), new RecordingNavigation());
        Assert.False(model.IsDirty);

        model.Subject = "Math";
        Assert.True(model.IsDirty);
    }

    [Fact]
    public void BatchImport_CanImport_RequiresSelectedFilesAndIdleState()
    {
        var model = new BatchImportModel(
            new RecordingConfirmDialog(), new NoopFileDialog(), new RecordingNavigation(),
            new LocalizationStub(), new NoopDroppedFileImportService());

        Assert.False(model.CanImport);

        model.Files.Add(new FileImportItem { FileName = "a", FilePath = "a.pdf", IsSelected = true });
        Assert.True(model.CanImport);

        model.Files[0].IsSelected = false;
        Assert.False(model.CanImport);
    }

    [Fact]
    public void ImportInbox_HasSelection_TracksGridSelection()
    {
        var model = new ImportInboxModel(
            new NoopInboxRepository(), new NoopProcessLauncher(), new RecordingNavigation(), new LocalizationStub());

        Assert.False(model.HasSelection);

        var item = new ImportInboxItem { Id = 1, SourcePath = "x", DisplayName = "x" };
        model.AddSelected(item);

        Assert.True(model.HasSelection);

        model.RemoveSelected(item);
        Assert.False(model.HasSelection);
    }

    [AvaloniaFact]
    public void ToastHost_LivesOutsideDockPanel_AndGetsRealWidth()
    {
        var shell = CreateShell(out _, out _);
        var window = new MainWindow { DataContext = shell, Width = 1280, Height = 800 };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var host = window.FindControl<StackPanel>("ToastHost");
            Assert.NotNull(host);
            Assert.IsNotType<DockPanel>(host!.Parent);

            host.Children.Add(new Border { MinWidth = 300, Height = 40 });
            Dispatcher.UIThread.RunJobs();

            Assert.True(host.Bounds.Width >= 300,
                $"Toast host must arrange with real width, got {host.Bounds.Width}.");
        }
        finally
        {
            window.Close();
        }
    }

    private static MainWindowModel CreateShell(out RecordingConfirmDialog dialog, out RecordingNavigation navigation)
        => CreateShell(out dialog, out navigation, out _);

    private static MainWindowModel CreateShell(out RecordingConfirmDialog dialog, out RecordingNavigation navigation, out RecordingLifecycle lifecycle)
    {
        dialog = new RecordingConfirmDialog();
        navigation = new RecordingNavigation();
        lifecycle = new RecordingLifecycle();
        var localization = new LocalizationStub();
        var dashboard = new DashboardModel(
            null!, null!, null!, null!, null!, dialog, null!, null!, navigation, null!, null!, null!, null!, localization);

        return new MainWindowModel(
            dashboard, navigation, dialog, null!, null!, lifecycle, localization,
            new SettingsStub(), new NoopUpdateService());
    }

    private static AddEditModel CreateAddEditModel(IDialogService dialog, INavigationService navigation)
        => new(new DocumentRepositoryStub(), new CategoryRepositoryStub(), dialog, null!, navigation, new LocalizationStub());

    private static string ReadSource(params string[] segments) => File.ReadAllText(GetSourceFilePath(segments));

    private static string GetSourceFilePath(params string[] pathSegments)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "StudyDocumentManager.sln")))
                return Path.Combine(directory.FullName, Path.Combine(pathSegments));
        }

        throw new DirectoryNotFoundException("Could not locate the solution root.");
    }

    private sealed class PlainViewModel : ModelBase
    {
    }

    private sealed class RecordingConfirmDialog : IDialogService
    {
        public bool ConfirmResult { get; set; } = true;
        public List<(string Title, string Message, string ConfirmText)> Confirms { get; } = new();

        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;

        public Task<bool> ShowConfirmAsync(string title, string message)
            => ShowConfirmAsync(title, message, "Confirm");

        public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false)
        {
            Confirms.Add((title, message, confirmText));
            return Task.FromResult(ConfirmResult);
        }

        public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "")
            => Task.FromResult<string?>(null);
    }

    private sealed class RecordingNavigation : INavigationService
    {
        public List<string> Routes { get; } = new();
        public int GoBackCalls { get; private set; }
        public bool CanGoBackResult { get; set; }
        public bool CanGoBack => CanGoBackResult;

        public void NavigateTo(string viewKey) => Routes.Add(viewKey);
        public void NavigateTo(string viewKey, object? parameter) => Routes.Add(viewKey);
        public void GoBack() => GoBackCalls++;
    }

    private sealed class RecordingLifecycle : IApplicationLifecycleService
    {
        public int ShutdownCalls { get; private set; }
        public void Shutdown() => ShutdownCalls++;
    }

    private sealed class LocalizationStub : ILocalizationService
    {
        public string this[string key] => key;
        public SupportedLanguage CurrentLanguage => SupportedLanguage.Japanese;
        public void SetLanguage(SupportedLanguage language) => LanguageChanged?.Invoke(this, EventArgs.Empty);
        public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } = Enum.GetValues<SupportedLanguage>();
        public event EventHandler? LanguageChanged;
    }

    private sealed class SettingsStub : ISettingsService
    {
        public string? GetSetting(string key) => null;
        public void SetSetting(string key, string value) { }
    }

    private sealed class NoopUpdateService : IUpdateService
    {
        public Task<UpdateInfo?> CheckForUpdateAsync() => Task.FromResult<UpdateInfo?>(null);
        public Task CheckSilentlyAsync() => Task.CompletedTask;
        public Task HandleUpdateAsync(UpdateInfo update) => Task.CompletedTask;
    }

    private sealed class NoopFileDialog : IFileDialogService
    {
        public Task<string?> ShowOpenFileAsync(string title, string? filter = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowOpenFolderAsync(string title) => Task.FromResult<string?>(null);
        public Task<string?> ShowSaveFileAsync(string title, string defaultFileName, string? filter = null) => Task.FromResult<string?>(null);
    }

    private sealed class NoopDroppedFileImportService : IDroppedFileImportService
    {
        public List<string> GetAvailableSubjects(IReadOnlyList<string> fallbackSubjects) => [];
        public List<string> GetAvailableTypes(IReadOnlyList<string> fallbackTypes) => [];
        public DocumentImportOutcome SaveDocument(StudyDocument document) => DocumentImportOutcome.Imported;
        public StudyDocument BuildDocumentFromPath(string filePath) => new() { FilePath = filePath, Name = filePath };
    }

    private sealed class NoopInboxRepository : IImportInboxRepository
    {
        public IReadOnlyList<ImportInboxItem> GetAll(bool includeProcessed = false) => [];
        public ImportInboxItem? GetById(int id) => null;
        public int Add(ImportInboxItem item) => 0;
        public bool Update(ImportInboxItem item) => true;
        public bool UpdateState(int id, ImportInboxState state, string? failureCode = null, ImportInboxState? expectedState = null) => true;
        public int BulkEditMetadata(IReadOnlyList<int> documentIds, BulkEditChanges changes) => 0;
    }

    private sealed class NoopProcessLauncher : IProcessLauncherService
    {
        public void OpenFile(string filePath) { }
        public void RevealInExplorer(string filePath) { }
        public void OpenUrl(string url) { }
    }

    private sealed class DocumentRepositoryStub : IDocumentRepository
    {
        public List<StudyDocument> GetAll() => [];
        public StudyDocument? GetById(int id) => null;
        public List<StudyDocument> Search(string keyword) => [];
        public List<StudyDocument> Filter(string subject, string type) => [];
        public List<StudyDocument> SearchAdvanced(string keyword, string subject, string type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant) => [];
        public bool Add(StudyDocument document) => false;
        public bool AddWithCatalogs(StudyDocument document) => false;
        public bool Update(StudyDocument document) => false;
        public bool Delete(int id) => false;
        public List<string> GetDistinctSubjects() => [];
        public List<string> GetDistinctTypes() => [];
        public List<string> GetDistinctTags() => [];
        public List<StudyDocument> GetUpcomingDeadlines(int days) => [];
        public List<StudyDocument> GetOverdueDocuments() => [];
        public void EnsureSubjectExists(string subject) { }
        public void EnsureTypeExists(string type) { }
    }

    private sealed class CategoryRepositoryStub : ICategoryRepository
    {
        public List<string> GetAllSubjects() => [];
        public List<string> GetAllTypes() => [];
        public List<(string Name, int Count)> GetSubjectsWithCount() => [];
        public List<(string Name, int Count)> GetTypesWithCount() => [];
        public bool AddSubject(string name) => true;
        public bool AddType(string name) => true;
        public bool UpdateSubjectName(string oldName, string newName) => true;
        public bool UpdateTypeName(string oldName, string newName) => true;
        public bool DeleteDocumentsBySubject(string subjectName) => true;
        public bool DeleteDocumentsByType(string typeName) => true;
        public int GetTotalDocumentCount() => 0;
    }
}
