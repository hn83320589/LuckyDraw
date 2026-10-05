using LuckyDraw.Core.Models;

namespace LuckyDraw.Core.Services;

/// <summary>
/// 抽獎流程的協調者,也是操作面板與展示畫面「唯一的真相來源」。
/// </summary>
/// <remarks>
/// <para>
/// 操作面板呼叫這裡的方法,這裡改變狀態後發出事件;操作面板與展示畫面都只是這些事件的訂閱者。
/// 因此兩邊的畫面天生一致,不存在也不需要「把資料從操作面板同步到展示畫面」的程式碼。
/// 單螢幕懸浮模式與雙螢幕模式共用同一個實例,行為不可能分岔。
/// </para>
/// <para>
/// 本類別不回傳任何視覺資訊(顏色、座標、動畫曲線),只回傳「發生了什麼事」與「牽涉到哪些人」。
/// </para>
/// </remarks>
public sealed class DrawFlowService
{
    private readonly DrawService _drawService;
    private readonly PrizeService _prizeService;
    private readonly IExcelService _excelService;
    private readonly IPrintService _printService;
    private readonly AppPaths _paths;

    public DrawFlowService(
        DrawService drawService,
        PrizeService prizeService,
        IExcelService excelService,
        IPrintService printService,
        AppPaths paths)
    {
        _drawService = drawService;
        _prizeService = prizeService;
        _excelService = excelService;
        _printService = printService;
        _paths = paths;

        // 獎項清單的異動(現場新增獎項)一律轉成進度事件往外送
        _prizeService.PrizesChanged += (_, _) => RaisePrizeProgressChanged();
    }

    /// <summary>獎項清單異動,或某個獎項抽完導致進度推進。</summary>
    public event EventHandler<PrizeProgressEventArgs>? PrizeProgressChanged;

    /// <summary>抽出一批待確定候選人。</summary>
    public event EventHandler<CandidatesDrawnEventArgs>? CandidatesDrawn;

    /// <summary>缺席重抽完成。</summary>
    public event EventHandler<CandidatesReplacedEventArgs>? CandidatesReplaced;

    /// <summary>中獎名單確認完成。</summary>
    public event EventHandler<WinnersConfirmedEventArgs>? WinnersConfirmed;

    /// <summary>
    /// 回到準備畫面。用於中場表演等空檔,把畫面從「上一個獎項的中獎結果」清乾淨。
    /// 這是純粹的呈現訊號,不改變任何抽獎狀態。
    /// </summary>
    public event EventHandler<PrizeProgressEventArgs>? PresentationReset;

    /// <summary>已確認、但檔案還沒寫完的結果。</summary>
    private sealed record ConfirmedResult(Prize Prize, IReadOnlyList<Participant> Winners);

    private ConfirmedResult? _pendingPersist;

    /// <summary>進行中的抽獎場次,待命時為 <c>null</c>。</summary>
    public DrawSession? CurrentSession { get; private set; }

    /// <summary>有確認結果還沒寫進檔案。</summary>
    public bool HasPendingPersist => _pendingPersist is not null;

    /// <summary>所有檔案的存放位置,讓操作面板可以顯示給現場人員看。</summary>
    public string DataDirectory => _paths.RootDirectory;

    public IReadOnlyList<Prize> Prizes => _prizeService.Prizes;

    public IReadOnlyList<Participant> Participants => _drawService.Participants;

    /// <summary>接下來要抽(或正在抽)的獎項。</summary>
    public Prize? CurrentPrize => _prizeService.Prizes.FirstOrDefault(p => !p.IsCompleted);

    /// <summary>目前獎項抽完之後的那一個。</summary>
    public Prize? NextPrize => _prizeService.Prizes.Where(p => !p.IsCompleted).Skip(1).FirstOrDefault();

    /// <summary>待確定名單。待命時為空。</summary>
    public IReadOnlyList<Participant> PendingWinners =>
        CurrentSession is null ? [] : CurrentSession.PendingWinners;

    // ---------- 流程狀態:快捷鍵與按鈕的啟用條件都問這裡 ----------

    /// <summary>待命,尚未抽獎。對應 F2。</summary>
    public bool CanStartDraw => CurrentSession is null && CurrentPrize is not null;

    /// <summary>待確定名單存在。對應 F3 與 F4 的前置條件。</summary>
    public bool HasPendingSession => CurrentSession is not null;

    /// <summary>抽獎進行中不允許新增獎項,否則 Order 重排會讓「目前獎項」跳掉。</summary>
    public bool CanAddPrize => CurrentSession is null;

    /// <summary>抽獎進行中不能回到準備畫面,否則待確定名單會從展示畫面上消失,但 session 還在。</summary>
    public bool CanResetPresentation => CurrentSession is null;

    // ---------- 流程動作 ----------

