using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Views;
using Xunit;
using WatchedFolderView = StudyDocumentManager.Views.WatchedFolder;
using PersonalNoteView = StudyDocumentManager.Views.PersonalNote;

namespace StudyDocumentManager.Tests;

/// <summary>
/// 全画面・全ダイアログを assets/screenshots に順序付きファイル名で一括撮影する。
/// 環境変数 SDM_SCREENSHOT_DIR で出力先を上書きできる。
/// </summary>
public class FullFlowScreenshotTests
{
    private static string GetScreenshotDirectory()
    {
        var customDir = Environment.GetEnvironmentVariable("SDM_SCREENSHOT_DIR");
        return !string.IsNullOrWhiteSpace(customDir)
            ? customDir
            : Path.Combine(GetSolutionRoot(), "assets", "screenshots");
    }

    private static string GetSolutionRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "StudyDocumentManager.sln")))
                return directory.FullName;
        }
        throw new DirectoryNotFoundException("Could not locate the solution root.");
    }

    private static void Save(Window window, string filename)
    {
        Dispatcher.UIThread.RunJobs();
        var size = new PixelSize((int)window.Width, (int)window.Height);
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(window);
        var dir = GetScreenshotDirectory();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, filename);
        bitmap.Save(path);
        Assert.True(File.Exists(path), $"Screenshot artifact was not created at {path}");
    }

    private static void CaptureScreen<TView>(IServiceProvider services, string filename) where TView : Control, new()
    {
        var modelType = typeof(TView) switch
        {
            _ when typeof(TView) == typeof(Dashboard) => typeof(DashboardModel),
            _ when typeof(TView) == typeof(AddEdit) => typeof(AddEditModel),
            _ when typeof(TView) == typeof(CategoryManagement) => typeof(CategoryManagementModel),
            _ when typeof(TView) == typeof(CollectionManagement) => typeof(CollectionManagementModel),
            _ when typeof(TView) == typeof(RecycleBin) => typeof(RecycleBinModel),
            _ when typeof(TView) == typeof(BatchImport) => typeof(BatchImportModel),
            _ when typeof(TView) == typeof(BulkDelete) => typeof(BulkDeleteModel),
            _ when typeof(TView) == typeof(ImportInbox) => typeof(ImportInboxModel),
            _ when typeof(TView) == typeof(WatchedFolderView) => typeof(WatchedFolderModel),
            _ when typeof(TView) == typeof(DuplicateDetection) => typeof(DuplicateDetectionModel),
            _ when typeof(TView) == typeof(FileIntegrityCheck) => typeof(FileIntegrityCheckModel),
            _ when typeof(TView) == typeof(PersonalNoteView) => typeof(PersonalNoteModel),
            _ when typeof(TView) == typeof(RelatedDocuments) => typeof(RelatedDocumentsModel),
            _ when typeof(TView) == typeof(Report) => typeof(ReportModel),
            _ when typeof(TView) == typeof(RecentFiles) => typeof(RecentFilesModel),
            _ when typeof(TView) == typeof(TreeMap) => typeof(TreeMapModel),
            _ when typeof(TView) == typeof(SmartViews) => typeof(SmartViewsModel),
            _ when typeof(TView) == typeof(StudentWorkspace) => typeof(StudentWorkspaceModel),
            _ when typeof(TView) == typeof(OfficeWorkspace) => typeof(OfficeWorkspaceModel),
            _ when typeof(TView) == typeof(RecoveryCenterView) => typeof(RecoveryCenterModel),
            _ => throw new InvalidOperationException($"No model mapping for {typeof(TView).Name}"),
        };

        var model = (ModelBase)services.GetRequiredService(modelType);
        var view = new TView { DataContext = model };
        var window = new Window { Width = 1280, Height = 800, Content = view };
        window.Show();
        Save(window, filename);
        window.Close();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Capture_01_Screens_01_10()
    {
        var services = App.Services!;

        CaptureScreen<Dashboard>(services, "01_01_Dashboard.png");
        CaptureScreen<AddEdit>(services, "01_02_AddEdit.png");
        CaptureScreen<CategoryManagement>(services, "01_03_CategoryManagement.png");
        CaptureScreen<CollectionManagement>(services, "01_04_CollectionManagement.png");
        CaptureScreen<RecycleBin>(services, "01_05_RecycleBin.png");
        CaptureScreen<BatchImport>(services, "01_06_BatchImport.png");
        CaptureScreen<ImportInbox>(services, "01_07_ImportInbox.png");
        CaptureScreen<WatchedFolderView>(services, "01_08_WatchedFolder.png");
        CaptureScreen<BulkDelete>(services, "01_09_BulkDelete.png");
        CaptureScreen<DuplicateDetection>(services, "01_10_DuplicateDetection.png");
    }

    [AvaloniaFact]
    public void Capture_01_Screens_11_20()
    {
        var services = App.Services!;

        CaptureScreen<FileIntegrityCheck>(services, "01_11_FileIntegrityCheck.png");
        CaptureScreen<PersonalNoteView>(services, "01_12_PersonalNote.png");
        CaptureScreen<RelatedDocuments>(services, "01_13_RelatedDocuments.png");
        CaptureScreen<Report>(services, "01_14_Report.png");
        CaptureScreen<RecentFiles>(services, "01_15_RecentFiles.png");
        CaptureScreen<TreeMap>(services, "01_16_TreeMap.png");
        CaptureScreen<SmartViews>(services, "01_17_SmartViews.png");
        CaptureScreen<StudentWorkspace>(services, "01_18_StudentWorkspace.png");
        CaptureScreen<OfficeWorkspace>(services, "01_19_OfficeWorkspace.png");
        CaptureScreen<RecoveryCenterView>(services, "01_20_RecoveryCenter.png");
    }

    [AvaloniaFact]
    public void Capture_02_Dialogs()
    {
        var services = App.Services!;
        var loc = services.GetRequiredService<ILocalizationService>();

        CaptureDialog(new AffectedItemsPreviewDialog("Delete 3 items", 3, new[] { "Doc A.pdf", "Doc B.pdf", "Doc C.pdf" }, "Undo available", loc) { Width = 520, Height = 420 }, "02_01_Dialog_AffectedItemsPreview.png");
        CaptureDialog(new BulkEditPreviewDialog(5, new (string, string)[] { ("Subject", "Math") }, loc) { Width = 520, Height = 420 }, "02_02_Dialog_BulkEditPreview.png");
        CaptureDialog(new ChangeCategoryDialog("Doc.pdf", new[] { "Math", "Physics" }, "Math", loc) { Width = 480, Height = 380 }, "02_03_Dialog_ChangeCategory.png");
        CaptureDialog(new SelectCollectionDialog("Doc.pdf", new (int, string, int)[] { (1, "Col 1", 3), (2, "Col 2", 5) }, loc) { Width = 480, Height = 420 }, "02_04_Dialog_SelectCollection.png");

        var candidates = new List<StudyDocument>
        {
            new() { Id = 1, Name = "Doc A.pdf", FilePath = @"C:\docs\Doc A.pdf", FileSize = 2.5, Subject = "Math", Type = "PDF", CreatedAt = DateTime.UtcNow },
            new() { Id = 2, Name = "Doc A (Copy).pdf", FilePath = @"C:\docs\Doc A (Copy).pdf", FileSize = 2.5, Subject = "Math", Type = "PDF", CreatedAt = DateTime.UtcNow }
        };
        CaptureDialog(new DuplicateMergeReviewDialog("Group 1", "Same Size & Hash", candidates, loc) { Width = 640, Height = 700 }, "02_05_Dialog_DuplicateMergeReview.png");
        CaptureDialog(new AddDocumentDialog(@"C:\docs\Test.pdf", new[] { "Math", "Science" }, new[] { "PDF", "Word" }) { Width = 560, Height = 520 }, "02_06_Dialog_AddDocument.png");
        CaptureDialog(new AddToCollectionDialog(candidates, new HashSet<int>(), "Math Collection", loc) { Width = 560, Height = 520 }, "02_07_Dialog_AddToCollection.png");
    }

    [AvaloniaFact]
    public void Capture_03_OnboardingFlow()
    {
        var services = App.Services!;
        var settings = services.GetRequiredService<ISettingsService>();
        var loc = services.GetService<ILocalizationService>();
        var model = new OnboardingModel(settings, loc);

        var dialog = new OnboardingDialog { DataContext = model, Width = 860, Height = 640 };
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        model.SelectedTabIndex = 0;
        for (var step = 0; step < 5; step++)
        {
            model.CurrentStepIndex = step;
            Save(dialog, $"03_0{step + 1}_Onboarding_TourStep{step + 1}of5.png");
        }

        model.SelectedTabIndex = 1;
        Save(dialog, "03_06_Onboarding_FeatureGuide.png");

        model.SelectedTabIndex = 2;
        Save(dialog, "03_07_Onboarding_Shortcuts.png");

        dialog.Close();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Capture_04_MainWindowShellFlow()
    {
        var services = App.Services!;
        var nav = services.GetRequiredService<NavigationService>();
        var mainModel = services.GetRequiredService<MainWindowModel>();
        nav.SetMainModel(mainModel);

        // 04_01: Dashboard trong MainWindow shell
        nav.NavigateTo("dashboard");
        CaptureMainWindow(mainModel, "04_01_MainWindow_Dashboard.png");

        // 04_02: CategoryManagement trong MainWindow shell
        nav.NavigateTo("categories");
        CaptureMainWindow(mainModel, "04_02_MainWindow_CategoryManagement.png");

        // 04_03: CollectionManagement trong MainWindow shell
        nav.NavigateTo("collections");
        CaptureMainWindow(mainModel, "04_03_MainWindow_CollectionManagement.png");
    }

    private static void CaptureMainWindow(MainWindowModel mainModel, string filename)
    {
        var window = new MainWindow { DataContext = mainModel, Width = 1280, Height = 800 };
        window.Show();
        Save(window, filename);
        window.Close();
        Dispatcher.UIThread.RunJobs();
    }

    private static void CaptureDialog(Window dialog, string filename)
    {
        dialog.Show();
        Save(dialog, filename);
        dialog.Close();
        Dispatcher.UIThread.RunJobs();
    }
}
