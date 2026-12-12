namespace StudyDocumentManager.Core.Services;

/// <summary>
/// テスト実行時にアプリウィンドウを表示する画面を選ぶ純粋ポリシー。
/// デスクトップスモークテストがユーザーのメイン画面を占有しないためのもの。
/// </summary>
public static class TestScreenPolicy
{
    /// <summary>
    /// wantedDevice（例: "DISPLAY1"）に後方一致する最初の画面のインデックスを返す。
    /// 候補が無い場合や wantedDevice が空の場合はリスト末尾（最後のサブモニター）にフォールバックする。
    /// 画面リストが空の場合は -1 を返す。
    /// </summary>
    public static int PickScreenIndex(IReadOnlyList<string?> screenNames, string? wantedDevice)
    {
        if (screenNames.Count == 0)
            return -1;

        if (!string.IsNullOrEmpty(wantedDevice))
        {
            for (var i = 0; i < screenNames.Count; i++)
            {
                if (screenNames[i]?.EndsWith(wantedDevice, StringComparison.OrdinalIgnoreCase) == true)
                    return i;
            }
        }

        return screenNames.Count - 1;
    }
}
