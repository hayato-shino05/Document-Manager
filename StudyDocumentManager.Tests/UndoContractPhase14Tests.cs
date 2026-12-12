using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using StudyDocumentManager.Core;
using StudyDocumentManager.Core.DTOs;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Data.Repositories;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Views;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;
using PersonalNote = StudyDocumentManager.Core.Entities.PersonalNote;

namespace StudyDocumentManager.Tests;

public class UndoServicePinnedMergeEntryTests
{
    private static UndoEntry MergeEntry() => new()
    {
        DescriptionKey = "Duplicate_MergeSuccess",
        DescriptionArgs = ["kept", 1],
        Merge = new MergeUndoSnapshot(new StudyDocument { Id = 1 }, [2], [], [], []),
        CreatedAt = DateTime.Now
    };

    private static UndoEntry MetadataEntry(int id) => new()
    {
        DescriptionKey = "BE_UndoDescription",
        DescriptionArgs = [id],
        Originals = [new StudyDocument { Id = 100 + id }],
        CreatedAt = DateTime.Now
    };

    [Fact]
    public void MergeEntry_SurvivesWhileItStaysWithinCap()
    {
        var undo = new UndoService();
        var mergeEntry = MergeEntry();
        undo.Push(mergeEntry);

        for (var i = 1; i <= 9; i++)
            undo.Push(MetadataEntry(i));

        for (var expected = 9; expected >= 1; expected--)
        {
            var popped = undo.Pop();
            Assert.NotNull(popped);
            Assert.Null(popped!.Merge);
            Assert.Equal(100 + expected, popped.Originals[0].Id);
        }

        Assert.Same(mergeEntry, undo.Peek());
        Assert.NotNull(undo.Pop()!.Merge);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void Push_WhenAllOlderEntriesAreMerges_KeepsJustPushedEntry()
    {
        var undo = new UndoService();
        for (var i = 0; i < 10; i++)
            undo.Push(MergeEntry());

        var newest = new UndoEntry
        {
            DescriptionKey = "UN_DeletedDocuments",
            DescriptionArgs = [1],
            DeletedIds = [99],
            CreatedAt = DateTime.Now
        };
        undo.Push(newest);

        Assert.Same(newest, undo.Peek());
        Assert.Equal([99], undo.Peek()!.DeletedIds);
    }

    [Fact]
    public void Push_WhenMergeFallsBehindCap_InvalidatesMergeAndKeepsLifoOrder()
    {
        var undo = new UndoService();
        undo.Push(MergeEntry());

        for (var i = 1; i <= 12; i++)
            undo.Push(MetadataEntry(i));

        for (var expected = 12; expected >= 3; expected--)
        {
            var popped = undo.Pop();
            Assert.NotNull(popped);
            Assert.Null(popped!.Merge);
            Assert.Equal(100 + expected, popped.Originals[0].Id);
        }

        Assert.False(undo.CanUndo);
    }
}

public class UndoMergeReversibilityEndToEndTests : DatabaseTestBase
{
    [Fact]
    public void MergeThenUndo_RestoresDocumentsNotesMembershipsRelationsAndSurvivorFields()
    {
        var survivor = AddDocument("same", "survivor.pdf");
        survivor.Tags = "alpha";
        survivor.Subject = "Math";
        Assert.True(Repo.Update(survivor));
        var duplicate = AddDocument("same", "duplicate.pdf");
        duplicate.Tags = "beta";
        Assert.True(Repo.Update(duplicate));
        var related = AddDocument("related", "related.pdf");

        var collectionId = Db.CreateCollection("Reading");
        Assert.True(Db.AddDocumentToCollection(collectionId, survivor.Id));
        Assert.True(Db.AddDocumentToCollection(collectionId, duplicate.Id));
        Assert.True(Db.AddDocumentToCollection(collectionId, related.Id));

        Assert.True(Db.SavePersonalNote(new PersonalNote(0, survivor.Id, "general", "Survivor note", false)));
        Assert.True(Db.SavePersonalNote(new PersonalNote(0, duplicate.Id, "action", "Duplicate note", true)));
        var survivorNoteId = Db.GetPersonalNotes(survivor.Id).Single().Id;
        var duplicateNoteId = Db.GetPersonalNotes(duplicate.Id).Single().Id;

        Db.AddDocumentRelation(duplicate.Id, related.Id, "reference");
        Db.AddDocumentRelation(survivor.Id, related.Id, "see-also");

        var undo = new UndoService();
        var snapshot = Repo.CaptureMergeUndo(survivor.Id, [duplicate.Id]);
        Assert.True(Repo.MergeDocuments(survivor.Id, [duplicate.Id]));
        undo.Push(new UndoEntry
        {
            DescriptionKey = "Duplicate_MergeSuccess",
            DescriptionArgs = [survivor.Name, 1],
            Merge = snapshot,
            CreatedAt = DateTime.Now
        });

        Assert.DoesNotContain(Repo.GetAll(), document => document.Id == duplicate.Id);
        Assert.Contains(Db.GetPersonalNotes(survivor.Id), note => note.Id == duplicateNoteId);

        var applier = new UndoApplier(undo, Repo, Repo, new CollectionRepository(Db), Repo);
        applier.ApplyLast();

        Assert.Equal(
            new[] { survivor.Id, duplicate.Id, related.Id }.OrderBy(id => id).ToList(),
            Repo.GetAll().Select(document => document.Id).OrderBy(id => id).ToList());
        Assert.Empty(Repo.GetDeletedDocuments());

        Assert.Equal([survivorNoteId], Db.GetPersonalNotes(survivor.Id).Select(note => note.Id).ToList());
        Assert.Equal([duplicateNoteId], Db.GetPersonalNotes(duplicate.Id).Select(note => note.Id).ToList());

        Assert.Equal(
            new[] { survivor.Id, duplicate.Id, related.Id }.OrderBy(id => id).ToList(),
            new CollectionRepository(Db).GetDocuments(collectionId).Select(document => document.Id).OrderBy(id => id).ToList());

        var duplicateRelations = Db.GetRelatedDocuments(duplicate.Id);
        Assert.Contains(duplicateRelations, relation => relation.Doc.Id == related.Id && relation.RelationType == "reference");
        var survivorRelations = Db.GetRelatedDocuments(survivor.Id);
        Assert.Contains(survivorRelations, relation => relation.Doc.Id == related.Id && relation.RelationType == "see-also");
        Assert.DoesNotContain(survivorRelations, relation => relation.Doc.Id == related.Id && relation.RelationType == "reference");

        Assert.Equal("alpha", Repo.GetById(survivor.Id)!.Tags);
        Assert.Equal("beta", Repo.GetById(duplicate.Id)!.Tags);
        Assert.Equal("Math", Repo.GetById(survivor.Id)!.Subject);

        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void RecycleBinRestore_AfterMerge_ReturnsDocumentOnly_NotMergedContent()
    {
        var survivor = AddDocument("same", "survivor.pdf");
        var duplicate = AddDocument("same", "duplicate.pdf");
        Assert.True(Db.SavePersonalNote(new PersonalNote(0, duplicate.Id, "action", "Duplicate note", false)));
        var noteId = Db.GetPersonalNotes(duplicate.Id).Single().Id;

        var snapshot = Repo.CaptureMergeUndo(survivor.Id, [duplicate.Id]);
        Assert.True(Repo.MergeDocuments(survivor.Id, [duplicate.Id]));

        Assert.Equal(1, Repo.RestoreDocuments([duplicate.Id]));

        Assert.Contains(Repo.GetAll(), document => document.Id == duplicate.Id);
        Assert.Empty(Db.GetPersonalNotes(duplicate.Id));
        Assert.Contains(Db.GetPersonalNotes(survivor.Id), note => note.Id == noteId);
    }

    private StudyDocument AddDocument(string name, string path)
    {
        var document = new StudyDocument { Name = name, FilePath = path };
        Assert.True(Repo.Add(document));
        return Repo.GetAll().Single(item => item.FilePath == path);
    }
}

public class BulkDeleteMetadataUndoTests : DatabaseTestBase
{
    [Fact]
    public async Task MarkImportant_Undo_RestoresImportantFlag()
    {
        var first = new StudyDocument { Name = "A", Subject = "Math", Type = "PDF", IsImportant = false };
        var second = new StudyDocument { Name = "B", Subject = "Math", Type = "PDF", IsImportant = false };
        Assert.True(Repo.Add(first));
        Assert.True(Repo.Add(second));
        var ids = Repo.GetAll().Select(document => document.Id).OrderBy(id => id).ToList();

        var undo = new UndoService();
        var model = new BulkDeleteModel(Repo, Repo, new CategoryRepository(Db), new ConfirmDialog(), new NoopNavigation(), new KeyLocalization(),
            null, null, undo);
        model.Initialize();
        foreach (var row in model.Documents)
            row.IsSelected = true;
        Assert.Equal(ids, model.Documents.Select(row => row.Document.Id).OrderBy(id => id).ToList());

        await model.MarkImportantCommand.ExecuteAsync(null);

        Assert.All(Repo.GetAll(), document => Assert.True(document.IsImportant));
        Assert.True(model.UndoLastCommand.CanExecute(null));

        await model.UndoLastCommand.ExecuteAsync(null);

        Assert.All(Repo.GetAll(), document => Assert.False(document.IsImportant));
        Assert.False(model.UndoLastCommand.CanExecute(null));
    }

