using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Models;
using StudyDocumentManager.Views;
using Xunit;

namespace StudyDocumentManager.Tests;

public class RemainingViewsScreenshotTests
{
    private static string GetScreenshotDirectory()
    {
        var customDir = Environment.GetEnvironmentVariable("SDM_SCREENSHOT_DIR");
        return !string.IsNullOrWhiteSpace(customDir)
            ? customDir
            : Path.Combine(Path.GetTempPath(), "sdm_screenshots");
    }

    private static void SaveRenderedView(Control control, int width, int height, string filename)
    {
        var window = new Window { Width = width, Height = height, Content = control };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        bitmap.Render(window);
        var dir = GetScreenshotDirectory();
        Directory.CreateDirectory(dir);
        bitmap.Save(Path.Combine(dir, filename));
        window.Close();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Capture_RemainingScreens()
    {
        var services = App.Services!;

        var rdModel = services.GetRequiredService<RelatedDocumentsModel>();
        SaveRenderedView(new RelatedDocuments { DataContext = rdModel }, 1200, 750, "fresh_05_RelatedDocuments.png");

        var svModel = services.GetRequiredService<SmartViewsModel>();
        SaveRenderedView(new SmartViews { DataContext = svModel }, 1200, 750, "fresh_16_SmartViews.png");
    }

    private static void SaveWindow(Window window, string filename)
    {
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var size = new PixelSize((int)window.Width, (int)window.Height);
        using var bitmap = new RenderTargetBitmap(size, new Vector(96, 96));
        bitmap.Render(window);
        var dir = GetScreenshotDirectory();
        Directory.CreateDirectory(dir);
        bitmap.Save(Path.Combine(dir, filename));
        window.Close();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Capture_RemainingDialogs()
    {
        var services = App.Services!;
        var loc = services.GetRequiredService<ILocalizationService>();

        SaveWindow(new AffectedItemsPreviewDialog("Delete 3 items", 3, new[] { "Doc A.pdf", "Doc B.pdf", "Doc C.pdf" }, "Undo available", loc) { Width = 520, Height = 420 }, "fresh_dlg_AffectedItemsPreview.png");
        SaveWindow(new BulkEditPreviewDialog(5, new (string, string)[] { ("Subject", "Math") }, loc) { Width = 520, Height = 420 }, "fresh_dlg_BulkEditPreview.png");
        SaveWindow(new ChangeCategoryDialog("Doc.pdf", new[] { "Math", "Physics" }, "Math", loc) { Width = 480, Height = 380 }, "fresh_dlg_ChangeCategory.png");
        SaveWindow(new SelectCollectionDialog("Doc.pdf", new (int, string, int)[] { (1, "Col 1", 3), (2, "Col 2", 5) }, loc) { Width = 480, Height = 420 }, "fresh_dlg_SelectCollection.png");
    }
}
