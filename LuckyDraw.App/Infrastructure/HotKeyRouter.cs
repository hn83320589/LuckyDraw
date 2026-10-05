using System.Windows.Input;
using LuckyDraw.App.ViewModels;

namespace LuckyDraw.App.Infrastructure;

/// <summary>
/// 把熱鍵導到操作面板的對應動作。
/// </summary>
/// <remarks>
/// 熱鍵不自己判斷流程狀態,而是走跟按鈕完全相同的 <see cref="ICommand.CanExecute"/>。
/// 因此「不符合狀態就無反應」是天生保證,不可能出現按鈕變灰但熱鍵仍能強制觸發的情況,
/// 也不需要在兩個地方各維護一份狀態判斷。
/// </remarks>
public sealed class HotKeyRouter(ControlPanelViewModel viewModel, Action togglePanel)
{
    public void Handle(AppHotKey hotKey)
    {
        switch (hotKey)
        {
            case AppHotKey.StartDraw:
                TryExecute(viewModel.StartDrawCommand);
                break;

            case AppHotKey.Confirm:
                TryExecute(viewModel.ConfirmCommand);
                break;

            case AppHotKey.Redraw:
                TryExecute(viewModel.RedrawCommand);
                break;

            case AppHotKey.TogglePanel:
                togglePanel();
                break;
        }
    }

    private static void TryExecute(ICommand command)
    {
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }
}
