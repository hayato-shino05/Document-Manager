using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Services;

namespace StudyDocumentManager.Models.Items;

/// <summary>
/// Presentation model for collection chips in SelectCollectionDialog
/// </summary>
public record CollectionChipItem(int Id, string Name, int DocCount)
{
    public string Label => DocCount > 0 ? $"{Name}  ({DocCount})" : Name;
}

public class SelectCollectionDialogState
{
    /// <summary>選択結果が「新規作成」であることを示す負の id。</summary>
    public const int CreateNewId = -2;

    private readonly Dictionary<int, string> _namesById;
    private readonly ILocalizationService _loc;

    public SelectCollectionDialogState(IList<(int Id, string Name, int DocCount)> collections, ILocalizationService loc)
    {
        _namesById = collections.ToDictionary(item => item.Id, item => item.Name);
        _loc = loc;
        SelectedLabel = _loc["SelectCollection_None"];
    }

    public int SelectedId { get; private set; } = -1;
    public string SelectedLabel { get; private set; }
    public bool CanConfirm { get; private set; }
    /// <summary>新規作成モードで入力されたコレクション名。</summary>
    public string NewCollectionName { get; private set; } = string.Empty;
    /// <summary>新規作成名の検証エラー。null なら検証OK。</summary>
    public string? NewNameError { get; private set; }

    public void Select(int collectionId)
    {
        SelectedId = collectionId;
        SelectedLabel = collectionId == CreateNewId
            ? _loc["SelectCollection_CreateNewSelected"]
            : _namesById.TryGetValue(collectionId, out var name)
                ? string.Format(_loc["SelectCollection_Selected"], name)
                : _loc["SelectCollection_None"];
        CanConfirm = collectionId >= 0 || collectionId == CreateNewId;
    }

    /// <summary>新規作成モードの入力名を検証する。空ならエラー、重複ならエラー。</summary>
    public string? ValidateNewName(string rawName)
    {
        NewCollectionName = rawName.Trim();
        if (NewCollectionName.Length == 0)
        {
            NewNameError = _loc["SelectCollection_NameRequired"];
            CanConfirm = false;
            return NewNameError;
        }

        if (_namesById.Values.Any(n => string.Equals(n, NewCollectionName, StringComparison.OrdinalIgnoreCase)))
        {
            NewNameError = string.Format(_loc["Collection_AlreadyExists"], NewCollectionName);
            CanConfirm = false;
            return NewNameError;
        }

        NewNameError = null;
        CanConfirm = true;
        return null;
    }

    public static string BuildChipLabel(string name, int docCount)
        => docCount > 0 ? $"{name}  ({docCount})" : name;
}