    [Fact]
    public async Task ChangeSubject_Undo_RestoresPreviousSubjects()
    {
        Assert.True(Repo.Add(new StudyDocument { Name = "A", Subject = "Math", Type = "PDF" }));
        Assert.True(Repo.Add(new StudyDocument { Name = "B", Subject = "Math", Type = "PDF" }));

        var undo = new UndoService();
        var model = new BulkDeleteModel(Repo, Repo, new CategoryRepository(Db), new ConfirmDialog(), new NoopNavigation(), new KeyLocalization(),
            null, null, undo);
        model.Initialize();
        foreach (var row in model.Documents)
            row.IsSelected = true;
        model.NewSubjectValue = "Physics";

        await model.ChangeSubjectCommand.ExecuteAsync(null);

        Assert.All(Repo.GetAll(), document => Assert.Equal("Physics", document.Subject));
        Assert.True(model.UndoLastCommand.CanExecute(null));

        await model.UndoLastCommand.ExecuteAsync(null);

        Assert.All(Repo.GetAll(), document => Assert.Equal("Math", document.Subject));
        Assert.False(model.UndoLastCommand.CanExecute(null));
    }

    private sealed class ConfirmDialog : IDialogService
    {
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
        public Task<bool> ShowConfirmAsync(string title, string message) => Task.FromResult(true);
        public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false) => Task.FromResult(true);
        public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "") => Task.FromResult<string?>(null);
    }

