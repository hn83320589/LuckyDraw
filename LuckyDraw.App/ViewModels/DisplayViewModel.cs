using LuckyDraw.App.Infrastructure;
using LuckyDraw.Core.Models;
using LuckyDraw.Core.Services;

namespace LuckyDraw.App.ViewModels;

/// <summary>展示畫面目前處於哪一個階段,動畫層依此切換不同的呈現。</summary>
public enum DisplayStage
{
    Idle,
    Drawn,
    Replaced,
    Confirmed,
}

/// <summary>
/// 要呈現的人與對應的動畫秒數。秒數來自 <see cref="IAnimationTimingService"/>,
/// View 層拿到之後自行決定怎麼排列、怎麼飛。
/// </summary>
public sealed class PresentationEventArgs(IReadOnlyList<Participant> participants, AnimationTiming timing) : EventArgs
{
    public IReadOnlyList<Participant> Participants { get; } = participants;

    public AnimationTiming Timing { get; } = timing;
}

/// <summary>
/// 缺席重抽的呈現資料。除了補抽後的完整名單,還帶著「誰被作廢」「誰遞補進來」,
/// 動畫層才能只抽換那幾張卡片,而不是整批重播聚合動畫。
/// </summary>
public sealed class CandidatesReplacedPresentationEventArgs(
    IReadOnlyList<Participant> candidates,
    IReadOnlyList<Participant> cancelled,
    IReadOnlyList<Participant> newcomers,
    AnimationTiming timing) : EventArgs
{
    public IReadOnlyList<Participant> Candidates { get; } = candidates;

    public IReadOnlyList<Participant> Cancelled { get; } = cancelled;

    public IReadOnlyList<Participant> Newcomers { get; } = newcomers;

    public AnimationTiming Timing { get; } = timing;
}

/// <summary>
/// 展示畫面的狀態。它只訂閱 <see cref="DrawFlowService"/> 的事件,
/// 完全不認識 ControlPanelViewModel,也沒有任何「從操作面板同步過來」的程式碼。
/// </summary>
/// <remarks>
/// 單螢幕懸浮模式與雙螢幕模式共用同一個實例,因此兩種模式的展示內容不可能分岔。
/// 姓名清單本身不存在這裡 —— 它直接隨事件送給動畫層,避免又多出一份狀態。
/// </remarks>
public sealed class DisplayViewModel : ObservableObject
{
    private readonly IAnimationTimingService _timingService;

    private DisplayStage _stage = DisplayStage.Idle;
    private string _headline = "準備開始";
    private string _currentPrizeName = string.Empty;
    private string _nextPrizeName = string.Empty;

    public DisplayViewModel(DrawFlowService flow, IAnimationTimingService timingService, string title = "")
    {
        ArgumentNullException.ThrowIfNull(flow);
        _timingService = timingService ?? throw new ArgumentNullException(nameof(timingService));

        Title = title ?? string.Empty;
        AllParticipants = flow.Participants;

        flow.PrizeProgressChanged += OnPrizeProgressChanged;
        flow.CandidatesDrawn += OnCandidatesDrawn;
        flow.CandidatesReplaced += OnCandidatesReplaced;
        flow.WinnersConfirmed += OnWinnersConfirmed;
        flow.PresentationReset += OnPresentationReset;
    }

    /// <summary>展示畫面最上方的活動標題,由 <c>Data\設定.ini</c> 提供。空字串代表不顯示。</summary>
    public string Title { get; }

    /// <summary>有標題才顯示那塊金邊文字,避免空標題留下一段空白。</summary>
    public bool HasTitle => !string.IsNullOrWhiteSpace(Title);

    /// <summary>背景飄流層要用的完整名單。</summary>
    public IReadOnlyList<Participant> AllParticipants { get; }

    /// <summary>待確定名單抽出時,通知動畫層播放聚合動畫。</summary>
    public event EventHandler<PresentationEventArgs>? CandidatesPresented;

    /// <summary>缺席重抽時,通知動畫層只抽換被作廢的那幾張卡片。</summary>
    public event EventHandler<CandidatesReplacedPresentationEventArgs>? CandidatesReplaced;

    /// <summary>中獎名單確認時,通知動畫層切換為金色並加上呼吸感。</summary>
    public event EventHandler<PresentationEventArgs>? WinnersPresented;

    /// <summary>回到準備畫面時,通知動畫層清空中央、把姓名流恢復成全亮。</summary>
    public event EventHandler? PresentationCleared;

    public DisplayStage Stage
    {
        get => _stage;
        private set => SetProperty(ref _stage, value);
    }

    public string Headline
    {
        get => _headline;
        private set => SetProperty(ref _headline, value);
    }

    public string CurrentPrizeName
    {
        get => _currentPrizeName;
        private set => SetProperty(ref _currentPrizeName, value);
    }

    public string NextPrizeName
    {
        get => _nextPrizeName;
        private set => SetProperty(ref _nextPrizeName, value);
    }

    private void OnPrizeProgressChanged(object? sender, PrizeProgressEventArgs e)
    {
        CurrentPrizeName = e.CurrentPrize?.Name ?? "全部抽完";
        NextPrizeName = e.NextPrize?.Name ?? "無";

        if (Stage is DisplayStage.Idle)
        {
            Headline = e.CurrentPrize is null ? "感謝參與" : $"即將抽出 {e.CurrentPrize.Name}";
        }
    }

    private void OnCandidatesDrawn(object? sender, CandidatesDrawnEventArgs e)
    {
        Stage = DisplayStage.Drawn;
        Headline = $"{e.Prize.Name} 得獎名單";
        Present(CandidatesPresented, e.Candidates);
    }

    private void OnCandidatesReplaced(object? sender, CandidatesReplacedEventArgs e)
    {
        Stage = DisplayStage.Replaced;
        Headline = $"{e.Prize.Name} 重抽後名單";

        if (CandidatesReplaced is null || e.Candidates.Count == 0)
        {
            return;
        }

        // 秒數依「遞補人數」而不是總人數計算 —— 重抽只換掉幾張卡片,不該套用整批聚合的節奏
        var timing = _timingService.GetTiming(Math.Max(1, e.Newcomers.Count));

        CandidatesReplaced(this, new CandidatesReplacedPresentationEventArgs(
            e.Candidates, e.Cancelled, e.Newcomers, timing));
    }

    private void OnWinnersConfirmed(object? sender, WinnersConfirmedEventArgs e)
    {
        Stage = DisplayStage.Confirmed;
        Headline = $"恭喜 {e.Prize.Name} 中獎者";
        Present(WinnersPresented, e.Winners);
    }

    /// <summary>
    /// 中場表演等空檔按下「回到準備畫面」。清掉上一個獎項的中獎結果,
    /// 讓姓名流恢復成主角,不必一直卡著舊畫面。
    /// </summary>
    private void OnPresentationReset(object? sender, PrizeProgressEventArgs e)
    {
        Stage = DisplayStage.Idle;
        CurrentPrizeName = e.CurrentPrize?.Name ?? "全部抽完";
        NextPrizeName = e.NextPrize?.Name ?? "無";
        Headline = e.CurrentPrize is null ? "感謝參與" : $"即將抽出 {e.CurrentPrize.Name}";

        PresentationCleared?.Invoke(this, EventArgs.Empty);
    }

    private void Present(EventHandler<PresentationEventArgs>? handler, IReadOnlyList<Participant> participants)
    {
        if (handler is null || participants.Count == 0)
        {
            return;
        }

        handler(this, new PresentationEventArgs(participants, _timingService.GetTiming(participants.Count)));
    }
}
