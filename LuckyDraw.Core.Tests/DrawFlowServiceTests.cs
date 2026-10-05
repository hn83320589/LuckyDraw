using LuckyDraw.Core.Models;
using LuckyDraw.Core.Services;

namespace LuckyDraw.Core.Tests;

public class DrawFlowServiceTests
{
    /// <summary>記錄呼叫次數的假 ExcelService,可指定某個方法拋例外。</summary>
    private sealed class FakeExcelService : IExcelService
    {
        public int SavePrizeListCalls { get; private set; }

        public int ExportWinnerListCalls { get; private set; }

        public int SaveParticipantsCalls { get; private set; }

        public IReadOnlyList<Participant>? LastSavedParticipants { get; private set; }

        public Exception? ExportWinnerListThrows { get; set; }

        public Exception? SavePrizeListThrows { get; set; }

        public Exception? SaveParticipantsThrows { get; set; }

        public IReadOnlyList<Participant> LoadParticipants(string path) => [];

        public IReadOnlyList<Prize> LoadOrCreatePrizes(string path) => [];

        public void EnsureWinnerMasterFileExists(string path) { }

        public void SaveParticipants(string path, IEnumerable<Participant> participants)
        {
            SaveParticipantsCalls++;
            LastSavedParticipants = participants.ToList();

            if (SaveParticipantsThrows is not null)
            {
                throw SaveParticipantsThrows;
            }
        }

        public void SavePrizeList(string path, IEnumerable<Prize> prizes)
        {
            SavePrizeListCalls++;
            if (SavePrizeListThrows is not null)
            {
                throw SavePrizeListThrows;
            }
        }

        public void ExportWinnerList(string path, Prize prize, IEnumerable<Participant> winners)
        {
            ExportWinnerListCalls++;
            if (ExportWinnerListThrows is not null)
            {
                throw ExportWinnerListThrows;
            }
        }
    }

    /// <summary>可控制的假列印服務。預設關閉,跟正式的 PrintService 一樣。</summary>
    private sealed class FakePrintService : IPrintService
    {
        public bool IsPrintEnabled { get; set; }

        public int TryPrintCalls { get; private set; }

        public IReadOnlyList<string> WarningsToReturn { get; set; } = [];

        public IReadOnlyList<string> TryPrintIfEnabled(Prize prize, IReadOnlyList<Participant> winners)
        {
            TryPrintCalls++;
            return WarningsToReturn;
        }
    }

    private static (DrawFlowService Flow, FakeExcelService Excel, FakePrintService Print) CreateFlow(
        int participantCount = 20, params Prize[] prizes)
    {
        var excel = new FakeExcelService();
        var print = new FakePrintService();
        var flow = new DrawFlowService(
            new DrawService(TestData.Participants(participantCount)),
            new PrizeService(prizes),
            excel,
            print,
            new AppPaths(Path.Combine(Path.GetTempPath(), "LuckyDrawFlowTests")));

        return (flow, excel, print);
    }

    private static Prize Prize(string name, int order, int quantity, bool completed = false) =>
        new() { Name = name, Order = order, Quantity = quantity, IsCompleted = completed };

    // ---------- 進度 ----------

