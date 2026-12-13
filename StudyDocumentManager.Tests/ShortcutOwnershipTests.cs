using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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

public sealed class ShortcutOwnershipTests
{
    [Fact]
    public void MainWindow_NavigateCommandParameters_ResolveInNavigationService()
    {
        var xaml = File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Views", "MainWindow.axaml"));
        var navigation = File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Services", "NavigationService.cs"));

        var routeKeys = ParseNavigationRouteKeys(navigation);
        Assert.NotEmpty(routeKeys);

        var parameters = Regex.Matches(xaml, @"<[^>]*\{Binding\s+NavigateCommand\}[^>]*>")
            .Select(match => Regex.Match(match.Value, "CommandParameter=\"([^\"]+)\""))
            .Where(match => match.Success)
            .Select(match => match.Groups[1].Value)
            .Distinct()
            .ToList();

        Assert.NotEmpty(parameters);
        var unknown = parameters.Where(parameter => !routeKeys.Contains(parameter)).ToList();
        Assert.True(unknown.Count == 0,
            "CommandParameter values missing from NavigationService.NavigateTo: " + string.Join(", ", unknown));
    }

    [Fact]
    public void MainWindow_MenuItems_DoNotRegisterWindowLevelHotKeys()
    {
        var xaml = File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Views", "MainWindow.axaml"));

        var menuItemsWithHotKey = Regex.Matches(xaml, @"<MenuItem[^>]*>")
            .Select(match => match.Value)
            .Where(tag => tag.Contains("HotKey=", StringComparison.Ordinal))
            .ToList();

        Assert.True(menuItemsWithHotKey.Count == 0,
            "MenuItem.HotKey registers a window-level KeyBinding that outruns TextBox editing: " +
            string.Join(" | ", menuItemsWithHotKey));
    }

    [AvaloniaFact]
    public void Delete_InFocusedTextBox_EditsTextInsteadOfDeletingDocument()
    {
        var shell = CreateShell();

        try
        {
            Assert.DoesNotContain(shell.Window.KeyBindings, binding => binding.Gesture?.Key == Key.Delete);

            shell.Box.Text = "abc";
            shell.Box.CaretIndex = 1;
            Assert.True(shell.Box.Focus());
            Dispatcher.UIThread.RunJobs();

            shell.Window.KeyPress(Key.Delete, RawInputModifiers.None, PhysicalKey.None, null);

            Assert.Equal("ac", shell.Box.Text);
        }
        finally
        {
            shell.Window.Close();
        }
    }

