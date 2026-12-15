using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Views;
using Xunit;

namespace StudyDocumentManager.Tests;

public sealed class RecycleBinCheckboxReproTests
{
    private sealed class FakeRecycleRepo : IRecycleBinRepository
    {
        private readonly List<StudyDocument> _docs;
        public FakeRecycleRepo(List<StudyDocument> docs) => _docs = docs;
        public List<StudyDocument> GetDeletedDocuments() => _docs;
        public bool RestoreDocument(int id) => false;
        public bool PermanentDeleteDocument(int id) => false;
        public int EmptyRecycleBin() => 0;
        public int GetDeletedDocumentCount() => _docs.Count;
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void RecycleBin_RowCheckbox_Click_TogglesSelection()
    {
        var services = App.Services!;
        var dialog = services.GetRequiredService<IDialogService>();
        var loc = services.GetRequiredService<ILocalizationService>();

        var docs = new List<StudyDocument>
        {
            new() { Id = 1, Name = "doc-word", Type = "Word", CreatedAt = new DateTime(2026, 8, 12, 10, 22, 14) },
            new() { Id = 2, Name = "doc-pdf", Type = "PDF", CreatedAt = new DateTime(2026, 8, 17, 5, 52, 13) },
        };

        var model = new RecycleBinModel(new FakeRecycleRepo(docs), dialog, loc);
        var view = new RecycleBin { DataContext = model };
        var window = new Window { Width = 1280, Height = 800, Content = view };

        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var grid = view.GetVisualDescendants().OfType<DataGrid>().Single();
            var checkbox = grid.GetVisualDescendants().OfType<CheckBox>().First();
            var center = checkbox.TranslatePoint(
                new Point(checkbox.Bounds.Width / 2, checkbox.Bounds.Height / 2), window);
            Assert.NotNull(center);

            // First click focuses the cell, a following click enters edit mode and toggles.
            for (var i = 0; i < 3 && !model.DeletedItems[0].IsSelected; i++)
                Click(window, center.Value);

            Assert.True(model.DeletedItems[0].IsSelected,
                "clicking the row checkbox must set SelectableDocument.IsSelected");
        }
        finally
        {
            window.Close();
        }
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void RecycleBin_DeletedDateColumn_ShowsDeletedAtAndDashForLegacyRows()
    {
        var services = App.Services!;
        var dialog = services.GetRequiredService<IDialogService>();
        var loc = services.GetRequiredService<ILocalizationService>();

        var docs = new List<StudyDocument>
        {
            new() { Id = 1, Name = "deleted-today", DeletedAt = new DateTime(2026, 9, 3), CreatedAt = new DateTime(2026, 1, 1) },
            new() { Id = 2, Name = "legacy-row", DeletedAt = null, CreatedAt = new DateTime(2026, 1, 2) },
        };

        var model = new RecycleBinModel(new FakeRecycleRepo(docs), dialog, loc);
        var view = new RecycleBin { DataContext = model };
        var window = new Window { Width = 1280, Height = 800, Content = view };

        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            var grid = view.GetVisualDescendants().OfType<DataGrid>().Single();
            var texts = grid.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();

            Assert.Contains("03/09/2026", texts);
            Assert.DoesNotContain("01/01/2026", texts);
            Assert.Contains("—", texts);
        }
        finally
        {
            window.Close();
        }
    }

    private static void Click(Window window, Point point)
    {
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }
}
