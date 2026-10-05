using System.Collections.ObjectModel;
using System.Windows.Input;
using LuckyDraw.App.Infrastructure;
using LuckyDraw.Core.Models;
using LuckyDraw.Core.Services;

namespace LuckyDraw.App.ViewModels;

/// <summary>
/// 操作面板的狀態與動作。不認識任何 Window,也不直接呼叫 MessageBox,
/// 因此可以被放進獨立的 OperatorWindow,或當成懸浮面板疊在 DisplayWindow 上。
/// </summary>
/// <remarks>
/// 這裡不持有 DrawSession,也不自己維護獎項或待確定名單的副本。
/// 所有狀態都來自 <see cref="DrawFlowService"/> 的事件,跟 DisplayViewModel 訂閱的是同一組事件。
/// 唯一屬於本層的狀態是「哪幾位被勾選為缺席」,那是還沒送進 Service 的 UI 意圖。
/// </remarks>
public sealed class ControlPanelViewModel : ObservableObject
{
    private readonly DrawFlowService _flow;
    private readonly IPrintService _printService;
    private readonly IBackgroundMusic _music;
    private readonly IUserDialog _dialog;

    private Prize? _currentPrize;
    private Prize? _nextPrize;
    private Prize? _selectedPrize;
    private Prize? _editingPrize;
    private CandidateItem? _selectedCandidate;
    private string _statusMessage = string.Empty;
    private string _newPrizeName = string.Empty;
    private int _newPrizeQuantity = 1;
    private bool _newPrizeIsBonusRound;

    /// <summary>確認之後的檔案寫入與列印還在背景跑,期間不讓現場開始下一輪。</summary>
    private bool _isPersisting;

    public ControlPanelViewModel(DrawFlowService flow, IPrintService printService, IBackgroundMusic music, IUserDialog dialog)
    {
        _flow = flow;
        _printService = printService;
        _music = music;
        _dialog = dialog;

        StartDrawCommand = new RelayCommand(StartDraw, () => _flow.CanStartDraw && !_isPersisting);
        RedrawCommand = new RelayCommand(Redraw, CanRedraw);
        ConfirmCommand = new RelayCommand(Confirm, CanConfirm);
        AddPrizeCommand = new RelayCommand(AddPrize, CanAddPrize);
        SavePrizeFileCommand = new RelayCommand(SavePrizeFile, () => !_isPersisting);
        SaveParticipantsCommand = new RelayCommand(SaveParticipants, () => !_isPersisting);
        ToggleAbsentCommand = new RelayCommand(ToggleAbsent, () => SelectedCandidate is not null);
        ResetPresentationCommand = new RelayCommand(ResetPresentation, () => _flow.CanResetPresentation && !_isPersisting);
        MovePrizeUpCommand = new RelayCommand(MovePrizeUp, () => !_isPersisting && _flow.CanMovePrizeUp(SelectedPrize));
        MovePrizeDownCommand = new RelayCommand(MovePrizeDown, () => !_isPersisting && _flow.CanMovePrizeDown(SelectedPrize));
        BeginEditPrizeCommand = new RelayCommand(BeginEditPrize, () => !IsEditing && _flow.CanModifyPrize(SelectedPrize));
        CommitEditPrizeCommand = new RelayCommand(CommitEditPrize, CanCommitEdit);
        CancelEditPrizeCommand = new RelayCommand(CancelEditPrize, () => IsEditing);
        DeletePrizeCommand = new RelayCommand(DeletePrize, () => !IsEditing && _flow.CanModifyPrize(SelectedPrize));

        _flow.PrizeProgressChanged += OnPrizeProgressChanged;
        _flow.CandidatesDrawn += OnCandidatesDrawn;
        _flow.CandidatesReplaced += OnCandidatesReplaced;
        _flow.WinnersConfirmed += OnWinnersConfirmed;

        // 音樂播不了不中斷抽獎,但要讓現場知道是哪個檔案出問題
        _music.PlaybackFailed += (_, message) => StatusMessage = message;

        // 把資料夾位置直接寫在狀態列,現場才不會找不到抽獎結果寫到哪去了
        StatusMessage =
            $"已載入 {_flow.Participants.Count} 位人員、{_flow.Prizes.Count} 個獎項。" +
            $"資料夾:{_flow.DataDirectory}";
    }

