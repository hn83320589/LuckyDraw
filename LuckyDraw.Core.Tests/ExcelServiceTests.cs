using ClosedXML.Excel;
using LuckyDraw.Core.Models;
using LuckyDraw.Core.Services;

namespace LuckyDraw.Core.Tests;

public sealed class ExcelServiceTests : IDisposable
{
    private readonly string _directory;
    private readonly ExcelService _service = new();

    public ExcelServiceTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "LuckyDrawTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string PathFor(string fileName) => Path.Combine(_directory, fileName);

    /// <summary>用 ClosedXML 直接產生一份測試用 Excel,不透過受測的 ExcelService。</summary>
    private static void WriteSheet(string path, string sheetName, string[] headers, params string[][] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(sheetName);

        for (var i = 0; i < headers.Length; i++)
        {
            sheet.Cell(1, i + 1).Value = headers[i];
        }

        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                sheet.Cell(r + 2, c + 1).Value = rows[r][c];
            }
        }

        workbook.SaveAs(path);
    }

    private static List<string> ReadColumn(string path, int column)
    {
        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;

        return [.. Enumerable.Range(1, lastRow).Select(r => sheet.Cell(r, column).GetString())];
    }

    // ---------- 1. LoadParticipants:必要檔案 ----------

    [Fact]
    public void LoadParticipants_檔案不存在_拋出明確例外阻擋系統啟動()
    {
        var path = PathFor("不存在的名單.xlsx");

        var ex = Assert.Throws<FileNotFoundException>(() => _service.LoadParticipants(path));

        Assert.Contains("找不到人員名單,系統無法啟動", ex.Message);
        Assert.Contains(path, ex.Message);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void LoadParticipants_讀取單位姓名與兩個狀態欄()
    {
        var path = PathFor("名單.xlsx");
        WriteSheet(path, "工作表1",
            ["單位", "姓名", "抽獎狀態", "加碼狀態"],
            ["業務部", "王小明", "Y", "N"],
            ["資訊部", "陳美玲", "C", "Y"]);

        var participants = _service.LoadParticipants(path);

        Assert.Equal(2, participants.Count);
        Assert.Equal("業務部", participants[0].Department);
        Assert.Equal("王小明", participants[0].Name);
        Assert.Equal(DrawStatus.Won, participants[0].MainStatus);
        Assert.Equal(DrawStatus.NotDrawn, participants[0].BonusStatus);
        Assert.Equal(DrawStatus.Cancelled, participants[1].MainStatus);
        Assert.Equal(DrawStatus.Won, participants[1].BonusStatus);
    }

    [Fact]
    public void LoadParticipants_現場檔案沒有狀態欄_一律視為未抽()
    {
        // 現場的「摸彩名單.xlsx」只有單位與姓名兩欄
        var path = PathFor("摸彩名單.xlsx");
        WriteSheet(path, "工作表1", ["單位", "姓名"], ["業務部", "王小明"], ["資訊部", "陳美玲"]);

        var participants = _service.LoadParticipants(path);

        Assert.Equal(2, participants.Count);
        Assert.All(participants, p => Assert.Equal(DrawStatus.NotDrawn, p.MainStatus));
        Assert.All(participants, p => Assert.Equal(DrawStatus.NotDrawn, p.BonusStatus));
    }

    [Fact]
    public void LoadParticipants_狀態儲存格空白_視為未抽()
    {
        var path = PathFor("名單.xlsx");
        WriteSheet(path, "工作表1", ["單位", "姓名", "抽獎狀態", "加碼狀態"], ["業務部", "王小明", "", ""]);

        var participant = Assert.Single(_service.LoadParticipants(path));

        Assert.Equal(DrawStatus.NotDrawn, participant.MainStatus);
        Assert.Equal(DrawStatus.NotDrawn, participant.BonusStatus);
    }

    [Fact]
    public void LoadParticipants_跳過中間的空白列()
    {
        var path = PathFor("名單.xlsx");
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.Worksheets.Add("工作表1");
            sheet.Cell(1, 1).Value = "單位";
            sheet.Cell(1, 2).Value = "姓名";
            sheet.Cell(2, 1).Value = "業務部";
            sheet.Cell(2, 2).Value = "王小明";
            // 第 3 列整列留白
            sheet.Cell(4, 1).Value = "資訊部";
            sheet.Cell(4, 2).Value = "陳美玲";
            workbook.SaveAs(path);
        }

        var participants = _service.LoadParticipants(path);

        Assert.Equal(new[] { "王小明", "陳美玲" }, participants.Select(p => p.Name));
    }

    [Fact]
    public void LoadParticipants_缺少姓名欄_拋出錯誤()
    {
        var path = PathFor("名單.xlsx");
        WriteSheet(path, "工作表1", ["單位", "部門"], ["業務部", "甲"]);

        var ex = Assert.Throws<InvalidDataException>(() => _service.LoadParticipants(path));

        Assert.Contains("姓名", ex.Message);
    }

    [Fact]
    public void LoadParticipants_狀態值不合法_拋出錯誤並指出列號()
    {
        var path = PathFor("名單.xlsx");
        WriteSheet(path, "工作表1",
            ["單位", "姓名", "抽獎狀態"],
            ["業務部", "王小明", "N"],
            ["資訊部", "陳美玲", "X"]);

        var ex = Assert.Throws<InvalidDataException>(() => _service.LoadParticipants(path));

        Assert.Contains("第 3 列", ex.Message);
        Assert.Contains("抽獎狀態", ex.Message);
        Assert.Contains("X", ex.Message);
    }

    [Fact]
    public void LoadParticipants_只有標題列沒有資料_拋出錯誤()
    {
        var path = PathFor("名單.xlsx");
        WriteSheet(path, "工作表1", ["單位", "姓名"]);

        var ex = Assert.Throws<InvalidDataException>(() => _service.LoadParticipants(path));

        Assert.Contains("沒有任何資料列", ex.Message);
    }

    // ---------- SaveParticipants:回寫抽獎狀態 ----------

    [Fact]
    public void SaveParticipants_檔案不存在_拋出錯誤()
    {
        var path = PathFor("不存在的名單.xlsx");

        var ex = Assert.Throws<FileNotFoundException>(
            () => _service.SaveParticipants(path, [new Participant { Name = "甲" }]));

        Assert.Contains("找不到人員名單", ex.Message);
    }

    [Fact]
    public void SaveParticipants_原檔沒有狀態欄_自動補上兩欄並寫入()
    {
        // 現場的「摸彩名單.xlsx」只有單位與姓名兩欄
        var path = PathFor("摸彩名單.xlsx");
        WriteSheet(path, "工作表1", ["單位", "姓名"], ["業務部", "王小明"], ["資訊部", "陳美玲"]);

        var participants = _service.LoadParticipants(path).ToList();
        participants[0].MainStatus = DrawStatus.Won;
        participants[1].MainStatus = DrawStatus.Cancelled;
        participants[1].BonusStatus = DrawStatus.Won;

        _service.SaveParticipants(path, participants);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);
        Assert.Equal("抽獎狀態", sheet.Cell(1, 3).GetString());
        Assert.Equal("加碼狀態", sheet.Cell(1, 4).GetString());
        Assert.Equal("Y", sheet.Cell(2, 3).GetString());
        Assert.Equal("N", sheet.Cell(2, 4).GetString());
        Assert.Equal("C", sheet.Cell(3, 3).GetString());
        Assert.Equal("Y", sheet.Cell(3, 4).GetString());
    }

    [Fact]
    public void SaveParticipants_讀取寫入再讀取_狀態完全一致()
    {
        var path = PathFor("名單.xlsx");
        WriteSheet(path, "工作表1", ["單位", "姓名"],
            ["業務部", "甲"], ["資訊部", "乙"], ["財務部", "丙"]);

        var participants = _service.LoadParticipants(path).ToList();
        participants[0].MainStatus = DrawStatus.Won;
        participants[1].MainStatus = DrawStatus.Cancelled;
        participants[2].BonusStatus = DrawStatus.Won;

        _service.SaveParticipants(path, participants);
        var reloaded = _service.LoadParticipants(path);

        Assert.Equal(new[] { "甲", "乙", "丙" }, reloaded.Select(p => p.Name));
        Assert.Equal(DrawStatus.Won, reloaded[0].MainStatus);
        Assert.Equal(DrawStatus.Cancelled, reloaded[1].MainStatus);
        Assert.Equal(DrawStatus.NotDrawn, reloaded[2].MainStatus);
        Assert.Equal(DrawStatus.Won, reloaded[2].BonusStatus);
    }

    [Fact]
    public void SaveParticipants_原檔已有狀態欄_就地覆寫不重複新增()
    {
        var path = PathFor("名單.xlsx");
        WriteSheet(path, "工作表1", ["單位", "姓名", "抽獎狀態", "加碼狀態"], ["業務部", "甲", "Y", "N"]);

        var participants = _service.LoadParticipants(path).ToList();
        participants[0].MainStatus = DrawStatus.Cancelled;

        _service.SaveParticipants(path, participants);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);
        Assert.Equal(4, sheet.LastColumnUsed()?.ColumnNumber());
        Assert.Equal("C", sheet.Cell(2, 3).GetString());
    }

    [Fact]
    public void SaveParticipants_保留承辦人自行加的其他欄位()
    {
        var path = PathFor("名單.xlsx");
        WriteSheet(path, "工作表1", ["單位", "姓名", "分機"], ["業務部", "甲", "1234"]);

        var participants = _service.LoadParticipants(path).ToList();
        participants[0].MainStatus = DrawStatus.Won;

        _service.SaveParticipants(path, participants);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);
        Assert.Equal("分機", sheet.Cell(1, 3).GetString());
        Assert.Equal("1234", sheet.Cell(2, 3).GetString());
        // 狀態欄接在既有欄位之後
        Assert.Equal("抽獎狀態", sheet.Cell(1, 4).GetString());
        Assert.Equal("Y", sheet.Cell(2, 4).GetString());
    }

    [Fact]
    public void SaveParticipants_跳過空白列_與讀取的走訪方式一致()
    {
        var path = PathFor("名單.xlsx");
        using (var workbook = new XLWorkbook())
        {
            var sheet = workbook.Worksheets.Add("工作表1");
            sheet.Cell(1, 1).Value = "單位";
            sheet.Cell(1, 2).Value = "姓名";
            sheet.Cell(2, 1).Value = "業務部";
            sheet.Cell(2, 2).Value = "甲";
            // 第 3 列整列留白
            sheet.Cell(4, 1).Value = "資訊部";
            sheet.Cell(4, 2).Value = "乙";
            workbook.SaveAs(path);
        }

        var participants = _service.LoadParticipants(path).ToList();
        participants[1].MainStatus = DrawStatus.Won;

        _service.SaveParticipants(path, participants);

        using var reopened = new XLWorkbook(path);
        var reloaded = reopened.Worksheet(1);
        Assert.Equal("Y", reloaded.Cell(4, 3).GetString());
        Assert.Equal("N", reloaded.Cell(2, 3).GetString());
    }

    [Fact]
    public void SaveParticipants_姓名對不上_中止回寫且檔案完全不變()
    {
        var path = PathFor("名單.xlsx");
        WriteSheet(path, "工作表1", ["單位", "姓名"], ["業務部", "甲"], ["資訊部", "乙"]);

        // 模擬抽獎期間有人動了名單檔,順序跟記憶體對不上
        var tampered = new List<Participant>
        {
            new() { Name = "甲", MainStatus = DrawStatus.Won },
            new() { Name = "丙", MainStatus = DrawStatus.Won },
        };

        var ex = Assert.Throws<InvalidDataException>(() => _service.SaveParticipants(path, tampered));
        Assert.Contains("第 3 列", ex.Message);
        Assert.Contains("丙", ex.Message);

        // 關鍵:第一列雖然比對成功,也絕不能留下半套的寫入
        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);
        Assert.Equal(2, sheet.LastColumnUsed()?.ColumnNumber());
        Assert.Equal(string.Empty, sheet.Cell(2, 3).GetString());
    }

    [Fact]
    public void SaveParticipants_檔案資料列比記憶體人數多_中止回寫()
    {
        var path = PathFor("名單.xlsx");
        WriteSheet(path, "工作表1", ["單位", "姓名"], ["業務部", "甲"], ["資訊部", "乙"]);

        var ex = Assert.Throws<InvalidDataException>(
            () => _service.SaveParticipants(path, [new Participant { Name = "甲" }]));

        Assert.Contains("還多", ex.Message);
    }

    [Fact]
    public void SaveParticipants_檔案資料列比記憶體人數少_中止回寫()
    {
        var path = PathFor("名單.xlsx");
        WriteSheet(path, "工作表1", ["單位", "姓名"], ["業務部", "甲"]);

        var participants = new List<Participant>
        {
            new() { Name = "甲" },
            new() { Name = "乙" },
        };

        var ex = Assert.Throws<InvalidDataException>(() => _service.SaveParticipants(path, participants));

        Assert.Contains("少於", ex.Message);
    }

    // ---------- 2. LoadOrCreatePrizes:允許不存在 ----------

    [Fact]
    public void LoadOrCreatePrizes_檔案不存在_自動產生空白檔並回傳空清單()
    {
        var path = PathFor("獎項.xlsx");
        Assert.False(File.Exists(path));

        var prizes = _service.LoadOrCreatePrizes(path);

        Assert.Empty(prizes);
        Assert.True(File.Exists(path));

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);
        Assert.Equal("獎項清單", sheet.Name);
        Assert.Equal(
            new[] { "順序", "名稱", "數量", "是否加碼場次", "是否完成", "排除已中獎者" },
            Enumerable.Range(1, 6).Select(c => sheet.Cell(1, c).GetString()));
        Assert.Equal(1, sheet.LastRowUsed()?.RowNumber());
    }

    [Fact]
    public void LoadOrCreatePrizes_目錄不存在_一併建立()
    {
        var path = Path.Combine(_directory, "巢狀", "資料夾", "獎項.xlsx");

        var prizes = _service.LoadOrCreatePrizes(path);

        Assert.Empty(prizes);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void LoadOrCreatePrizes_讀取既有檔案的全部欄位()
    {
        var path = PathFor("獎項.xlsx");
        WriteSheet(path, "獎項清單",
            ["順序", "名稱", "數量", "是否加碼場次", "是否完成", "排除已中獎者"],
            ["1", "五獎", "10", "否", "是", "否"],
            ["2", "加碼獎", "3", "是", "否", "是"]);

        var prizes = _service.LoadOrCreatePrizes(path);

        Assert.Equal(2, prizes.Count);

        Assert.Equal("五獎", prizes[0].Name);
        Assert.Equal(1, prizes[0].Order);
        Assert.Equal(10, prizes[0].Quantity);
        Assert.False(prizes[0].IsBonusRound);
        Assert.True(prizes[0].IsCompleted);
        Assert.False(prizes[0].ExcludeMainWinners);

        Assert.Equal("加碼獎", prizes[1].Name);
        Assert.True(prizes[1].IsBonusRound);
        Assert.False(prizes[1].IsCompleted);
        Assert.True(prizes[1].ExcludeMainWinners);
    }

    [Fact]
    public void LoadOrCreatePrizes_缺少選填的布林欄_視為否()
    {
        var path = PathFor("獎項.xlsx");
        WriteSheet(path, "獎項清單", ["順序", "名稱", "數量"], ["1", "五獎", "10"]);

        var prize = Assert.Single(_service.LoadOrCreatePrizes(path));

        Assert.False(prize.IsBonusRound);
        Assert.False(prize.IsCompleted);
        Assert.False(prize.ExcludeMainWinners);
    }

    [Fact]
    public void LoadOrCreatePrizes_數量不是整數_拋出錯誤()
    {
        var path = PathFor("獎項.xlsx");
        WriteSheet(path, "獎項清單", ["順序", "名稱", "數量"], ["1", "五獎", "十個"]);

        var ex = Assert.Throws<InvalidDataException>(() => _service.LoadOrCreatePrizes(path));

        Assert.Contains("第 2 列", ex.Message);
        Assert.Contains("數量", ex.Message);
    }

    [Fact]
    public void LoadOrCreatePrizes_布林欄的值不合法_拋出錯誤()
    {
        var path = PathFor("獎項.xlsx");
        WriteSheet(path, "獎項清單", ["順序", "名稱", "數量", "是否加碼場次"], ["1", "五獎", "10", "也許"]);

        var ex = Assert.Throws<InvalidDataException>(() => _service.LoadOrCreatePrizes(path));

        Assert.Contains("是否加碼場次", ex.Message);
        Assert.Contains("也許", ex.Message);
    }

    // ---------- 3. SavePrizeList ----------

    [Fact]
    public void SavePrizeList_寫出後再讀回_內容一致()
    {
        var path = PathFor("獎項.xlsx");
        var prizes = new List<Prize>
        {
            new() { Name = "五獎", Order = 1, Quantity = 10, IsCompleted = true },
            new() { Name = "加碼獎", Order = 2, Quantity = 3, IsBonusRound = true, ExcludeMainWinners = true },
        };

        _service.SavePrizeList(path, prizes);
        var reloaded = _service.LoadOrCreatePrizes(path);

        Assert.Equal(2, reloaded.Count);
        Assert.Equal("五獎", reloaded[0].Name);
        Assert.True(reloaded[0].IsCompleted);
        Assert.Equal("加碼獎", reloaded[1].Name);
        Assert.True(reloaded[1].IsBonusRound);
        Assert.True(reloaded[1].ExcludeMainWinners);
    }

    [Fact]
    public void SavePrizeList_布林值寫成中文的是與否()
    {
        var path = PathFor("獎項.xlsx");
        _service.SavePrizeList(path, [new Prize { Name = "加碼獎", Order = 1, Quantity = 3, IsBonusRound = true }]);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);
        Assert.Equal("是", sheet.Cell(2, 4).GetString());
        Assert.Equal("否", sheet.Cell(2, 5).GetString());
    }

    [Fact]
    public void SavePrizeList_依Order排序寫出()
    {
        var path = PathFor("獎項.xlsx");
        _service.SavePrizeList(path, [
            new Prize { Name = "頭獎", Order = 3, Quantity = 1 },
            new Prize { Name = "五獎", Order = 1, Quantity = 10 },
            new Prize { Name = "三獎", Order = 2, Quantity = 5 },
        ]);

        Assert.Equal(new[] { "名稱", "五獎", "三獎", "頭獎" }, ReadColumn(path, 2));
    }

    [Fact]
    public void SavePrizeList_整份覆寫_舊資料不殘留()
    {
        var path = PathFor("獎項.xlsx");
        _service.SavePrizeList(path, [
            new Prize { Name = "五獎", Order = 1, Quantity = 10 },
            new Prize { Name = "四獎", Order = 2, Quantity = 5 },
            new Prize { Name = "三獎", Order = 3, Quantity = 3 },
        ]);

        _service.SavePrizeList(path, [new Prize { Name = "唯一獎", Order = 1, Quantity = 1 }]);

        var reloaded = _service.LoadOrCreatePrizes(path);
        Assert.Equal("唯一獎", Assert.Single(reloaded).Name);
        Assert.Equal(new[] { "名稱", "唯一獎" }, ReadColumn(path, 2));
    }

    [Fact]
    public void SavePrizeList_空清單_只寫出標題列()
    {
        var path = PathFor("獎項.xlsx");

        _service.SavePrizeList(path, []);

        Assert.Empty(_service.LoadOrCreatePrizes(path));
        Assert.Equal(new[] { "名稱" }, ReadColumn(path, 2));
    }

    // ---------- 4. ExportWinnerList ----------

    [Fact]
    public void ExportWinnerList_寫出獎項與中獎者()
    {
        var path = PathFor("五獎中獎名單.xlsx");
        var prize = new Prize { Name = "五獎", Order = 1, Quantity = 2 };
        var winners = new List<Participant>
        {
            new() { Name = "王小明", Department = "業務部" },
            new() { Name = "陳美玲", Department = "資訊部" },
        };

        _service.ExportWinnerList(path, prize, winners);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);
        Assert.Equal("五獎", sheet.Name);
        Assert.Equal(new[] { "獎項", "單位", "姓名", "簽收" },
            Enumerable.Range(1, 4).Select(c => sheet.Cell(1, c).GetString()));
        Assert.Equal(new[] { "獎項", "五獎", "五獎" }, ReadColumn(path, 1));
        Assert.Equal(new[] { "單位", "業務部", "資訊部" }, ReadColumn(path, 2));
        Assert.Equal(new[] { "姓名", "王小明", "陳美玲" }, ReadColumn(path, 3));
    }

    [Fact]
    public void ExportWinnerList_簽收欄留白_供現場補印簽收名冊()
    {
        var path = PathFor("五獎中獎名單.xlsx");
        var winners = new List<Participant>
        {
            new() { Name = "王小明", Department = "業務部" },
            new() { Name = "陳美玲", Department = "資訊部" },
        };

        _service.ExportWinnerList(path, new Prize { Name = "五獎", Order = 1, Quantity = 2 }, winners);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);

        // 標題有「簽收」,但每一筆的簽收格都是空的
        Assert.Equal("簽收", sheet.Cell(1, 4).GetString());
        Assert.Equal(string.Empty, sheet.Cell(2, 4).GetString());
        Assert.Equal(string.Empty, sheet.Cell(3, 4).GetString());
        Assert.Equal(4, sheet.LastColumnUsed()?.ColumnNumber());
    }

    [Fact]
    public void ExportWinnerList_排版成可直接列印的簽收名冊()
    {
        var path = PathFor("五獎中獎名單.xlsx");

        _service.ExportWinnerList(path, new Prize { Name = "五獎", Order = 1, Quantity = 1 },
            [new Participant { Name = "王小明", Department = "業務部" }]);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);

        // 簽收欄夠寬、資料列夠高,簽得下名字
        Assert.True(sheet.Column(4).Width >= 20, "簽收欄應該加寬");
        Assert.True(sheet.Row(2).Height >= 24, "資料列應該加高");

        // 整張表有框線,印出來才是格子
        Assert.NotEqual(XLBorderStyleValues.None, sheet.Cell(2, 4).Style.Border.LeftBorder);
        Assert.NotEqual(XLBorderStyleValues.None, sheet.Cell(2, 4).Style.Border.BottomBorder);

        // 分頁時每一頁都要有標題列,否則第二頁看不出哪一欄要簽名
        Assert.Equal(1, sheet.PageSetup.FirstRowToRepeatAtTop);
        Assert.Equal(XLPaperSize.A4Paper, sheet.PageSetup.PaperSize);
    }

    [Fact]
    public void ExportWinnerList_人數很多時仍是完整的簽收名冊()
    {
        var path = PathFor("大獎中獎名單.xlsx");
        var manyWinners = Enumerable.Range(1, 80)
            .Select(i => new Participant { Name = $"員工{i}", Department = "測試部" })
            .ToList();

        _service.ExportWinnerList(path, new Prize { Name = "大獎", Order = 9, Quantity = 80 }, manyWinners);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);

        Assert.Equal(81, sheet.LastRowUsed()?.RowNumber());  // 1 標題 + 80 筆
        Assert.Equal(4, sheet.LastColumnUsed()?.ColumnNumber());
        Assert.Equal(string.Empty, sheet.Cell(81, 4).GetString());
        Assert.True(sheet.Row(81).Height >= 24, "最後一列也要留得下簽名");
        Assert.NotEqual(XLBorderStyleValues.None, sheet.Cell(81, 4).Style.Border.BottomBorder);
    }

    [Fact]
    public void ExportWinnerList_獎項名稱含工作表非法字元_自動清理()
    {
        var path = PathFor("特殊獎.xlsx");
        var prize = new Prize { Name = "特別獎[限定]/2026", Order = 1, Quantity = 1 };

        _service.ExportWinnerList(path, prize, [new Participant { Name = "王小明", Department = "業務部" }]);

        using var workbook = new XLWorkbook(path);
        Assert.Equal("特別獎限定2026", workbook.Worksheet(1).Name);
        // 獎項欄仍保留原始名稱,只有工作表名稱被清理
        Assert.Equal("特別獎[限定]/2026", workbook.Worksheet(1).Cell(2, 1).GetString());
    }

    [Fact]
    public void ExportWinnerList_獎項名稱超過工作表長度上限_截斷()
    {
        var path = PathFor("長名稱.xlsx");
        var longName = new string('獎', 40);

        _service.ExportWinnerList(path, new Prize { Name = longName, Order = 1, Quantity = 1 }, []);

        using var workbook = new XLWorkbook(path);
        Assert.Equal(31, workbook.Worksheet(1).Name.Length);
    }

    [Fact]
    public void ExportWinnerList_目錄不存在_一併建立()
    {
        var path = Path.Combine(_directory, "輸出", "五獎.xlsx");

        _service.ExportWinnerList(path, new Prize { Name = "五獎", Order = 1, Quantity = 1 },
            [new Participant { Name = "王小明", Department = "業務部" }]);

        Assert.True(File.Exists(path));
    }

    // ---------- 5. EnsureWinnerMasterFileExists ----------

    [Fact]
    public void EnsureWinnerMasterFileExists_不存在_產生帶標題的空白檔()
    {
        var path = PathFor("中獎總表.xlsx");

        _service.EnsureWinnerMasterFileExists(path);

        Assert.True(File.Exists(path));
        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet(1);
        Assert.Equal("中獎總表", sheet.Name);
        Assert.Equal(new[] { "獎項", "單位", "姓名", "簽收" },
            Enumerable.Range(1, 4).Select(c => sheet.Cell(1, c).GetString()));
        Assert.Equal(1, sheet.LastRowUsed()?.RowNumber());
    }

    [Fact]
    public void EnsureWinnerMasterFileExists_已存在_不覆寫既有內容()
    {
        var path = PathFor("中獎總表.xlsx");
        WriteSheet(path, "中獎總表", ["獎項", "單位", "姓名"], ["五獎", "業務部", "王小明"]);

        _service.EnsureWinnerMasterFileExists(path);

        Assert.Equal(new[] { "姓名", "王小明" }, ReadColumn(path, 3));
    }
}
