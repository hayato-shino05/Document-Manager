using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using StudyDocumentManager.Core.DTOs;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Views;

namespace StudyDocumentManager.Services;

/// <summary>
/// Avalonia の Window ダイアログと StorageProvider を使うダイアログ サービスの実装。
/// </summary>
public class DialogService : IDialogService, IFileDialogService, ICustomDialogService
{
    private readonly ILocalizationService _loc;

    // ダイアログは 1 つずつ直列に表示する。二重クリックや並行フローで
    // ShowDialog が重なると、同一 owner 上にダイアログが入れ子で積まれるため。
    // 先行のダイアログが閉じるまで後続は待機する（取りこぼさない）。
    private readonly SemaphoreSlim _dialogLock = new(1, 1);

    public DialogService(ILocalizationService loc)
    {
        _loc = loc;
    }

    private async Task<T> RunExclusiveAsync<T>(Func<Task<T>> action)
    {
        await _dialogLock.WaitAsync();
        try
        {
            return await action();
        }
        finally
        {
            _dialogLock.Release();
        }
    }

    private async Task RunExclusiveAsync(Func<Task> action)
    {
        await _dialogLock.WaitAsync();
        try
        {
            await action();
        }
        finally
        {
            _dialogLock.Release();
        }
    }

    private Window? GetMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            return desktop.MainWindow ?? (desktop.Windows.Count > 0 ? desktop.Windows[0] : null);
        }
        return null;
    }

    public Task ShowMessageAsync(string title, string message) => RunExclusiveAsync(async () =>
    {
        var (dialog, confirmButton, _) = CreateDialog(title, message, showCancel: false);
        confirmButton.Click += (_, _) => dialog.Close();

        var owner = GetMainWindow();
        if (owner != null)
            await dialog.ShowDialog(owner);
    });

    public Task ShowErrorAsync(string title, string message) => RunExclusiveAsync(async () =>
    {
        var (dialog, confirmButton, _) = CreateDialog(title, message, showCancel: false);
        confirmButton.Click += (_, _) => dialog.Close();

        var owner = GetMainWindow();
        if (owner != null)
            await dialog.ShowDialog(owner);
    });

    public Task<bool> ShowConfirmAsync(string title, string message)
        => ShowConfirmAsync(title, message, _loc["Dialog_Confirm"]);

    public Task<bool> ShowConfirmAsync(string title, string message,
        string confirmText, bool isDanger = false) => RunExclusiveAsync(async () =>
    {
        var (dialog, confirmButton, cancelButton) = CreateDialog(title, message, showCancel: true,
            okText: confirmText, okIsDanger: isDanger);
        var result = false;

        confirmButton.Click += (_, _) => { result = true; dialog.Close(); };
        if (cancelButton != null)
            cancelButton.Click += (_, _) => { result = false; dialog.Close(); };

        var owner = GetMainWindow();
        if (owner == null)
            return false;

        await dialog.ShowDialog(owner);
        return result;
    });

    public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "")
        => RunExclusiveAsync(() => ShowInputCoreAsync(title, label, defaultValue, watermark));

    private async Task<string?> ShowInputCoreAsync(string title, string label, string defaultValue, string watermark)
    {
        string? result = null;
        string liveText = defaultValue;

        var textBox = new TextBox
        {
            Text = defaultValue,
            Watermark = string.IsNullOrEmpty(watermark) ? label : watermark,
            Margin = new Thickness(0, 8, 0, 16)
        };

        textBox.TextChanged += (_, _) =>
        {
            liveText = textBox.Text ?? string.Empty;
        };

        var okButton = new Button
        {
            Content = _loc["Dialog_Confirm"],
            MinWidth = 80,
            IsDefault = true,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            Classes = { "primary" }
        };
        var cancelButton = new Button
        {
            Content = _loc["Action_Cancel"],
            MinWidth = 80,
            IsCancel = true,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            Classes = { "secondary" }
        };

        var buttonRowPanel = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0),
            Children = { okButton, cancelButton }
        };

        var contentPanel = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(24),
            Children =
            {
                new TextBlock { Text = label, FontWeight = Avalonia.Media.FontWeight.Medium },
                textBox,
                buttonRowPanel
            }
        };

        Window? dialog = null;
        dialog = new Window
        {
            Title = title,
            Content = contentPanel,
            Width = 400,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        dialog.Opened += (_, _) =>
        {
            textBox.Focus();
            textBox.CaretIndex = liveText.Length;
        };

        okButton.Click += (_, _) =>
        {
            result = liveText;
            dialog?.Close();
        };

        cancelButton.Click += (_, _) =>
        {
            result = null;
            dialog?.Close();
        };

        var owner = GetMainWindow();

        if (owner == null)
        {
            return null;
        }

        await dialog.ShowDialog(owner);
        return result;
    }

    public async Task<string?> ShowOpenFileAsync(string title, string? filter = null)
    {
        var window = GetMainWindow();
        if (window == null) return null;

        var options = new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = BuildFileFilter(filter)
        };

        var result = await window.StorageProvider.OpenFilePickerAsync(options);
        return result.Count > 0 ? GetLocalPath(result[0]) : null;
    }

    public async Task<string?> ShowOpenFolderAsync(string title)
    {
        var window = GetMainWindow();
        if (window == null) return null;

        var options = new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        };

        var result = await window.StorageProvider.OpenFolderPickerAsync(options);
        return result.Count > 0 ? GetLocalPath(result[0]) : null;
    }

    public async Task<string?> ShowSaveFileAsync(string title, string defaultFileName, string? filter = null)
    {
        var window = GetMainWindow();
        if (window == null) return null;

        var options = new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = defaultFileName,
            FileTypeChoices = BuildFileFilter(filter)
        };

        var result = await window.StorageProvider.SaveFilePickerAsync(options);
        return GetLocalPath(result);
    }

    internal static string? DecodeStoragePath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return null;

        var path = rawPath.Trim();
        if (path.StartsWith("file://", StringComparison.OrdinalIgnoreCase) &&
            Uri.TryCreate(path, UriKind.Absolute, out var uri))
        {
            path = uri.LocalPath;
        }

        return string.IsNullOrWhiteSpace(path) ? null : Uri.UnescapeDataString(path);
    }

    internal static string? GetLocalPath(IStorageItem? item)
    {
        if (item == null) return null;
        var localPath = item.TryGetLocalPath();
        if (string.IsNullOrEmpty(localPath) && item.Path != null)
        {
            localPath = item.Path.IsAbsoluteUri ? item.Path.LocalPath : item.Path.ToString();
        }
        return DecodeStoragePath(localPath);
    }

    public Task<string?> ShowChangeCategoryAsync(string documentName, IList<string> existingCategories, string currentCategory)
        => RunExclusiveAsync(async () =>
    {
        var owner = GetMainWindow();
        if (owner == null) return null;

        var dialog = new ChangeCategoryDialog(documentName, existingCategories, currentCategory, _loc);
        await dialog.ShowDialog(owner);
        return dialog.Result;
    });

    public Task<AddDocumentDraft?> ShowAddDocumentAsync(string filePath, IList<string> subjects, IList<string> types)
        => RunExclusiveAsync(async () =>
    {
        var owner = GetMainWindow();
        if (owner == null) return null;

        var dialog = new AddDocumentDialog(filePath, subjects, types);
        var result = await dialog.ShowDialog<bool?>(owner);
        return result == true ? dialog.Result : null;
    });

    public Task<List<StudyDocument>?> ShowDocumentPickerAsync(
        string collectionName,
        IEnumerable<StudyDocument> allDocuments,
        IEnumerable<int> alreadyInCollection) => RunExclusiveAsync(async () =>
    {
        var owner = GetMainWindow();
        if (owner == null) return null;

        var dialog = new AddToCollectionDialog(
            allDocuments,
            alreadyInCollection,
            collectionName,
            _loc);

        await dialog.ShowDialog(owner);
        return dialog.Result;
    });

    public Task<(int SelectedId, string? NewCollectionName)> ShowSelectCollectionAsync(
        string documentName,
        IList<(int Id, string Name, int DocCount)> collections) => RunExclusiveAsync(async () =>
    {
        var owner = GetMainWindow();
        if (owner == null) return (-1, null);

        var dialog = new SelectCollectionDialog(documentName, collections, _loc);
        await dialog.ShowDialog(owner);
        return (dialog.Result, dialog.NewCollectionName);
    });

    public Task<bool> ShowBulkEditPreviewAsync(int affectedCount, IReadOnlyList<(string FieldLabel, string NewValue)> changes)
        => RunExclusiveAsync(async () =>
    {
        var owner = GetMainWindow();
        if (owner == null) return false;

        var dialog = new BulkEditPreviewDialog(affectedCount, changes, _loc);
        await dialog.ShowDialog(owner);
        return dialog.Result == true;
    });

    public Task<bool> ShowAffectedItemsPreviewAsync(string title, int totalCount, IReadOnlyList<string> itemNames, string reversibilityNote)
        => RunExclusiveAsync(async () =>
    {
        var owner = GetMainWindow();
        if (owner == null) return false;

        var dialog = new AffectedItemsPreviewDialog(title, totalCount, itemNames, reversibilityNote, _loc);
        await dialog.ShowDialog(owner);
        return dialog.Result == true;
    });

    public Task<bool> ShowAffectedItemsPreviewAsync(int totalCount, IReadOnlyList<string> itemNames, PreviewTextSource title, PreviewTextSource reversibilityNote)
        => RunExclusiveAsync(async () =>
    {
        var owner = GetMainWindow();
        if (owner == null) return false;

        var dialog = new AffectedItemsPreviewDialog(string.Empty, totalCount, itemNames, string.Empty, _loc, title, reversibilityNote);
        await dialog.ShowDialog(owner);
        return dialog.Result == true;
    });

    public Task<int?> ShowDuplicateMergeReviewAsync(string groupName, string matchReason, IReadOnlyList<StudyDocument> candidates)
        => RunExclusiveAsync(async () =>
    {
        var owner = GetMainWindow();
        if (owner == null) return null;

        var dialog = new DuplicateMergeReviewDialog(groupName, matchReason, candidates, _loc);
        await dialog.ShowDialog(owner);
        return dialog.SelectedSurvivorId;
    });

    private static List<FilePickerFileType>? BuildFileFilter(string? filter)
    {
        if (string.IsNullOrEmpty(filter)) return null;

        var parts = filter.Split('|');
        var types = new List<FilePickerFileType>();
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            var patterns = parts[i + 1].Split(';')
                .Select(p => p.Trim())
                .ToList();
            types.Add(new FilePickerFileType(parts[i]) { Patterns = patterns });
        }
        return types.Count > 0 ? types : null;
    }

    private (Window Dialog, Button ConfirmButton, Button? CancelButton) CreateDialog(string title, string message, bool showCancel,
        string? okText = null, bool okIsDanger = false)
    {
        var resolvedOkText = okText ?? _loc["Action_Close"];
        var (buttonPanel, confirmButton, cancelButton) = CreateButtonPanel(showCancel, resolvedOkText, okIsDanger);
        var panel = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(24),
            Children =
            {
                new TextBlock
                {
                    Text = message,
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    MaxWidth = 350
                },
                buttonPanel
            }
        };

        var dialog = new Window
        {
            Title = title,
            Content = panel,
            Width = 400,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };

        return (dialog, confirmButton, cancelButton);
    }

    private (StackPanel Panel, Button ConfirmButton, Button? CancelButton) CreateButtonPanel(bool showCancel = true,
        string? okText = null, bool okIsDanger = false)
    {
        var resolvedOkText = okText ?? _loc["Action_Close"];
        var panel = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0)
        };

        var confirmButton = new Button
        {
            Content = resolvedOkText,
            MinWidth = 80,
            HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
            IsDefault = !okIsDanger
        };
        confirmButton.Classes.Add(okIsDanger ? "danger" : "primary");
        panel.Children.Add(confirmButton);

        Button? cancelButton = null;
        if (showCancel)
        {
            cancelButton = new Button
            {
                Content = _loc["Action_Cancel"],
                MinWidth = 80,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                IsCancel = true
            };
            cancelButton.Classes.Add("secondary");
            panel.Children.Add(cancelButton);
        }

        return (panel, confirmButton, cancelButton);
    }
}
