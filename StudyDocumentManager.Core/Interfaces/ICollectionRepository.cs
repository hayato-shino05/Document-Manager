using System.Linq;
using StudyDocumentManager.Core.Entities;

namespace StudyDocumentManager.Core.Interfaces;

public interface ICollectionRepository
{
    List<(int Id, string Name, string? Description, DateTime CreatedAt, int ItemCount)> GetAll();
    int Create(string name, string? description = null);
    bool Update(int id, string name, string? description = null);
    bool Delete(int id);
    List<StudyDocument> GetDocuments(int collectionId);

    /// <summary>
    /// コレクション id ごとの active document 件数を 1 クエリで返す。
    /// 件数だけが必要な画面が GetDocuments(id) を繰り返す N+1 を避けるための
    /// 既定実装で、未実装のスタブは従来どおり GetAll の ItemCount から数えられる。
    /// 0 件のコレクションは実装側と同じく辞書に含めない。
    /// </summary>
    IReadOnlyDictionary<int, int> GetDocumentCounts()
        => GetAll()
            .Where(collection => collection.ItemCount > 0)
            .ToDictionary(collection => collection.Id, collection => collection.ItemCount);

    bool AddDocument(int collectionId, int documentId);
    bool RemoveDocument(int collectionId, int documentId);
}