    /// <summary>從卡池抽出 <see cref="CurrentPrize"/> 所需人數。此時尚未寫入任何狀態。</summary>
    public void StartDraw()
    {
        if (CurrentSession is not null)
        {
            throw new InvalidOperationException("已經有進行中的抽獎場次,請先確認或重抽。");
        }

        var prize = CurrentPrize
            ?? throw new InvalidOperationException("所有獎項都已抽完,沒有可以開始的抽獎。");

        CurrentSession = _drawService.DrawCandidates(prize);

        CandidatesDrawn?.Invoke(this, new CandidatesDrawnEventArgs(prize, [.. CurrentSession.PendingWinners]));
    }

    /// <summary>標記缺席者(立即寫入 Cancelled)並從卡池補抽等量人數。</summary>
    public void MarkAbsent(IEnumerable<Participant> absentees)
    {
        ArgumentNullException.ThrowIfNull(absentees);

        var session = CurrentSession
            ?? throw new InvalidOperationException("目前沒有待確定名單,無法標記缺席。");

        var cancelled = absentees.Distinct().ToList();
        var before = session.PendingWinners.ToList();

        _drawService.MarkAbsent(session, cancelled);

        var after = session.PendingWinners.ToList();
        var newcomers = after.Except(before).ToList();

        CandidatesReplaced?.Invoke(this, new CandidatesReplacedEventArgs(session.Prize, after, cancelled)
        {
            Newcomers = newcomers,
        });
    }

    /// <summary>
    /// 確認中獎名單並把結果寫進檔案。等同於連續呼叫
    /// <see cref="ConfirmWinners"/> 與 <see cref="PersistConfirmedResult"/>。
    /// </summary>
    /// <returns>檔案與列印階段的警告。</returns>
    public IReadOnlyList<string> Confirm()
    {
        ConfirmWinners();
        return PersistConfirmedResult();
    }

    /// <summary>
    /// 確認中獎名單:把待確定名單寫入 Won、推進獎項進度,並立刻通知畫面。
    /// </summary>
    /// <remarks>
    /// 這裡刻意不碰任何檔案。展示畫面要在按下確認的當下就把中獎者轉成金色,
    /// 不能等匯出 Excel、產生 PDF、送印跑完才變色 —— 那會讓現場覺得整個流程卡住。
    /// 檔案寫入請接著呼叫 <see cref="PersistConfirmedResult"/>(可以丟到背景執行緒)。
    /// </remarks>
    public void ConfirmWinners()
    {
        var session = CurrentSession
            ?? throw new InvalidOperationException("目前沒有待確定名單,無法確認。");

        var prize = session.Prize;
        var winners = session.PendingWinners.ToList();

        // 這一步失敗就整個中止,狀態不會被改動
        _drawService.ConfirmWinners(session);

        CurrentSession = null;
        _pendingPersist = new ConfirmedResult(prize, winners);

        // MarkCompleted 只改記憶體、不寫檔,而且會觸發 PrizeProgressChanged。
        // 它必須跟事件一起留在呼叫端的執行緒上(通常是 UI 執行緒),不能丟到背景。
        _prizeService.MarkCompleted(prize);

        WinnersConfirmed?.Invoke(this, new WinnersConfirmedEventArgs(prize, winners));
        RaisePrizeProgressChanged();
    }

    /// <summary>
    /// 把上一次 <see cref="ConfirmWinners"/> 的結果寫進檔案:
    /// 中獎名單 Excel → 列印 → 人員狀態 → 獎項清單。
    /// </summary>
    /// <remarks>
    /// 這個方法只做檔案 IO 與列印,<b>不會觸發任何事件</b>,因此可以安全地在背景執行緒呼叫。
    /// 任何一步失敗都不會中斷其他步驟,而是收集成警告一併回傳。
    /// </remarks>
    /// <returns>需要讓現場知道的警告訊息。一切正常時為空清單。</returns>
    public IReadOnlyList<string> PersistConfirmedResult()
    {
        var (prize, winners) = _pendingPersist
            ?? throw new InvalidOperationException("沒有待寫檔的確認結果,請先呼叫 ConfirmWinners。");

        _pendingPersist = null;
        var warnings = new List<string>();

        try
        {
            _excelService.ExportWinnerList(_paths.WinnerListFileFor(prize), prize, winners);
        }
        catch (Exception ex)
        {
            warnings.Add($"中獎名單匯出失敗:{ex.Message}");
        }

        // 一律呼叫,由 PrintService 自己決定要不要印。
        // 這裡刻意沒有 if (IsPrintEnabled) —— 開關狀態不是呼叫端該關心的事,
        // 而且 TryPrintIfEnabled 保證不會拋例外。
        warnings.AddRange(_printService.TryPrintIfEnabled(prize, winners));

        // 人員狀態必須落地,否則程式中途重開,已中獎與已作廢的人會全部回到卡池,
        // 而獎項清單卻記得那個獎抽完了 —— 下一輪就會抽到同一個人。
        try
        {
            _excelService.SaveParticipants(_paths.ParticipantsFile, _drawService.Participants);
        }
        catch (Exception ex)
        {
            warnings.Add($"人員名單狀態回寫失敗:{ex.Message}");
        }

        try
        {
            _excelService.SavePrizeList(_paths.PrizesFile, _prizeService.Prizes);
        }
        catch (Exception ex)
        {
            warnings.Add($"獎項清單回寫失敗:{ex.Message}");
        }

        return warnings;
    }

