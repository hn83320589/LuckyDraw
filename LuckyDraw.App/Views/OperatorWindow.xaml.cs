using System.Windows;

namespace LuckyDraw.App.Views;

/// <summary>雙螢幕模式下,承載 ControlPanelView 的獨立操作視窗。</summary>
public partial class OperatorWindow : Window
{
    public OperatorWindow() => InitializeComponent();

    public void AttachControlPanel(UIElement controlPanel)
    {
        ArgumentNullException.ThrowIfNull(controlPanel);

        PanelHost.Content = controlPanel;
    }
}
