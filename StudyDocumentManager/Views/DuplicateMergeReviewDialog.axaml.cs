using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Services;

namespace StudyDocumentManager.Views;

public sealed class DuplicateReviewItemViewModel : INotifyPropertyChanged
{
    private bool _isSelectedSurvivor;
    private readonly ILocalizationService _loc;

    public DuplicateReviewItemViewModel(StudyDocument document, bool isDefaultSurvivor, ILocalizationService loc)
    {
        Document = document;
        _isSelectedSurvivor = isDefaultSurvivor;
        _loc = loc;
        RadioLabel = string.Format(_loc["DuplicateReview_RadioLabel"], document.Id, document.Name);
        AutomationIdRadio = $"DuplicateReview_Radio_{document.Id}";
        var notSet = _loc["DuplicateReview_NotSet"];
        FilePathDisplay = string.IsNullOrWhiteSpace(document.FilePath) ? notSet : document.FilePath;

        var sizeStr = document.FileSize.HasValue
            ? string.Format(_loc["DuplicateReview_FileSize"], document.FileSize.Value.ToString("F1"))
            : notSet;

        string dateStr;
        try
        {
            if (!string.IsNullOrWhiteSpace(document.FilePath) && System.IO.File.Exists(document.FilePath))
            {
                var writeTime = System.IO.File.GetLastWriteTime(document.FilePath);
                dateStr = string.Format(_loc["DuplicateReview_ModifiedOn"], writeTime.ToString("yyyy-MM-dd HH:mm"));
            }
            else
            {
                dateStr = string.Format(_loc["DuplicateReview_CreatedOn"], document.CreatedAt.ToString("yyyy-MM-dd HH:mm"));
            }
        }
        catch
        {
            dateStr = string.Format(_loc["DuplicateReview_CreatedOn"], document.CreatedAt.ToString("yyyy-MM-dd HH:mm"));
        }
        SizeAndDateDisplay = string.Format(_loc["DuplicateReview_SizeAndDate"], sizeStr, dateStr);

        var subject = string.IsNullOrWhiteSpace(document.Subject) ? notSet : document.Subject;
        var type = string.IsNullOrWhiteSpace(document.Type) ? notSet : document.Type;
        CategoryAndTypeDisplay = $"{subject} / {type}";

        TagsDisplay = string.IsNullOrWhiteSpace(document.Tags)
            ? _loc["DuplicateReview_NoTags"]
            : document.Tags;

        StatusDisplay = ResolveStatus(document.Status);
    }

    private string ResolveStatus(string? status)
    {
        var key = status switch
        {
            DocumentStatus.Unread => "DS_Kind_Unread",
            DocumentStatus.InProgress => "DS_Kind_InProgress",
            DocumentStatus.Read => "DS_Kind_Read",
            DocumentStatus.NeedsAction => "DS_Kind_NeedsAction",
            DocumentStatus.Completed => "DS_Kind_Completed",
            DocumentStatus.Archived => "DS_Kind_Archived",
            _ => null
        };

        if (key != null)
            return _loc[key];
        return string.IsNullOrWhiteSpace(status) ? _loc["DS_Kind_Unread"] : status;
    }

    public StudyDocument Document { get; }
    public string RadioLabel { get; }
    public string AutomationIdRadio { get; }
    public string FilePathDisplay { get; }
    public string SizeAndDateDisplay { get; }
    public string CategoryAndTypeDisplay { get; }
    public string TagsDisplay { get; }
    public string StatusDisplay { get; }

    public bool IsSelectedSurvivor
    {
        get => _isSelectedSurvivor;
        set
        {
            if (_isSelectedSurvivor != value)
            {
                _isSelectedSurvivor = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelectedSurvivor)));
            }
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public partial class DuplicateMergeReviewDialog : Window
{
    // New key describing the real merge undo contract; falls back to DuplicateReview_Reversibility until it ships in all resx files.
    internal const string ReversibilityKey = "DuplicateReview_ReversibilityMergeOnly";

    public int? SelectedSurvivorId { get; private set; }

    private readonly IReadOnlyList<DuplicateReviewItemViewModel> _viewModels = [];
    private readonly ILocalizationService _loc;

    public DuplicateMergeReviewDialog()
    {
        InitializeComponent();
        _loc = ResolveLocalization(null);
    }

    public DuplicateMergeReviewDialog(
        string groupName,
        string matchReason,
        IReadOnlyList<StudyDocument> candidates,
        ILocalizationService? loc = null)
    {
        InitializeComponent();
        _loc = ResolveLocalization(loc);

        var items = new List<DuplicateReviewItemViewModel>();
        for (int i = 0; i < candidates.Count; i++)
        {
            items.Add(new DuplicateReviewItemViewModel(candidates[i], isDefaultSurvivor: i == 0, _loc));
        }
        _viewModels = items;

        var titleBlock = this.FindControl<TextBlock>("TitleText");
        if (titleBlock != null)
        {
            titleBlock.Text = $"{_loc["DuplicateDetection_Title"]} - {groupName}";
        }

        var reasonBlock = this.FindControl<TextBlock>("MatchReasonText");
        if (reasonBlock != null)
        {
            reasonBlock.Text = string.Format(_loc["DuplicateReview_MatchReason"], matchReason);
        }

        var instructionBlock = this.FindControl<TextBlock>("InstructionText");
        if (instructionBlock != null)
        {
            instructionBlock.Text = _loc["DuplicateReview_Instruction"];
        }

        var reversibilityBlock = this.FindControl<TextBlock>("ReversibilityNote");
        if (reversibilityBlock != null)
        {
            var note = _loc[ReversibilityKey];
            // Fallback keeps the previous text until the new key ships in all four resource files.
            reversibilityBlock.Text = note == $"[{ReversibilityKey}]" ? _loc["DuplicateReview_Reversibility"] : note;
        }

        var mergeBtn = this.FindControl<Button>("MergeButton");
        if (mergeBtn != null)
        {
            mergeBtn.Content = _loc["Duplicate_Merge"];
            mergeBtn.Click += (_, _) =>
            {
                var selected = _viewModels.FirstOrDefault(vm => vm.IsSelectedSurvivor) ?? _viewModels.FirstOrDefault();
                SelectedSurvivorId = selected?.Document.Id;
                Close();
            };
        }

        var cancelBtn = this.FindControl<Button>("CancelButton");
        if (cancelBtn != null)
        {
            cancelBtn.Content = _loc["Action_Cancel"];
            cancelBtn.Click += (_, _) =>
            {
                SelectedSurvivorId = null;
                Close();
            };
        }

        var itemsControl = this.FindControl<ItemsControl>("CandidatesList");
        if (itemsControl != null)
        {
            itemsControl.ItemsSource = _viewModels;
        }

        Opened += (_, _) => cancelBtn?.Focus();
    }

    private static ILocalizationService ResolveLocalization(ILocalizationService? loc)
    {
        if (loc != null)
            return loc;
        if (Application.Current?.Resources.TryGetResource("Loc", null, out var resource) == true
            && resource is ILocalizationService resolved)
            return resolved;
        return new LocalizationService();
    }
}