    [Fact]
    public void CurrentPrize與NextPrize_取未完成獎項中最前面的兩個()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 2, completed: true), Prize("四獎", 2, 2), Prize("三獎", 3, 1));

        Assert.Equal("四獎", flow.CurrentPrize?.Name);
        Assert.Equal("三獎", flow.NextPrize?.Name);
    }

    [Fact]
    public void 全部抽完_CurrentPrize為null_且不可開始抽獎()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 2, completed: true));

        Assert.Null(flow.CurrentPrize);
        Assert.False(flow.CanStartDraw);
    }

    // ---------- 開始抽獎 ----------

    [Fact]
    public void StartDraw_發出CandidatesDrawn事件且尚未寫入狀態()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3));
        CandidatesDrawnEventArgs? received = null;
        flow.CandidatesDrawn += (_, e) => received = e;

        Assert.True(flow.CanStartDraw);
        flow.StartDraw();

        Assert.NotNull(received);
        Assert.Equal("五獎", received.Prize.Name);
        Assert.Equal(3, received.Candidates.Count);
        Assert.All(received.Candidates, p => Assert.Equal(DrawStatus.NotDrawn, p.MainStatus));
        Assert.False(flow.CanStartDraw);
        Assert.True(flow.HasPendingSession);
    }

    [Fact]
    public void StartDraw_已經有進行中的場次_拋出錯誤()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3));
        flow.StartDraw();

        Assert.Throws<InvalidOperationException>(flow.StartDraw);
    }

    [Fact]
    public void StartDraw_沒有可抽的獎項_拋出錯誤()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3, completed: true));

        Assert.Throws<InvalidOperationException>(flow.StartDraw);
    }

    // ---------- 缺席重抽 ----------

    [Fact]
    public void MarkAbsent_發出CandidatesReplaced_帶著作廢者與補抽的新面孔()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3));
        flow.StartDraw();
        var absentee = flow.PendingWinners[0];

        CandidatesReplacedEventArgs? received = null;
        flow.CandidatesReplaced += (_, e) => received = e;

        flow.MarkAbsent([absentee]);

        Assert.NotNull(received);
        Assert.Equal(3, received.Candidates.Count);
        Assert.Equal(absentee, Assert.Single(received.Cancelled));
        Assert.Equal(DrawStatus.Cancelled, absentee.MainStatus);

        // 補抽進來的新面孔正好一位,而且不是那位缺席者
        var newcomer = Assert.Single(received.Newcomers);
        Assert.NotEqual(absentee, newcomer);
        Assert.Contains(newcomer, received.Candidates);
        Assert.DoesNotContain(absentee, received.Candidates);
    }

    [Fact]
    public void MarkAbsent_沒有進行中的場次_拋出錯誤()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3));

        Assert.Throws<InvalidOperationException>(() => flow.MarkAbsent([flow.Participants[0]]));
    }

    // ---------- 確認 ----------

    [Fact]
    public void Confirm_寫入Won_匯出中獎名單_回寫獎項清單_並推進進度()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("五獎", 1, 3), Prize("四獎", 2, 2));
        flow.StartDraw();
        var winners = flow.PendingWinners.ToList();

        WinnersConfirmedEventArgs? confirmed = null;
        PrizeProgressEventArgs? progress = null;
        flow.WinnersConfirmed += (_, e) => confirmed = e;
        flow.PrizeProgressChanged += (_, e) => progress = e;

        var warnings = flow.Confirm();

        Assert.Empty(warnings);
        Assert.All(winners, w => Assert.Equal(DrawStatus.Won, w.MainStatus));
        Assert.Equal(1, excel.ExportWinnerListCalls);
        Assert.Equal(1, excel.SavePrizeListCalls);

        Assert.NotNull(confirmed);
        Assert.Equal("五獎", confirmed.Prize.Name);
        Assert.Equal(winners, confirmed.Winners);

        Assert.NotNull(progress);
        Assert.Equal("四獎", progress.CurrentPrize?.Name);
        Assert.Null(flow.CurrentSession);
        Assert.True(flow.CanStartDraw);
    }

    [Fact]
    public void Confirm_回寫人員名單狀態_讓程式重開後不會重複抽到中獎者()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("五獎", 1, 3));
        flow.StartDraw();
        var absentee = flow.PendingWinners[0];
        flow.MarkAbsent([absentee]);
        var winners = flow.PendingWinners.ToList();

        flow.Confirm();

        Assert.Equal(1, excel.SaveParticipantsCalls);

        // 回寫的是全體人員(含未中獎者),不是只有中獎的那幾位
        var saved = excel.LastSavedParticipants;
        Assert.NotNull(saved);
        Assert.Equal(20, saved.Count);

        Assert.All(winners, w => Assert.Equal(DrawStatus.Won, saved.Single(p => p == w).MainStatus));
        Assert.Equal(DrawStatus.Cancelled, saved.Single(p => p == absentee).MainStatus);
        Assert.Equal(16, saved.Count(p => p.MainStatus == DrawStatus.NotDrawn));
    }

    [Fact]
    public void Confirm_人員名單回寫失敗_只是警告_不中斷流程()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("五獎", 1, 3));
        excel.SaveParticipantsThrows = new IOException("名單檔被 Excel 開著");
        flow.StartDraw();

        var warnings = flow.Confirm();

        Assert.Contains(warnings, w => w.Contains("人員名單狀態回寫失敗"));

        // 人員名單寫不進去,不能連累獎項清單回寫
        Assert.Equal(1, excel.SavePrizeListCalls);
        Assert.Null(flow.CurrentSession);
    }

    [Fact]
    public void AddPrize與SavePrizeList_都不會回寫人員名單()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("五獎", 1, 3, completed: true));

        flow.AddPrize("加碼獎", 2, false);
        flow.SavePrizeList();

        Assert.Equal(0, excel.SaveParticipantsCalls);
    }

    [Fact]
    public void SaveParticipants_可由使用者手動觸發補救()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("五獎", 1, 3));

        flow.SaveParticipants();

        Assert.Equal(1, excel.SaveParticipantsCalls);
        Assert.Equal(20, excel.LastSavedParticipants?.Count);
    }

    [Fact]
    public void Confirm_中獎名單匯出失敗_狀態仍寫入Won_但回報警告()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("五獎", 1, 3));
        excel.ExportWinnerListThrows = new IOException("檔案被 Excel 鎖住");
        flow.StartDraw();
        var winners = flow.PendingWinners.ToList();

        var warnings = flow.Confirm();

        Assert.All(winners, w => Assert.Equal(DrawStatus.Won, w.MainStatus));
        Assert.Contains(warnings, w => w.Contains("中獎名單匯出失敗"));
        // 匯出失敗不能連累獎項清單回寫
        Assert.Equal(1, excel.SavePrizeListCalls);
    }

    [Fact]
    public void Confirm_獎項清單回寫失敗_也只是警告_不中斷流程()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("五獎", 1, 3));
        excel.SavePrizeListThrows = new IOException("磁碟唯讀");
        flow.StartDraw();

        var warnings = flow.Confirm();

        Assert.Contains(warnings, w => w.Contains("獎項清單回寫失敗"));
        Assert.Null(flow.CurrentSession);
    }

    [Fact]
    public void Confirm_沒有待確定名單_拋出錯誤()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3));

        Assert.Throws<InvalidOperationException>(() => flow.Confirm());
    }

    // ---------- 確認的兩段式:畫面先變色,檔案後寫 ----------

    [Fact]
    public void ConfirmWinners_通知畫面時_完全還沒碰任何檔案()
    {
        var (flow, excel, print) = CreateFlow(20, Prize("五獎", 1, 3));
        print.IsPrintEnabled = true;
        flow.StartDraw();

        // 事件觸發的當下,檔案與列印都必須是零呼叫 ——
        // 否則現場會看到「按下確認 → 卡住 → 才變金色」
        var fileCallsWhenNotified = -1;
        var printCallsWhenNotified = -1;
        flow.WinnersConfirmed += (_, _) =>
        {
            fileCallsWhenNotified =
                excel.ExportWinnerListCalls + excel.SaveParticipantsCalls + excel.SavePrizeListCalls;
            printCallsWhenNotified = print.TryPrintCalls;
        };

        flow.ConfirmWinners();

        Assert.Equal(0, fileCallsWhenNotified);
        Assert.Equal(0, printCallsWhenNotified);
    }

    [Fact]
    public void ConfirmWinners_立刻寫入Won並推進進度_但不寫檔()
    {
        var (flow, excel, print) = CreateFlow(20, Prize("五獎", 1, 3), Prize("四獎", 2, 2));
        print.IsPrintEnabled = true;
        flow.StartDraw();
        var winners = flow.PendingWinners.ToList();

        flow.ConfirmWinners();

        // 狀態與進度立刻生效
        Assert.All(winners, w => Assert.Equal(DrawStatus.Won, w.MainStatus));
        Assert.Equal("四獎", flow.CurrentPrize?.Name);
        Assert.Null(flow.CurrentSession);

        // 但一個檔案都還沒動
        Assert.Equal(0, excel.ExportWinnerListCalls);
        Assert.Equal(0, excel.SaveParticipantsCalls);
        Assert.Equal(0, excel.SavePrizeListCalls);
        Assert.Equal(0, print.TryPrintCalls);
        Assert.True(flow.HasPendingPersist);
    }

    [Fact]
    public void PersistConfirmedResult_把檔案寫完_且不觸發任何事件()
    {
        var (flow, excel, print) = CreateFlow(20, Prize("五獎", 1, 3));
        print.IsPrintEnabled = true;
        flow.StartDraw();
        flow.ConfirmWinners();

        // 這個方法會跑在背景執行緒,絕不能觸發事件(事件的訂閱者會去動 UI 集合)
        var eventsRaised = 0;
        flow.WinnersConfirmed += (_, _) => eventsRaised++;
        flow.PrizeProgressChanged += (_, _) => eventsRaised++;
        flow.CandidatesDrawn += (_, _) => eventsRaised++;
        flow.CandidatesReplaced += (_, _) => eventsRaised++;

        var warnings = flow.PersistConfirmedResult();

        Assert.Empty(warnings);
        Assert.Equal(0, eventsRaised);
        Assert.Equal(1, excel.ExportWinnerListCalls);
        Assert.Equal(1, excel.SaveParticipantsCalls);
        Assert.Equal(1, excel.SavePrizeListCalls);
        Assert.Equal(1, print.TryPrintCalls);
        Assert.False(flow.HasPendingPersist);
    }

    [Fact]
    public void PersistConfirmedResult_沒有待寫檔的結果_拋出錯誤()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3));

        Assert.False(flow.HasPendingPersist);
        Assert.Throws<InvalidOperationException>(() => flow.PersistConfirmedResult());
    }

    [Fact]
    public void PersistConfirmedResult_不能重複呼叫()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("五獎", 1, 3));
        flow.StartDraw();
        flow.ConfirmWinners();
        flow.PersistConfirmedResult();

        Assert.Throws<InvalidOperationException>(() => flow.PersistConfirmedResult());
        Assert.Equal(1, excel.ExportWinnerListCalls);
    }

    [Fact]
    public void ConfirmWinners之後_可以立刻開始下一輪_不必等檔案寫完()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3), Prize("四獎", 2, 2));
        flow.StartDraw();
        flow.ConfirmWinners();

        // 檔案還沒寫,但流程狀態已經允許下一輪(呼叫端負責在寫檔期間把按鈕變灰)
        Assert.True(flow.CanStartDraw);
        Assert.True(flow.HasPendingPersist);
    }

    // ---------- 列印 ----------

    [Fact]
    public void Confirm_一律呼叫TryPrintIfEnabled_不管開關是開是關()
    {
        var (flow, _, print) = CreateFlow(20, Prize("五獎", 1, 3), Prize("四獎", 2, 2));

        // 開關關閉
        print.IsPrintEnabled = false;
        flow.StartDraw();
        flow.Confirm();
        Assert.Equal(1, print.TryPrintCalls);

        // 開關開啟
        print.IsPrintEnabled = true;
        flow.StartDraw();
        flow.Confirm();
        Assert.Equal(2, print.TryPrintCalls);
    }

    [Fact]
    public void Confirm_列印失敗_抽獎流程完整走完_只多一則警告()
    {
        var (flow, excel, print) = CreateFlow(20, Prize("五獎", 1, 3), Prize("四獎", 2, 2));
        print.IsPrintEnabled = true;
        print.WarningsToReturn = ["列印失敗(不影響抽獎流程):找不到預設印表機"];

        flow.StartDraw();
        var winners = flow.PendingWinners.ToList();

        var warnings = flow.Confirm();

        // 中獎狀態、中獎名單 Excel、人員狀態、獎項清單全部照常
        Assert.All(winners, w => Assert.Equal(DrawStatus.Won, w.MainStatus));
        Assert.Equal(1, excel.ExportWinnerListCalls);
        Assert.Equal(1, excel.SaveParticipantsCalls);
        Assert.Equal(1, excel.SavePrizeListCalls);

        Assert.Contains(warnings, w => w.Contains("列印失敗"));

        // 而且下一個獎項照樣抽得下去
        Assert.True(flow.CanStartDraw);
        Assert.Equal("四獎", flow.CurrentPrize?.Name);
        flow.StartDraw();
        Assert.Equal(2, flow.PendingWinners.Count);
    }

    [Fact]
    public void Confirm_列印成功_不會產生任何警告()
    {
        var (flow, _, print) = CreateFlow(20, Prize("五獎", 1, 3));
        print.IsPrintEnabled = true;

        flow.StartDraw();
        var warnings = flow.Confirm();

        Assert.Empty(warnings);
    }

    // ---------- 新增獎項 ----------

    [Fact]
    public void AddPrize_發出進度事件_但絕不寫檔()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("五獎", 1, 3, completed: true));
        var progressRaised = 0;
        flow.PrizeProgressChanged += (_, _) => progressRaised++;

        flow.AddPrize("加碼獎", 2, isBonusRound: true);

        Assert.Equal(1, progressRaised);
        Assert.Equal(0, excel.SavePrizeListCalls);
        Assert.Equal("加碼獎", flow.CurrentPrize?.Name);
    }

    [Fact]
    public void AddPrize_抽獎進行中_拋出錯誤()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3));
        flow.StartDraw();

        Assert.False(flow.CanAddPrize);
        Assert.Throws<InvalidOperationException>(() => flow.AddPrize("加碼獎", 1, false));
    }

    [Fact]
    public void MovePrize_調整未完成獎項順序_不寫檔()
    {
        var (flow, excel, _) = CreateFlow(20,
            Prize("五獎", 1, 2, completed: true), Prize("四獎", 2, 2), Prize("三獎", 3, 1));

        var three = flow.Prizes.Single(p => p.Name == "三獎");
        flow.MovePrizeUp(three);

        Assert.Equal("三獎", flow.CurrentPrize?.Name);   // 三獎移到未完成最前,變成目前獎項
        Assert.Equal(0, excel.SavePrizeListCalls);        // 只改記憶體
    }

    [Fact]
    public void MovePrize_抽獎進行中_拋出錯誤()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3), Prize("四獎", 2, 2));
        var four = flow.Prizes.Single(p => p.Name == "四獎");
        flow.StartDraw();

        Assert.False(flow.CanMovePrizeDown(four));
        Assert.Throws<InvalidOperationException>(() => flow.MovePrizeDown(four));
    }

    [Fact]
    public void EditPrize_改內容_不寫檔_且展示畫面會收到進度事件()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("四獎", 1, 2));
        var four = flow.Prizes.Single(p => p.Name == "四獎");

        PrizeProgressEventArgs? progress = null;
        flow.PrizeProgressChanged += (_, e) => progress = e;

        flow.EditPrize(four, "四獎(改)", 5, isBonusRound: true);

        Assert.Equal("四獎(改)", four.Name);
        Assert.Equal(5, four.Quantity);
        Assert.Equal(0, excel.SavePrizeListCalls);        // 只改記憶體
        Assert.NotNull(progress);                         // 兩個畫面都會收到
        Assert.Equal("四獎(改)", progress.CurrentPrize?.Name);
    }

    [Fact]
    public void RemovePrize_移除_不寫檔_且推進到下一個獎項()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("四獎", 1, 2), Prize("三獎", 2, 1));
        var four = flow.Prizes.Single(p => p.Name == "四獎");

        flow.RemovePrize(four);

        Assert.DoesNotContain(flow.Prizes, p => p.Name == "四獎");
        Assert.Equal("三獎", flow.CurrentPrize?.Name);
        Assert.Equal(0, excel.SavePrizeListCalls);
    }

    [Fact]
    public void EditPrize與RemovePrize_抽獎進行中一律拋錯()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3), Prize("四獎", 2, 2));
        var four = flow.Prizes.Single(p => p.Name == "四獎");
        flow.StartDraw();

        Assert.False(flow.CanModifyPrize(four));
        Assert.Throws<InvalidOperationException>(() => flow.EditPrize(four, "改", 1, false));
        Assert.Throws<InvalidOperationException>(() => flow.RemovePrize(four));
    }

    [Fact]
    public void CanModifyPrize_已完成或抽獎中或null_都不可()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 2, completed: true), Prize("四獎", 2, 2));
        var five = flow.Prizes.Single(p => p.Name == "五獎");
        var four = flow.Prizes.Single(p => p.Name == "四獎");

        Assert.False(flow.CanModifyPrize(null));
        Assert.False(flow.CanModifyPrize(five));   // 已完成
        Assert.True(flow.CanModifyPrize(four));     // 未完成,可編輯/刪除
    }

    [Fact]
    public void SavePrizeList_是唯一會主動寫獎項檔的方法()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("五獎", 1, 3, completed: true));
        flow.AddPrize("加碼獎", 2, false);
        Assert.Equal(0, excel.SavePrizeListCalls);

        flow.SavePrizeList();

        Assert.Equal(1, excel.SavePrizeListCalls);
    }

    // ---------- 回到準備畫面 ----------

    [Fact]
    public void ResetPresentation_發出事件_但不改變任何抽獎狀態()
    {
        var (flow, excel, _) = CreateFlow(20, Prize("五獎", 1, 3), Prize("四獎", 2, 2));
        flow.StartDraw();
        var winners = flow.PendingWinners.ToList();
        flow.Confirm();

        PrizeProgressEventArgs? reset = null;
        flow.PresentationReset += (_, e) => reset = e;

        var prizeFileWritesBefore = excel.SavePrizeListCalls;
        flow.ResetPresentation();

        Assert.NotNull(reset);
        Assert.Equal("四獎", reset.CurrentPrize?.Name);

        // 中獎狀態、獎項進度、檔案都不受影響
        Assert.All(winners, w => Assert.Equal(DrawStatus.Won, w.MainStatus));
        Assert.True(flow.Prizes.Single(p => p.Name == "五獎").IsCompleted);
        Assert.Equal(prizeFileWritesBefore, excel.SavePrizeListCalls);
        Assert.Equal(0, excel.SaveParticipantsCalls - 1); // 只有 Confirm 那一次
        Assert.True(flow.CanStartDraw);
    }

    [Fact]
    public void ResetPresentation_抽獎進行中_拋出錯誤()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3));
        flow.StartDraw();

        Assert.False(flow.CanResetPresentation);
        Assert.Throws<InvalidOperationException>(flow.ResetPresentation);
    }

    [Fact]
    public void ResetPresentation_待命時可用_全部抽完後也可用()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3));
        Assert.True(flow.CanResetPresentation);

        flow.StartDraw();
        flow.Confirm();

        Assert.True(flow.CanResetPresentation);
        flow.ResetPresentation();
    }

    // ---------- 單螢幕 / 雙螢幕共用同一套通知 ----------

    [Fact]
    public void 多個訂閱者_收到同一份事件資料_不需要任何手動同步()
    {
        // 模擬操作面板與展示畫面各自訂閱同一個 DrawFlowService。
        // 這正是「兩種螢幕模式共用一套通知機制」的保證:誰也不認識誰,資料卻完全一致。
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3));

        var controlPanelSaw = new List<IReadOnlyList<Participant>>();
        var displaySaw = new List<IReadOnlyList<Participant>>();

        flow.CandidatesDrawn += (_, e) => controlPanelSaw.Add(e.Candidates);
        flow.CandidatesDrawn += (_, e) => displaySaw.Add(e.Candidates);
        flow.CandidatesReplaced += (_, e) => controlPanelSaw.Add(e.Candidates);
        flow.CandidatesReplaced += (_, e) => displaySaw.Add(e.Candidates);

        flow.StartDraw();
        flow.MarkAbsent([flow.PendingWinners[0]]);

        Assert.Equal(2, controlPanelSaw.Count);
        Assert.Equal(2, displaySaw.Count);
        Assert.Equal(controlPanelSaw[0], displaySaw[0]);
        Assert.Equal(controlPanelSaw[1], displaySaw[1]);
    }

    [Fact]
    public void PublishCurrentState_讓晚訂閱的畫面立刻拿到目前進度()
    {
        var (flow, _, _) = CreateFlow(20, Prize("五獎", 1, 3));

        // 展示畫面比操作面板晚建立,訂閱後主動要一次目前狀態
        PrizeProgressEventArgs? received = null;
        flow.PrizeProgressChanged += (_, e) => received = e;

        flow.PublishCurrentState();

        Assert.NotNull(received);
        Assert.Equal("五獎", received.CurrentPrize?.Name);
    }
}
