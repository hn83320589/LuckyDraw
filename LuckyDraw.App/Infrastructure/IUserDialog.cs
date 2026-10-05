using System.Windows;

namespace LuckyDraw.App.Infrastructure;

/// <summary>
/// 對使用者顯示訊息的管道。抽成 interface 是為了讓 ControlPanelViewModel
/// 不直接呼叫 <see cref="MessageBox"/> —— 懸浮面板模式下宿主可能想改用畫面內的提示條,
/// 屆時只要換一個實作,ViewModel 完全不用動。
/// </summary>
public interface IUserDialog
{
    void ShowError(string title, string message);

    void ShowInformation(string title, string message);

    /// <summary>是非確認。使用者按「是」回傳 <c>true</c>,用於刪除這類手滑代價高的動作。</summary>
    bool Confirm(string title, string message);
}

/// <summary>
/// 以 MessageBox 實作。<see cref="Owner"/> 必須在視窗建立後設定,
/// 否則全螢幕的 DisplayWindow 會蓋住對話框,現場會以為程式當掉了。
/// </summary>
public sealed class MessageBoxUserDialog : IUserDialog
{
    public Window? Owner { get; set; }

    public void ShowError(string title, string message) => Show(title, message, MessageBoxImage.Error);

    public void ShowInformation(string title, string message) => Show(title, message, MessageBoxImage.Information);

    public bool Confirm(string title, string message)
    {
        var result = Owner is not null
            ? MessageBox.Show(Owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning)
            : MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning);

        return result == MessageBoxResult.Yes;
    }

    private void Show(string title, string message, MessageBoxImage icon)
    {
        if (Owner is not null)
        {
            MessageBox.Show(Owner, message, title, MessageBoxButton.OK, icon);
        }
        else
        {
            MessageBox.Show(message, title, MessageBoxButton.OK, icon);
        }
    }
}