    private sealed class NoopNavigation : INavigationService
    {
        public bool CanGoBack => false;
        public void NavigateTo(string viewKey) { }
        public void NavigateTo(string viewKey, object? parameter) { }
        public void GoBack() { }
    }

    private sealed class KeyLocalization : ILocalizationService
    {
        public string this[string key] => key == "Filter_AllItems" ? "All" : key;
        public SupportedLanguage CurrentLanguage => SupportedLanguage.Japanese;
        public void SetLanguage(SupportedLanguage language) { }
        public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } = [];
        public event EventHandler? LanguageChanged { add { } remove { } }
    }
}

public class DashboardDeleteUndoTests : DatabaseTestBase
{
    [Fact]
    public async Task DashboardDelete_PushesUndoEntry_AndUndoRestoresDocument()
    {
        Assert.True(Repo.Add(new StudyDocument { Name = "Doomed", Subject = "Math", Type = "PDF" }));
        var documentId = Repo.GetAll().Single().Id;

        var undo = new UndoService();
        var model = new DashboardModel(
            Repo, Repo, new CategoryRepository(Db), new CollectionRepository(Db), null!,
            new ConfirmDialog(), null!, null!, new NoopNavigation(), null!, null!, null!, null!,
            null!, new KeyLocalization(), null, undo);
        model.Initialize();
        model.SelectedDocument = model.Documents.Single();

        await model.DeleteDocumentCommand.ExecuteAsync(null);

        Assert.Contains(Repo.GetDeletedDocuments(), document => document.Id == documentId);
        Assert.True(undo.CanUndo);
        Assert.Equal([documentId], undo.Peek()!.DeletedIds);

        new UndoApplier(undo, Repo, Repo, new CollectionRepository(Db)).ApplyLast();

        Assert.Contains(Repo.GetAll(), document => document.Id == documentId);
        Assert.False(undo.CanUndo);
    }

