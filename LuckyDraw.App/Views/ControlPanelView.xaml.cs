using System.Collections.Specialized;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using LuckyDraw.App.ViewModels;

namespace LuckyDraw.App.Views;

/// <summary>
/// 操作面板。不引用任何 Window 型別,才能在雙螢幕模式放進 OperatorWindow、
/// 單螢幕模式當成懸浮面板疊在 DisplayWindow 上。
/// </summary>
/// <remarks>
/// code-behind 只處理鍵盤導航這種純粹的呈現細節,不含任何業務邏輯 ——
/// 空白鍵一樣是走 ViewModel 的 ToggleAbsentCommand,不直接改資料。
/// </remarks>
public partial class ControlPanelView : UserControl
{
    private ControlPanelViewModel? _viewModel;

    public ControlPanelView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PendingWinners.CollectionChanged -= OnPendingWinnersChanged;
        }

        _viewModel = e.NewValue as ControlPanelViewModel;

        if (_viewModel is not null)
        {
            _viewModel.PendingWinners.CollectionChanged += OnPendingWinnersChanged;
        }
    }

    /// <summary>抽出名單後把焦點送進待確定名單,讓現場可以直接用方向鍵核對,不必先找滑鼠。</summary>
    private void OnPendingWinnersChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (PendingGrid.Items.Count == 0)
        {
            return;
        }

        // 等 DataGrid 把列產生出來之後才能對列設焦點
        Dispatcher.BeginInvoke(
            () =>
            {
                if (PendingGrid.Items.Count == 0)
                {
                    return;
                }

                PendingGrid.SelectedIndex = 0;

                if (PendingGrid.ItemContainerGenerator.ContainerFromIndex(0) is DataGridRow row)
                {
                    row.Focus();
                }
                else
                {
                    PendingGrid.Focus();
                }
            },
            DispatcherPriority.Background);
    }

    /// <summary>
    /// 空白鍵切換目前選取那一列的缺席標記。
    /// 用 PreviewKeyDown 是為了搶在儲存格裡的 CheckBox 之前處理,
    /// 否則焦點落在哪一欄會決定空白鍵有沒有效,行為會不一致。
    /// </summary>
    private void PendingGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space)
        {
            return;
        }

        if (_viewModel?.ToggleAbsentCommand.CanExecute(null) == true)
        {
            _viewModel.ToggleAbsentCommand.Execute(null);
        }

        e.Handled = true;
    }
}