    /// <summary>
    /// 回到準備畫面:清掉上一個獎項留在展示畫面上的中獎結果,恢復待命時的呈現。
    /// 中場表演結束後回到抽獎時使用。
    /// </summary>
    /// <remarks>
    /// 刻意不改動任何抽獎狀態(獎項進度、人員狀態、卡池都原封不動),
    /// 它只是告訴兩個畫面「回到待命的樣子」。
    /// </remarks>
    public void ResetPresentation()
    {
        if (!CanResetPresentation)
        {
            throw new InvalidOperationException("抽獎進行中,請先確認或重抽,才能回到準備畫面。");
        }

        PresentationReset?.Invoke(this, new PrizeProgressEventArgs(CurrentPrize, NextPrize, Prizes));
    }

    /// <summary>選取的獎項能不能往前移。抽獎進行中一律不可,避免 CurrentPrize 跳掉。</summary>
    public bool CanMovePrizeUp(Prize? prize) => CanAddPrize && _prizeService.CanMoveUp(prize);

    /// <summary>選取的獎項能不能往後移。</summary>
    public bool CanMovePrizeDown(Prize? prize) => CanAddPrize && _prizeService.CanMoveDown(prize);

    /// <summary>把未完成的獎項往前移一格。只改記憶體,絕不寫檔(跟新增獎項同一條規則)。</summary>
    public void MovePrizeUp(Prize prize)
    {
        EnsureCanEditPrizes("調整獎項順序");
        _prizeService.MoveUp(prize);
    }

    /// <summary>把未完成的獎項往後移一格。</summary>
    public void MovePrizeDown(Prize prize)
    {
        EnsureCanEditPrizes("調整獎項順序");
        _prizeService.MoveDown(prize);
    }

    /// <summary>選取的未完成獎項能不能編輯 / 刪除。抽獎進行中一律不可。</summary>
    public bool CanModifyPrize(Prize? prize) =>
        CanAddPrize && prize is { IsCompleted: false } && _prizeService.Prizes.Contains(prize);

    /// <summary>編輯未完成獎項的名稱、數量、是否加碼。只改記憶體,絕不寫檔。</summary>
    public void EditPrize(Prize prize, string name, int quantity, bool isBonusRound)
    {
        EnsureCanEditPrizes("編輯獎項");
        _prizeService.EditPrize(prize, name, quantity, isBonusRound);
    }

    /// <summary>刪除未完成的獎項。只改記憶體,絕不寫檔。</summary>
    public void RemovePrize(Prize prize)
    {
        EnsureCanEditPrizes("刪除獎項");
        _prizeService.RemovePrize(prize);
    }

    private void EnsureCanEditPrizes(string action)
    {
        if (!CanAddPrize)
        {
            throw new InvalidOperationException($"抽獎進行中不能{action},請先完成目前這一輪。");
        }
    }

    /// <summary>新增獎項。只改記憶體,絕不寫檔。</summary>
    public Prize AddPrize(string name, int quantity, bool isBonusRound)
    {
        if (!CanAddPrize)
        {
            throw new InvalidOperationException("抽獎進行中不能新增獎項,請先完成目前這一輪。");
        }

        return _prizeService.AddPrize(new Prize
        {
            Name = name,
            Quantity = quantity,
            IsBonusRound = isBonusRound,
        });
    }

    /// <summary>使用者主動觸發的「更新獎項檔案」。</summary>
    public void SavePrizeList() => _excelService.SavePrizeList(_paths.PrizesFile, _prizeService.Prizes);

    /// <summary>
    /// 使用者主動觸發的「更新人員名單」。確認獎項時已經會自動回寫一次,
    /// 這個方法是給「確認當下寫檔失敗、排除障礙後想補救」的情境用的。
    /// </summary>
    public void SaveParticipants() =>
        _excelService.SaveParticipants(_paths.ParticipantsFile, _drawService.Participants);

    /// <summary>讓剛訂閱的畫面立刻拿到目前進度,不必等下一次異動。</summary>
    public void PublishCurrentState() => RaisePrizeProgressChanged();

    private void RaisePrizeProgressChanged() =>
        PrizeProgressChanged?.Invoke(this, new PrizeProgressEventArgs(CurrentPrize, NextPrize, Prizes));
}
