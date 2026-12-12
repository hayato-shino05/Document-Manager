namespace StudyDocumentManager.Core.Interfaces;

public enum ToastType { Success, Error, Warning, Info }

public interface IToastService
{
    void Show(string message, ToastType type = ToastType.Info, int durationMs = 5000);

    /// <summary>
    /// アクション付きトースト。アクションを押すとコールバックを実行して閉じる。
    /// エラーのアクション付きトーストは自動では消えない。
    /// </summary>
    void Show(string message, ToastType type, int durationMs, string actionLabel, Action? onAction);
}
