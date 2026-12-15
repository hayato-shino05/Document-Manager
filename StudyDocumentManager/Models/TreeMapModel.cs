using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Services;

namespace StudyDocumentManager.Models;

public partial class TreeMapModel : ModelBase
{
    private readonly INavigationService _navigationService;
    private readonly IDocumentRepository _documentRepository;
    private readonly IReportRepository _reportRepo;
    private readonly ILocalizationService? _loc;

    [ObservableProperty] private ObservableCollection<TreeMapItem> _items = new();
    [ObservableProperty] private string _selectedMode = "subject";
    [ObservableProperty] private int _totalDocuments;

    private static readonly string[] BlockColorKeys =
    {
        "TreeMapBlock1Brush", "TreeMapBlock2Brush", "TreeMapBlock3Brush", "TreeMapBlock4Brush", "TreeMapBlock5Brush",
        "TreeMapBlock6Brush", "TreeMapBlock7Brush", "TreeMapBlock8Brush", "TreeMapBlock9Brush", "TreeMapBlock10Brush",
        "TreeMapBlock11Brush", "TreeMapBlock12Brush", "TreeMapBlock13Brush", "TreeMapBlock14Brush", "TreeMapBlock15Brush"
    };

    public TreeMapModel(
        INavigationService navigationService,
        IDocumentRepository documentRepository,
        IReportRepository reportRepo,
        ILocalizationService? localizationService = null)
    {
        _navigationService = navigationService;
        _documentRepository = documentRepository;
        _reportRepo = reportRepo;
        _loc = localizationService;
        LoadData();
    }

    public bool IsAllMode => SelectedMode == "all";
    public bool IsSubjectMode => SelectedMode == "subject";
    public bool IsTypeMode => SelectedMode == "type";

    partial void OnSelectedModeChanged(string value)
    {
        OnPropertyChanged(nameof(IsAllMode));
        OnPropertyChanged(nameof(IsSubjectMode));
        OnPropertyChanged(nameof(IsTypeMode));
        LoadData();
    }

    [RelayCommand]
    private void LoadData()
    {
        var data = SelectedMode switch
        {
            "all" => _documentRepository.GetAll()
                .Select(document => (Label: document.Name, Count: 1))
                .ToList(),
            "type" => LocalizeLabels(_reportRepo.GetByType()),
            _ => LocalizeLabels(_reportRepo.GetBySubject())
        };

        TotalDocuments = data.Sum(item => item.Count);

        var list = new ObservableCollection<TreeMapItem>();
        var ordered = data.OrderByDescending(item => item.Count).ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            var item = ordered[i];
            var percentage = TotalDocuments > 0 ? (double)item.Count / TotalDocuments * 100 : 0;
            list.Add(new TreeMapItem
            {
                Label = item.Label,
                Count = item.Count,
                ColorKey = BlockColorKeys[i % BlockColorKeys.Length],
                Percentage = percentage,
                DisplayText = $"{item.Label}\n{item.Count} ({percentage:F1}%)"
            });
        }

        Items = list;
    }

    // リポジトリは COALESCE(subject, 'Unknown') を返すため、表示時だけローカライズする。
    private List<(string Label, int Count)> LocalizeLabels(List<(string Label, int Count)> data)
        => _loc == null
            ? data
            : data.Select(item => item.Label == "Unknown"
                ? (Label: _loc["Report_Unknown"], Count: item.Count)
                : item).ToList();

    [RelayCommand]
    private void ShowAll()
    {
        SelectedMode = "all";
    }

    [RelayCommand]
    private void ShowBySubject()
    {
        SelectedMode = "subject";
    }

    [RelayCommand]
    private void ShowByType()
    {
        SelectedMode = "type";
    }

    [RelayCommand]
    private void GoBack() => _navigationService.NavigateTo("dashboard");
}

public class TreeMapItem
{
    public string Label { get; set; } = string.Empty;
    public int Count { get; set; }
    public string ColorKey { get; set; } = "TreeMapBlock1Brush";
    public double Percentage { get; set; }
    public string DisplayText { get; set; } = string.Empty;

    // ブロックの面積でグループの占有率を表し、均一なカード一覧ではなく分布図として読めるようにする。
    // 大きい順に並ぶため面積比は見た目の順位と一致する。
    // shortcut: WrapPanel 内の一発比例配置で、二乗化パッキングはしない。30 グループ以下なら十分。
    public double BlockWidth => Math.Clamp(110 + (Percentage * 4.2), 110, 420);
    public double BlockHeight => Math.Clamp(70 + (Percentage * 2.2), 70, 220);
}