    public ObservableCollection<Prize> Prizes { get; } = [];

    public ObservableCollection<CandidateItem> PendingWinners { get; } = [];

    public Prize? CurrentPrize
    {
        get => _currentPrize;
        private set => SetProperty(ref _currentPrize, value);
    }

    public Prize? NextPrize
    {
        get => _nextPrize;
        private set => SetProperty(ref _nextPrize, value);
    }

    /// <summary>獎項清單上目前選取的那一列,上移/下移/編輯/刪除作用在它身上。</summary>
    public Prize? SelectedPrize
    {
        get => _selectedPrize;
        set
        {
            if (SetProperty(ref _selectedPrize, value))
            {
                // 讓「上移/下移/編輯/刪除」按鈕的啟用狀態立刻跟著選取變化重新評估
                CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    /// <summary>正在編輯的獎項,<c>null</c> 表示目前是「新增」模式。</summary>
    public bool IsEditing => _editingPrize is not null;

    /// <summary>編輯模式時,新增區的標題改成提示正在編輯哪個獎項。</summary>
    public string PrizeEditorTitle => IsEditing
        ? $"編輯獎項「{_editingPrize!.Name}」(只進記憶體,不寫檔)"
        : "新增獎項(只進記憶體,不寫檔)";

    /// <summary>待確定名單上目前選取的那一列,方向鍵移動、空白鍵切換缺席都作用在它身上。</summary>
    public CandidateItem? SelectedCandidate
    {
        get => _selectedCandidate;
        set => SetProperty(ref _selectedCandidate, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public string NewPrizeName
    {
        get => _newPrizeName;
        set => SetProperty(ref _newPrizeName, value);
    }

    public int NewPrizeQuantity
    {
        get => _newPrizeQuantity;
        set => SetProperty(ref _newPrizeQuantity, value);
    }

    public bool NewPrizeIsBonusRound
    {
        get => _newPrizeIsBonusRound;
        set => SetProperty(ref _newPrizeIsBonusRound, value);
    }

    /// <summary>
    /// 現場的列印開關,預設關閉。狀態直接讀寫 PrintService,這裡不另外存一份,
    /// 免得畫面顯示「開」但實際上沒開。
    /// </summary>
    public bool IsPrintEnabled
    {
        get => _printService.IsPrintEnabled;
        set
        {
            if (_printService.IsPrintEnabled == value)
            {
                return;
            }

            _printService.IsPrintEnabled = value;
            OnPropertyChanged();

            StatusMessage = value
                ? "已開啟列印。每個獎項確認後會產生 PDF 並送到預設印表機。"
                : "已關閉列印。確認獎項時只會產生中獎名單 Excel。";
        }
    }

    /// <summary>
    /// 現場的背景音樂開關,預設開啟(長官致詞、中場表演時關掉)。
    /// 狀態直接讀寫播放器,和列印開關一樣不另外存一份。得獎音效不受這個開關影響。
    /// </summary>
    public bool IsBackgroundMusicEnabled
    {
        get => _music.IsBackgroundEnabled;
        set
        {
            if (_music.IsBackgroundEnabled == value)
            {
                return;
            }

            _music.IsBackgroundEnabled = value;
            OnPropertyChanged();

            StatusMessage = value
                ? "已開啟背景音樂。"
                : "已暫停背景音樂。揭曉得獎名單時仍會播放得獎音效。";
        }
    }

    /// <summary>F2。僅在「待命,尚未抽獎」狀態下可用。</summary>
    public ICommand StartDrawCommand { get; }

    /// <summary>F4。僅在「已勾選缺席者」狀態下可用。</summary>
    public ICommand RedrawCommand { get; }

    /// <summary>F3。僅在「待確定名單存在且無人勾選缺席」狀態下可用。</summary>
    public ICommand ConfirmCommand { get; }

    public ICommand AddPrizeCommand { get; }

    /// <summary>手動回寫獎項清單。確認獎項時已經會自動寫一次,這是補救用的。</summary>
    public ICommand SavePrizeFileCommand { get; }

    /// <summary>手動回寫人員名單的抽獎狀態。確認獎項時已經會自動寫一次,這是補救用的。</summary>
    public ICommand SaveParticipantsCommand { get; }

    /// <summary>清掉展示畫面上一個獎項的中獎結果,回到姓名流待命畫面。中場表演空檔用。</summary>
    public ICommand ResetPresentationCommand { get; }

    /// <summary>把選取的未完成獎項往前移一格。</summary>
    public ICommand MovePrizeUpCommand { get; }

    /// <summary>把選取的未完成獎項往後移一格。</summary>
    public ICommand MovePrizeDownCommand { get; }

    /// <summary>把選取的未完成獎項載入輸入欄,進入編輯模式。</summary>
    public ICommand BeginEditPrizeCommand { get; }

    /// <summary>套用編輯。</summary>
    public ICommand CommitEditPrizeCommand { get; }

    /// <summary>取消編輯,回到新增模式。</summary>
    public ICommand CancelEditPrizeCommand { get; }

    /// <summary>刪除選取的未完成獎項(會先跳確認)。</summary>
    public ICommand DeletePrizeCommand { get; }

    /// <summary>空白鍵。切換目前選取那一列的缺席標記。</summary>
    public ICommand ToggleAbsentCommand { get; }

    // ---------- Service 事件:操作面板與展示畫面收到的是同一組 ----------

    private void OnPrizeProgressChanged(object? sender, PrizeProgressEventArgs e)
    {
        // 清空 ObservableCollection 會讓 DataGrid 把 SelectedPrize 洗成 null,
        // 先記下來,重建後若那個獎項還在就把選取還原(上移/下移後才能連續操作同一個)
        var previouslySelected = SelectedPrize;

        Prizes.Clear();
        foreach (var prize in e.Prizes)
        {
            Prizes.Add(prize);
        }

        CurrentPrize = e.CurrentPrize;
        NextPrize = e.NextPrize;

        if (previouslySelected is not null && Prizes.Contains(previouslySelected))
        {
            SelectedPrize = previouslySelected;
        }
    }

    private void OnCandidatesDrawn(object? sender, CandidatesDrawnEventArgs e)
    {
        ReplacePendingWinners(e.Candidates);
        StatusMessage = $"「{e.Prize.Name}」已抽出 {e.Candidates.Count} 位候選人,請核對到場狀況。";
    }

    private void OnCandidatesReplaced(object? sender, CandidatesReplacedEventArgs e)
    {
        ReplacePendingWinners(e.Candidates);
        StatusMessage =
            $"已將 {e.Cancelled.Count} 位標記為缺席作廢,補抽 {e.Newcomers.Count} 位遞補,請再次核對。";
    }

    private void OnWinnersConfirmed(object? sender, WinnersConfirmedEventArgs e)
    {
        PendingWinners.Clear();
        SelectedCandidate = null;

        StatusMessage = $"「{e.Prize.Name}」已確認 {e.Winners.Count} 位中獎者,正在寫檔…";
    }

    private void ReplacePendingWinners(IReadOnlyList<Participant> candidates)
    {
        PendingWinners.Clear();
        foreach (var participant in candidates)
        {
            PendingWinners.Add(new CandidateItem(participant));
        }

        SelectedCandidate = PendingWinners.FirstOrDefault();
    }

    // ---------- 動作 ----------

    private void StartDraw() => TryRun("無法開始抽獎", _flow.StartDraw);

    private bool CanRedraw() => _flow.HasPendingSession && PendingWinners.Any(c => c.IsAbsent);

    private void Redraw()
    {
        var absentees = PendingWinners.Where(c => c.IsAbsent).Select(c => c.Participant).ToList();
        TryRun("無法重抽", () => _flow.MarkAbsent(absentees));
    }

    private bool CanConfirm() => _flow.HasPendingSession && !PendingWinners.Any(c => c.IsAbsent) && !_isPersisting;

    /// <summary>
    /// 確認分成兩段:先在 UI 執行緒把狀態寫入 Won 並通知畫面(中獎者立刻轉成金色),
    /// 再把耗時的檔案寫入與列印丟到背景執行緒。
    /// </summary>
    /// <remarks>
    /// 如果兩件事都在 UI 執行緒同步跑完才通知畫面,現場會看到「按下確認 → 卡住一兩秒 → 才變金色」。
    /// 列印 80 人的名單光是轉點陣圖就要一兩秒,那個停頓很明顯。
    /// </remarks>
    private async void Confirm()
    {
        if (!TryRun("無法確認中獎名單", _flow.ConfirmWinners))
        {
            return;
        }

        _isPersisting = true;
        RefreshCommandStates();

        IReadOnlyList<string> warnings;
        try
        {
            // PersistConfirmedResult 只做檔案 IO 與列印,不觸發任何事件,可以安全地跑在背景執行緒
            warnings = await Task.Run(_flow.PersistConfirmedResult);
        }
        catch (Exception ex)
        {
            warnings = [$"寫檔過程發生未預期的錯誤:{ex.Message}"];
        }
        finally
        {
            _isPersisting = false;
            RefreshCommandStates();
        }

        ReportPersistResult(warnings);
    }

    private void ReportPersistResult(IReadOnlyList<string> warnings)
    {
        if (warnings.Count == 0)
        {
            StatusMessage = "中獎名單與獎項清單已寫檔。";
            return;
        }

        _dialog.ShowError(
            "中獎名單已確認,但檔案寫入有問題",
            "中獎狀態已經寫入,但以下步驟失敗,請立即處理:\n\n" +
            string.Join("\n", warnings) +
            "\n\n中獎者名單仍顯示在展示畫面上,請先手動記錄。");

        StatusMessage = "中獎狀態已確認,但檔案寫入有問題,請看錯誤訊息。";
    }

    /// <summary>寫檔期間按鈕要變灰,避免有人在檔案還沒寫完就開始下一輪。</summary>
    private static void RefreshCommandStates() => CommandManager.InvalidateRequerySuggested();

    private bool CanAddPrize() =>
        !IsEditing && _flow.CanAddPrize && !_isPersisting
        && !string.IsNullOrWhiteSpace(NewPrizeName) && NewPrizeQuantity > 0;

    private void AddPrize()
    {
        var name = NewPrizeName.Trim();
        var quantity = NewPrizeQuantity;
        var isBonus = NewPrizeIsBonusRound;

        if (!TryRun("無法新增獎項", () => _flow.AddPrize(name, quantity, isBonus), out var prize))
        {
            return;
        }

        ResetPrizeEditor();

        StatusMessage =
            $"已新增「{prize!.Name}」,排在第 {prize.Order} 順位。" +
            "尚未寫入檔案,需按「更新獎項檔案」或等到下次獎項確認時才會存檔。";
    }

    // ---------- 編輯 / 刪除獎項 ----------

    private void BeginEditPrize()
    {
        if (SelectedPrize is not { } prize)
        {
            return;
        }

        _editingPrize = prize;
        NewPrizeName = prize.Name;
        NewPrizeQuantity = prize.Quantity;
        NewPrizeIsBonusRound = prize.IsBonusRound;

        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(PrizeEditorTitle));
        CommandManager.InvalidateRequerySuggested();

        StatusMessage = $"正在編輯「{prize.Name}」,改好後按「更新」。";
    }

    private bool CanCommitEdit() =>
        IsEditing && !_isPersisting && !string.IsNullOrWhiteSpace(NewPrizeName) && NewPrizeQuantity > 0;

    private void CommitEditPrize()
    {
        if (_editingPrize is not { } prize)
        {
            return;
        }

        var name = NewPrizeName.Trim();
        var quantity = NewPrizeQuantity;
        var isBonus = NewPrizeIsBonusRound;

        if (!TryRun("無法編輯獎項", () => _flow.EditPrize(prize, name, quantity, isBonus)))
        {
            return;
        }

        ResetPrizeEditor();
        StatusMessage = $"已更新「{name}」。尚未寫入檔案,需按「更新獎項檔案」或等到下次確認時才會存檔。";
    }

    private void CancelEditPrize()
    {
        ResetPrizeEditor();
        StatusMessage = "已取消編輯。";
    }

    private void DeletePrize()
    {
        if (SelectedPrize is not { } prize)
        {
            return;
        }

        if (!_dialog.Confirm("刪除獎項", $"確定要刪除「{prize.Name}」嗎?此動作無法復原。"))
        {
            return;
        }

        TryRun("無法刪除獎項", () => _flow.RemovePrize(prize));
        StatusMessage = $"已刪除「{prize.Name}」。尚未寫入檔案,需按「更新獎項檔案」或等到下次確認時才會存檔。";
    }

    /// <summary>清空輸入欄並退出編輯模式。</summary>
    private void ResetPrizeEditor()
    {
        _editingPrize = null;
        NewPrizeName = string.Empty;
        NewPrizeQuantity = 1;
        NewPrizeIsBonusRound = false;

        OnPropertyChanged(nameof(IsEditing));
        OnPropertyChanged(nameof(PrizeEditorTitle));
        CommandManager.InvalidateRequerySuggested();
    }

    private void SavePrizeFile()
    {
        if (!TryRun("獎項檔案更新失敗", _flow.SavePrizeList))
        {
            return;
        }

        StatusMessage = "獎項清單已寫入檔案。";
    }

    private void SaveParticipants()
    {
        if (!TryRun("人員名單更新失敗", _flow.SaveParticipants))
        {
            return;
        }

        var settled = _flow.Participants.Count(p => p.MainStatus != DrawStatus.NotDrawn || p.BonusStatus != DrawStatus.NotDrawn);
        StatusMessage = $"人員名單已寫入檔案,其中 {settled} 位已有抽獎狀態。";
    }

    private void MovePrizeUp()
    {
        if (SelectedPrize is { } prize)
        {
            TryRun("無法調整獎項順序", () => _flow.MovePrizeUp(prize));
        }
    }

    private void MovePrizeDown()
    {
        if (SelectedPrize is { } prize)
        {
            TryRun("無法調整獎項順序", () => _flow.MovePrizeDown(prize));
        }
    }

    private void ResetPresentation()
    {
        if (!TryRun("無法回到準備畫面", _flow.ResetPresentation))
        {
            return;
        }

        StatusMessage = "展示畫面已回到準備狀態,姓名流恢復。抽獎進度與人員狀態未受影響。";
    }

    private void ToggleAbsent()
    {
        if (SelectedCandidate is not null)
        {
            SelectedCandidate.IsAbsent = !SelectedCandidate.IsAbsent;
        }
    }

    // ---------- 錯誤處理:Service 拋的例外一律轉成對話框,不讓程式當掉 ----------

    private bool TryRun(string title, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError(title, ex.Message);
            return false;
        }
    }

    private bool TryRun<T>(string title, Func<T> action, out T? result)
    {
        try
        {
            result = action();
            return true;
        }
        catch (Exception ex)
        {
            _dialog.ShowError(title, ex.Message);
            result = default;
            return false;
        }
    }
}
