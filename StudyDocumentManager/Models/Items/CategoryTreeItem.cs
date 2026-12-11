using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace StudyDocumentManager.Models.Items;

/// <summary>
/// カテゴリツリーの各ノードを表すUIモデル
/// Presentation層専用 — Avalonia UIバインディング用
/// </summary>
public class CategoryTreeItem
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
    public string IconKey { get; set; } = "IconCategory";
    public string FilterType { get; set; } = "";
    public string FilterValue { get; set; } = "";
    public bool IsIndented { get; set; }
    public bool IsHeader { get; set; }

    public string DisplayText => IsHeader ? Name : $"{Name} ({Count})";
    public Thickness IndentMargin => IsIndented ? new Thickness(16, 0, 0, 0) : new Thickness(0);

    /// <summary>
    /// ツリーノードに対応するアイコンを返す
    /// "type"フィルター → Assets内のPNG（DocumentTypeIconConverter経由）
    /// その他 → リソース辞書のDrawingImage
    /// </summary>
    public IImage? ResolvedIconSource
    {
        get
        {
            if (FilterType == "type")
            {
                return Converters.DocumentTypeIconConverter.Instance
                    .Convert(IconKey, typeof(IImage), null,
                             System.Globalization.CultureInfo.InvariantCulture)
                    as IImage;
            }

            var app = Application.Current;
            if (app == null) return null;

            // Icons live in AppTheme.axaml included via Application.Styles; TryFindResource walks both.
            return app.TryFindResource(IconKey, out var resource) && resource is IImage image
                ? image
                : null;
        }
    }

    public IImage? IconSource => ResolvedIconSource;
}
