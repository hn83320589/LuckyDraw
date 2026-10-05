using System.Windows;
using System.Windows.Input;
using LuckyDraw.App.ViewModels;

namespace LuckyDraw.App.Views;

/// <summary>
/// 全螢幕展示視窗。雙螢幕模式下是純展示;單螢幕模式下額外承載懸浮的 ControlPanelView。
/// </summary>
/// <remarks>
/// 這裡只做「把 ViewModel 的事件轉成動畫層的呼叫」,不含任何流程判斷。
/// </remarks>
public partial class DisplayWindow : Window
{
    private bool _hasControlPanel;
    private DisplayViewModel? _viewModel;

    public DisplayWindow()
    {
        InitializeComponent();

        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => StartAmbientAnimations();
        Closed += (_, _) => StopAmbientAnimations();

        // 候選人定位後放煙火;CenterLayer 不認識煙火層,由這裡接線。
        CenterLayer.CandidatesSettled += OnCandidatesSettled;

        // 煙火放完,把姓名流淡回抽獎中的壓暗值
        Fireworks.Completed += () => BackgroundLayer.Fade(NameFlowDimmed);
    }

    /// <summary>
    /// 候選人全部飛到定位、開始放煙火的那一刻。缺席重抽只抽換卡片,不會再觸發。
    /// 展示畫面不認識音樂播放器,由 App 把這個時間點接到得獎音效。
    /// </summary>
    public event Action? CandidatesRevealed;

    /// <summary>抽獎進行中姓名流的壓暗透明度。放煙火時會先降到 0,放完淡回這裡。</summary>
    private const double NameFlowDimmed = 0.28;

    /// <summary>把操作面板掛成懸浮疊加層(只有單螢幕模式會呼叫)。</summary>
    public void AttachControlPanel(UIElement controlPanel)
    {
        ArgumentNullException.ThrowIfNull(controlPanel);

        OverlayPanelHost.Content = controlPanel;
        _hasControlPanel = true;
    }

    /// <summary>切換懸浮面板的顯示/隱藏。沒有掛面板時(雙螢幕模式)不做任何事。</summary>
    public void ToggleControlPanel()
    {
        if (!_hasControlPanel)
        {
            return;
        }

        OverlayHost.Visibility = OverlayHost.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;

        if (OverlayHost.Visibility == Visibility.Visible)
        {
            OverlayPanelHost.Focus();
        }
    }

    /// <summary>
    /// Esc 切換面板。刻意用視窗內按鍵而非全域熱鍵:
    /// 全域攔截 Esc 會讓整台機器上其他程式的 Esc 全部失效,代價太大。
    /// 焦點跑掉時仍有全域的 F1 可以救。
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _hasControlPanel)
        {
            ToggleControlPanel();
            e.Handled = true;
        }

        base.OnKeyDown(e);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.CandidatesPresented -= OnCandidatesPresented;
            _viewModel.CandidatesReplaced -= OnCandidatesReplaced;
            _viewModel.WinnersPresented -= OnWinnersPresented;
            _viewModel.PresentationCleared -= OnPresentationCleared;
        }

        _viewModel = e.NewValue as DisplayViewModel;

        if (_viewModel is null)
        {
            return;
        }

        _viewModel.CandidatesPresented += OnCandidatesPresented;
        _viewModel.CandidatesReplaced += OnCandidatesReplaced;
        _viewModel.WinnersPresented += OnWinnersPresented;
        _viewModel.PresentationCleared += OnPresentationCleared;

        BackgroundLayer.Initialize(_viewModel.AllParticipants);

        if (IsLoaded)
        {
            StartAmbientAnimations();
        }
    }

    private void OnCandidatesPresented(object? sender, PresentationEventArgs e)
    {
        // 新一輪抽獎,先收掉上一輪可能還在放的煙火
        Fireworks.Stop();

        // 背景壓暗,讓聚合到中央的姓名突出
        BackgroundLayer.SetDimmed(true);
        CenterLayer.ShowCandidates(e.Participants, e.Timing);
    }

    /// <summary>候選人全部定位:姓名流淡到 0,放一場煙火。放完由 Fireworks.Completed 淡回。</summary>
    private void OnCandidatesSettled()
    {
        BackgroundLayer.Fade(0, 0.4);
        Fireworks.Play();
        CandidatesRevealed?.Invoke();
    }

    /// <summary>缺席重抽:只抽換被作廢的那幾張卡片,其他人留在原位。</summary>
    private void OnCandidatesReplaced(object? sender, CandidatesReplacedPresentationEventArgs e) =>
        CenterLayer.ReplaceCandidates(e.Candidates, e.Cancelled, e.Newcomers, e.Timing);

    private void OnWinnersPresented(object? sender, PresentationEventArgs e)
    {
        // 若煙火還在放,收掉它並把姓名流帶回壓暗值(Stop 不會觸發 Completed)
        Fireworks.Stop();
        BackgroundLayer.Fade(NameFlowDimmed);
        CenterLayer.ShowWinners(e.Participants, e.Timing);
    }

    /// <summary>回到準備畫面:清掉中央的中獎結果,收掉煙火,姓名流恢復全亮。</summary>
    private void OnPresentationCleared(object? sender, EventArgs e)
    {
        Fireworks.Stop();
        CenterLayer.Clear();
        BackgroundLayer.SetDimmed(false);
    }

    private void StartAmbientAnimations()
    {
        BackgroundLayer.Start();
        Decoration.Start();
    }

    private void StopAmbientAnimations()
    {
        BackgroundLayer.Stop();
        Decoration.Stop();
    }
}