    [AvaloniaFact]
    public void Delete_OnDashboard_WithFocusedTextBox_DoesNotDeleteSelectedDocument()
    {
        var repository = new RecordingDocumentRepository(
            new StudyDocument { Id = 7, Name = "Notes" });
        var shell = CreateShell(repository: repository, confirm: true);

        try
        {
            shell.Model.CurrentView = shell.Dashboard;
            shell.Dashboard.SelectedDocument = repository.Documents[0];

            shell.Box.Text = "abc";
            shell.Box.CaretIndex = 1;
            Assert.True(shell.Box.Focus());
            Dispatcher.UIThread.RunJobs();

            var args = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Delete,
                KeyModifiers = KeyModifiers.None,
                Source = shell.Window,
            };
            shell.Window.RaiseEvent(args);
            Dispatcher.UIThread.RunJobs();

            // ガードはフォーカス中のテキストエディタに譲る。ウィンドウはキーを消費せず
            // （TextBox が所有する）、選択中の文書も維持されなければならない。
            Assert.False(args.Handled);
            Assert.Empty(repository.DeletedIds);
        }
        finally
        {
            shell.Window.Close();
        }
    }

    [AvaloniaFact]
    public void Delete_OnDashboard_OutsideTextInput_DeletesSelectedDocument()
    {
        var repository = new RecordingDocumentRepository(
            new StudyDocument { Id = 7, Name = "Notes" });
        var shell = CreateShell(show: false, repository: repository, confirm: true);

        try
        {
            shell.Model.CurrentView = shell.Dashboard;
            shell.Dashboard.SelectedDocument = repository.Documents[0];
            shell.Button.Focus();
            Dispatcher.UIThread.RunJobs();

            var args = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.Delete,
                KeyModifiers = KeyModifiers.None,
                Source = shell.Window,
            };
            shell.Window.RaiseEvent(args);
            Dispatcher.UIThread.RunJobs();

            Assert.True(args.Handled);
            Assert.Equal([7], repository.DeletedIds);
        }
        finally
        {
            shell.Window.Close();
        }
    }

    [AvaloniaFact]
    public void CtrlZ_InFocusedTextBox_DoesNotRunDocumentUndo()
    {
        var shell = CreateShell();

        try
        {
            Assert.DoesNotContain(shell.Window.KeyBindings,
                binding => binding.Gesture?.Key == Key.Z && binding.Gesture.KeyModifiers == KeyModifiers.Control);

            shell.Box.Text = "abc";
            Assert.True(shell.Box.Focus());
            Dispatcher.UIThread.RunJobs();

            shell.Window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.None, null);

            Assert.Equal(0, shell.Applier.ApplyCount);
        }
        finally
        {
            shell.Window.Close();
        }
    }

    [AvaloniaFact]
    public void CtrlZ_OutsideTextInput_RunsDocumentUndo()
    {
        var shell = CreateShell();

        try
        {
            shell.Button.Focus();
            Dispatcher.UIThread.RunJobs();

            shell.Window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.None, null);

            Assert.Equal(1, shell.Applier.ApplyCount);
        }
        finally
        {
            shell.Window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(Key.R, RawInputModifiers.Control | RawInputModifiers.Shift, "recycle")]
    [InlineData(Key.D, RawInputModifiers.Control, "duplicates")]
    [InlineData(Key.H, RawInputModifiers.Control, "integrity")]
    [InlineData(Key.C, RawInputModifiers.Control | RawInputModifiers.Shift, "categories")]
    [InlineData(Key.L, RawInputModifiers.Control | RawInputModifiers.Shift, "collections")]
    public void NavigationShortcut_ReachesImplementedRoute(Key key, RawInputModifiers modifiers, string expectedRoute)
    {
        var shell = CreateShell();

        try
        {
            shell.Window.KeyPress(key, modifiers, PhysicalKey.None, null);

            Assert.Equal(expectedRoute, Assert.Single(shell.Nav.Routes));
        }
        finally
        {
            shell.Window.Close();
        }
    }

    [AvaloniaFact]
    public void CtrlU_OnDashboard_OpensEditView()
    {
        var shell = CreateShell(show: false);
        shell.Model.CurrentView = shell.Dashboard;
        shell.Dashboard.SelectedDocument = new StudyDocument { Id = 7, Name = "Notes" };

        var args = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.U,
            KeyModifiers = KeyModifiers.Control,
            Source = shell.Window,
        };
        shell.Window.RaiseEvent(args);

        Assert.True(args.Handled);
        Assert.Equal("addedit", Assert.Single(shell.Nav.Routes));
    }

    [AvaloniaFact]
    public void CtrlM_OpensCategoriesRoute()
    {
        var shell = CreateShell();

        try
        {
            shell.Window.KeyPress(Key.M, RawInputModifiers.Control, PhysicalKey.None, null);

            Assert.Equal("categories", Assert.Single(shell.Nav.Routes));
        }
        finally
        {
            shell.Window.Close();
        }
    }

    [AvaloniaFact]
    public void DashboardCommandShortcuts_StillReachDashboard_WhenTextBoxHasFocus()
    {
        var shell = CreateShell();
        shell.Model.CurrentView = shell.Dashboard;
        shell.Box.Text = "abc";
        Assert.True(shell.Box.Focus());
        Dispatcher.UIThread.RunJobs();

        var filterArgs = new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.F,
            KeyModifiers = KeyModifiers.Control,
            Source = shell.Window,
        };

        try
        {
            shell.Window.RaiseEvent(filterArgs);

            Assert.True(filterArgs.Handled);
            Assert.True(shell.Dashboard.IsAdvancedFilterVisible);

            var refreshArgs = new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Key = Key.F5,
                KeyModifiers = KeyModifiers.None,
                Source = shell.Window,
            };
            shell.Window.RaiseEvent(refreshArgs);
            Assert.True(refreshArgs.Handled);
        }
        finally
        {
            shell.Window.Close();
        }
    }

    [AvaloniaFact]
    public void CtrlShiftI_OutsideDashboard_DoesNotNavigateToDeadRoute()
    {
        var shell = CreateShell();

        try
        {
            shell.Window.KeyPress(Key.I, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.None, null);

            Assert.Empty(shell.Nav.Routes);
        }
        finally
        {
            shell.Window.Close();
        }
    }

    [Fact]
    public void MainWindow_ImportArchiveMenu_KeepsGestureWithoutWindowHotKey()
    {
        var xaml = File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Views", "MainWindow.axaml"));

        var importArchive = Regex.Match(xaml, @"<MenuItem[^>]*AutomationProperties.AutomationId=""Menu_ImportArchive""[^>]*>");
        Assert.True(importArchive.Success);
        Assert.Contains("InputGesture=\"Ctrl+Shift+I\"", importArchive.Value);
    }

    [Fact]
    public void OnboardingShortcutSheet_MatchesImplementedShortcuts()
    {
        var onboarding = File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Views", "OnboardingDialog.axaml"));

        Assert.DoesNotContain("Ctrl + 1..4", onboarding);
        AssertNextLocKey(onboarding, "Onboarding_Key_CtrlZ", "Menu_Undo");
        AssertNextLocKey(onboarding, "Onboarding_Key_CtrlShiftI", "Menu_ImportArchive");
        AssertNextLocKey(onboarding, "Onboarding_Key_CtrlF", "Dashboard_BtnAdvancedFilter");
        AssertNextLocKey(onboarding, "Onboarding_Key_Delete", "Menu_DeleteDocument");
    }

    [Fact]
    public void OnboardingKeycaps_ResolveInAllFourResx()
    {
        var onboarding = File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Views", "OnboardingDialog.axaml"));

        foreach (var resx in new[] { "Strings.resx", "Strings.en.resx", "Strings.vi.resx", "Strings.zh.resx" })
        {
            var resources = File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Resources", resx));
            foreach (Match key in Regex.Matches(onboarding, @"\{loc:Localize\s+(Onboarding_Key_[A-Za-z0-9_]+)\}"))
                Assert.Contains($"<data name=\"{key.Groups[1].Value}\"", resources);
        }
    }

    private static void AssertNextLocKey(string text, string keycapKey, string expectedLocKey)
    {
        var start = text.IndexOf($"{keycapKey}}}", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing shortcut key {keycapKey}");
        var match = Regex.Match(text.Substring(start, Math.Min(700, text.Length - start)),
            @"\{loc:Localize\s+([A-Za-z0-9_]+)\}");
        Assert.True(match.Success, $"No localization key found after shortcut {keycapKey}");
        Assert.Equal(expectedLocKey, match.Groups[1].Value);
    }

    private static HashSet<string> ParseNavigationRouteKeys(string source)
    {
        var start = source.IndexOf("var viewModel = viewKey switch", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = source.IndexOf("_ =>", start, StringComparison.Ordinal);
        Assert.True(end > start);

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match line in Regex.Matches(source[start..end], @"^\s*(.+?)=>\s*", RegexOptions.Multiline))
        {
            foreach (Match quoted in Regex.Matches(line.Groups[1].Value, "\"([^\"]+)\""))
                keys.Add(quoted.Groups[1].Value);
        }

        return keys;
    }

    private sealed record Shell(MainWindow Window, MainWindowModel Model, DashboardModel Dashboard, TextBox Box, Button Button, RecordingNavigationService Nav, RecordingUndoApplier Applier);

    private sealed class PlainViewModel : ModelBase
    {
    }

    private static Shell CreateShell(bool show = true, IDocumentRepository? repository = null, bool confirm = false)
    {
        var localization = new LocalizationStub();
        var nav = new RecordingNavigationService();
        var dashboard = new DashboardModel(
            repository ?? null!, new EmptyRecycleBinRepository(), new EmptyCategoryRepository(), null!, null!,
            new NoopDialogService { ConfirmResult = confirm }, null!, null!, nav, null!, null!, null!, null!, localization);
        var undoService = new RecordingUndoService();
        var applier = new RecordingUndoApplier();
        var model = new MainWindowModel(
            dashboard, nav, new NoopDialogService(), null!, null!, new LifecycleStub(),
            localization, new SettingsStub(), new NoopUpdateService(), applier, undoService);
        model.CurrentView = new PlainViewModel();

        var window = new MainWindow { DataContext = model };
        var panel = (Panel)window.Content!;
        var box = new TextBox { Width = 200 };
        var button = new Button { Content = "focus" };
        DockPanel.SetDock(button, Dock.Top);
        DockPanel.SetDock(box, Dock.Bottom);
        panel.Children.Add(button);
        panel.Children.Add(box);

        if (show)
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        return new Shell(window, model, dashboard, box, button, nav, applier);
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public List<string> Routes { get; } = new();
        public bool CanGoBack => false;
        public void NavigateTo(string viewKey) => Routes.Add(viewKey);
        public void NavigateTo(string viewKey, object? parameter) => Routes.Add(viewKey);
        public void GoBack() { }
    }

    private sealed class RecordingUndoService : IUndoService
    {
        public event Action? StackChanged;
        public bool CanUndo => true;
        public void Push(UndoEntry entry) => StackChanged?.Invoke();
        public UndoEntry? Peek() => new() { DescriptionKey = "Menu_Undo" };
        public UndoEntry? Pop() => Peek();
        public void Clear() { }
    }

    private sealed class RecordingUndoApplier : IUndoApplier
    {
        public int ApplyCount { get; private set; }
        public bool CanUndo => true;
        public void ApplyLast() => ApplyCount++;
    }

    private sealed class NoopDialogService : IDialogService
    {
        public bool ConfirmResult { get; init; }
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
        public Task<bool> ShowConfirmAsync(string title, string message) => Task.FromResult(ConfirmResult);
        public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false) => Task.FromResult(ConfirmResult);
        public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "") => Task.FromResult<string?>(null);
    }

    private sealed class RecordingDocumentRepository(params StudyDocument[] documents) : IDocumentRepository
    {
        public List<StudyDocument> Documents { get; } = [.. documents];
        public List<int> DeletedIds { get; } = [];
        public List<StudyDocument> GetAll() => Documents;
        public StudyDocument? GetById(int id) => Documents.FirstOrDefault(document => document.Id == id);
        public List<StudyDocument> Search(string keyword) => Documents;
        public List<StudyDocument> Filter(string subject, string type) => Documents;
        public List<StudyDocument> SearchAdvanced(string keyword, string subject, string type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant) => Documents;
        public bool Add(StudyDocument document) => false;
        public bool AddWithCatalogs(StudyDocument document) => false;
        public bool Update(StudyDocument document) => true;
        public bool Delete(int id)
        {
            DeletedIds.Add(id);
            Documents.RemoveAll(document => document.Id == id);
            return true;
        }
        public List<string> GetDistinctSubjects() => [];
        public List<string> GetDistinctTypes() => [];
        public List<string> GetDistinctTags() => [];
        public List<StudyDocument> GetUpcomingDeadlines(int days) => [];
        public List<StudyDocument> GetOverdueDocuments() => [];
        public void EnsureSubjectExists(string subject) { }
        public void EnsureTypeExists(string type) { }
    }

    private sealed class EmptyRecycleBinRepository : IRecycleBinRepository
    {
        public List<StudyDocument> GetDeletedDocuments() => [];
        public bool RestoreDocument(int id) => false;
        public bool PermanentDeleteDocument(int id) => false;
        public int EmptyRecycleBin() => 0;
        public int GetDeletedDocumentCount() => 0;
    }

    private sealed class EmptyCategoryRepository : ICategoryRepository
    {
        public List<string> GetAllSubjects() => [];
        public List<string> GetAllTypes() => [];
        public List<(string Name, int Count)> GetSubjectsWithCount() => [];
        public List<(string Name, int Count)> GetTypesWithCount() => [];
        public bool AddSubject(string name) => false;
        public bool AddType(string name) => false;
        public bool UpdateSubjectName(string oldName, string newName) => false;
        public bool UpdateTypeName(string oldName, string newName) => false;
        public bool DeleteDocumentsBySubject(string subjectName) => false;
        public bool DeleteDocumentsByType(string typeName) => false;
        public int GetTotalDocumentCount() => 0;
    }

    private sealed class SettingsStub : ISettingsService
    {
        public string? GetSetting(string key) => null;
        public void SetSetting(string key, string value) { }
    }

    private sealed class LifecycleStub : IApplicationLifecycleService
    {
        public bool IsExiting { get; set; }
        public void RequestShutdown() { }
        public void Shutdown() { }
    }

    private sealed class LocalizationStub : ILocalizationService
    {
        public string this[string key] => key;
        public SupportedLanguage CurrentLanguage => SupportedLanguage.Japanese;
        public void SetLanguage(SupportedLanguage language) => LanguageChanged?.Invoke(this, EventArgs.Empty);
        public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } = Enum.GetValues<SupportedLanguage>();
        public event EventHandler? LanguageChanged;
    }

    private sealed class NoopUpdateService : IUpdateService
    {
        public Task<UpdateInfo?> CheckForUpdateAsync() => Task.FromResult<UpdateInfo?>(null);
        public Task CheckSilentlyAsync() => Task.CompletedTask;
        public Task HandleUpdateAsync(UpdateInfo update) => Task.CompletedTask;
    }

    private static string GetSourceFilePath(params string[] pathSegments)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "StudyDocumentManager.sln")))
                return Path.Combine(directory.FullName, Path.Combine(pathSegments));
        }

        throw new DirectoryNotFoundException("Could not locate the solution root.");
    }
}