    private sealed class ConfirmDialog : IDialogService
    {
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
        public Task<bool> ShowConfirmAsync(string title, string message) => Task.FromResult(true);
        public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false) => Task.FromResult(true);
        public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "") => Task.FromResult<string?>(null);
    }

    private sealed class NoopNavigation : INavigationService
    {
        public bool CanGoBack => false;
        public void NavigateTo(string viewKey) { }
        public void NavigateTo(string viewKey, object? parameter) { }
        public void GoBack() { }
    }

    private sealed class KeyLocalization : ILocalizationService
    {
        public string this[string key] => key switch
        {
            "Filter_AllSubjects" => "All",
            "Filter_AllTypes" => "All",
            "Filter_AllStatuses" => "All",
            _ => key
        };
        public SupportedLanguage CurrentLanguage => SupportedLanguage.Japanese;
        public void SetLanguage(SupportedLanguage language) { }
        public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } = [];
        public event EventHandler? LanguageChanged { add { } remove { } }
    }
}

public class MainWindowUndoRefreshTests : DatabaseTestBase
{
    [Fact]
    public async Task UndoOnBulkDeleteView_RefreshesDocumentList()
    {
        Assert.True(Repo.Add(new StudyDocument { Name = "Alpha", Subject = "Math", Type = "PDF" }));
        var documentId = Repo.GetAll().Single().Id;

        var undo = new UndoService();
        var applier = new UndoApplier(undo, Repo, Repo, new CollectionRepository(Db));
        var bulk = new BulkDeleteModel(Repo, Repo, new CategoryRepository(Db), new StubDialogs(), new NoopNavigation(), new RealLocalization(),
            null, new CollectionRepository(Db), undo);
        bulk.Initialize();
        bulk.Documents = [];

        var model = CreateMainWindow(applier, undo);
        model.CurrentView = bulk;

        Assert.Equal(1, Db.BulkSoftDelete([documentId]));
        undo.Push(new UndoEntry { DescriptionKey = "UN_DeletedDocuments", DescriptionArgs = [1], DeletedIds = [documentId] });

        await model.UndoLastCommand.ExecuteAsync(null);

        Assert.Contains(bulk.Documents, row => row.Document.Id == documentId);
    }

    [Fact]
    public async Task UndoOnDuplicateDetectionView_RescansGroups()
    {
        Assert.True(Repo.Add(new StudyDocument { Name = "Same", FilePath = "one.pdf" }));
        Assert.True(Repo.Add(new StudyDocument { Name = "Same", FilePath = "two.pdf" }));
        var documentId = Repo.GetAll().First().Id;

        var undo = new UndoService();
        var applier = new UndoApplier(undo, Repo, Repo, new CollectionRepository(Db));
        var duplicates = new DuplicateDetectionModel(Repo, new StubDialogs(), new RealLocalization(), new StubDuplicateReviewService(), null, null, null);
        Assert.Equal(0, duplicates.TotalGroups);

        var model = CreateMainWindow(applier, undo);
        model.CurrentView = duplicates;

        undo.Push(new UndoEntry
        {
            DescriptionKey = "BE_UndoDescription",
            DescriptionArgs = [1],
            Originals = [Repo.GetById(documentId)!]
        });

        await model.UndoLastCommand.ExecuteAsync(null);

        Assert.Equal(1, duplicates.TotalGroups);
        Assert.True(duplicates.HasResults);
    }

    private static MainWindowModel CreateMainWindow(IUndoApplier applier, IUndoService undo)
    {
        var loc = new RealLocalization();
        var dashboard = new DashboardModel(
            null!, null!, null!, null!, null!, new StubDialogs(), null!, null!,
            new NoopNavigation(), null!, null!, null!, null!, loc);
        return new MainWindowModel(dashboard, new NoopNavigation(), new StubDialogs(), null!, null!,
            new NoopLifecycle(), loc, new NoopSettings(), new NoopUpdate(), applier, undo);
    }

    private sealed class StubDialogs : IDialogService
    {
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
        public Task<bool> ShowConfirmAsync(string title, string message) => Task.FromResult(true);
        public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false) => Task.FromResult(true);
        public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "") => Task.FromResult<string?>(null);
    }

    private sealed class NoopNavigation : INavigationService
    {
        public bool CanGoBack => false;
        public void NavigateTo(string viewKey) { }
        public void NavigateTo(string viewKey, object? parameter) { }
        public void GoBack() { }
    }

    private sealed class NoopLifecycle : IApplicationLifecycleService
    {
        public void Shutdown() { }
    }

    private sealed class NoopSettings : ISettingsService
    {
        public string? GetSetting(string key) => null;
        public void SetSetting(string key, string value) { }
    }

    private sealed class NoopUpdate : IUpdateService
    {
        public Task<UpdateInfo?> CheckForUpdateAsync() => Task.FromResult<UpdateInfo?>(null);
        public Task CheckSilentlyAsync() => Task.CompletedTask;
        public Task HandleUpdateAsync(UpdateInfo update) => Task.CompletedTask;
    }

    private sealed class RealLocalization : ILocalizationService
    {
        private readonly LocalizationService _inner = new();
        public string this[string key] => _inner[key];
        public SupportedLanguage CurrentLanguage => _inner.CurrentLanguage;
        public void SetLanguage(SupportedLanguage language) => _inner.SetLanguage(language);
        public IReadOnlyList<SupportedLanguage> AvailableLanguages => _inner.AvailableLanguages;
        public event EventHandler? LanguageChanged { add { } remove { } }
    }
}

public class DuplicateMergeReversibilityTextTests
{
    [AvaloniaFact]
    public void Dialog_UsesNewReversibilityKey_WhenResourceProvidesIt()
    {
        var loc = new MapLocalization();
        loc.Strings["DuplicateReview_Reversibility"] = "OLD TEXT";
        loc.Strings[DuplicateMergeReviewDialog.ReversibilityKey] = "NEW TEXT";

        var dialog = CreateDialog(loc);
        try
        {
            dialog.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.Equal("NEW TEXT", dialog.FindControl<TextBlock>("ReversibilityNote")!.Text);
        }
        finally
        {
            dialog.Close();
        }
    }

    [AvaloniaFact]
    public void Dialog_FallsBackToExistingKey_WhenNewKeyIsMissing()
    {
        var loc = new MapLocalization();
        loc.Strings["DuplicateReview_Reversibility"] = "OLD TEXT";

        var dialog = CreateDialog(loc);
        try
        {
            dialog.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.Equal("OLD TEXT", dialog.FindControl<TextBlock>("ReversibilityNote")!.Text);
        }
        finally
        {
            dialog.Close();
        }
    }

    private static DuplicateMergeReviewDialog CreateDialog(ILocalizationService loc)
        => new("Group", "reason",
        [
            new StudyDocument { Id = 1, Name = "A.pdf", FilePath = "a.pdf", CreatedAt = DateTime.UtcNow },
            new StudyDocument { Id = 2, Name = "A (copy).pdf", FilePath = "b.pdf", CreatedAt = DateTime.UtcNow }
        ], loc);

    private sealed class MapLocalization : ILocalizationService
    {
        public Dictionary<string, string> Strings { get; } = new(StringComparer.Ordinal);
        public string this[string key] => Strings.TryGetValue(key, out var value) ? value : $"[{key}]";
        public SupportedLanguage CurrentLanguage => SupportedLanguage.Japanese;
        public void SetLanguage(SupportedLanguage language) { }
        public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } = [];
        public event EventHandler? LanguageChanged { add { } remove { } }
    }
}
