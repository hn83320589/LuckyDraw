using ClosedXML.Excel;
using LuckyDraw.Core.Models;

namespace LuckyDraw.Core.Services;

/// <summary>
/// 以 ClosedXML 實作的 Excel 讀寫。欄名定義見 <see cref="ExcelSchema"/>。
/// </summary>
public sealed class ExcelService : IExcelService
{
    private const int HeaderRow = 1;
    private const int FirstDataRow = 2;

    /// <summary>簽收欄要留得下手寫簽名,列高得比預設高。</summary>
    private const double SignatureRowHeight = 30;

    private const double SignatureColumnWidth = 26;

    /// <summary>Excel 工作表名稱不允許出現的字元。</summary>
    private static readonly char[] InvalidSheetNameChars = [':', '\\', '/', '?', '*', '[', ']'];

    /// <inheritdoc />
    public IReadOnlyList<Participant> LoadParticipants(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"找不到人員名單,系統無法啟動。請確認檔案存在:{path}", path);
        }

        using var workbook = new XLWorkbook(path);
        var sheet = FirstSheet(workbook, path);
        var header = ReadHeader(sheet);

        var nameColumn = RequireColumn(header, ExcelSchema.Participants.Name, path);
        header.TryGetValue(ExcelSchema.Participants.Department, out var departmentColumn);

        var participants = new List<Participant>();
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? HeaderRow;

        for (var rowNumber = FirstDataRow; rowNumber <= lastRow; rowNumber++)
        {
            var row = sheet.Row(rowNumber);
            if (row.IsEmpty())
            {
                continue;
            }

            var name = row.Cell(nameColumn).GetString().Trim();
            if (name.Length == 0)
            {
                throw new InvalidDataException(
                    $"人員名單第 {rowNumber} 列缺少「{ExcelSchema.Participants.Name}」。檔案:{path}");
            }

            participants.Add(new Participant
            {
                Name = name,
                Department = departmentColumn > 0 ? row.Cell(departmentColumn).GetString().Trim() : string.Empty,
                MainStatus = ReadStatus(row, header, ExcelSchema.Participants.MainStatus, rowNumber, path),
                BonusStatus = ReadStatus(row, header, ExcelSchema.Participants.BonusStatus, rowNumber, path),
            });
        }

        if (participants.Count == 0)
        {
            throw new InvalidDataException($"人員名單沒有任何資料列,系統無法啟動。檔案:{path}");
        }

        return participants;
    }

    /// <inheritdoc />
    public void SaveParticipants(string path, IEnumerable<Participant> participants)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(participants);

        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"找不到人員名單,無法回寫抽獎狀態。請確認檔案存在:{path}", path);
        }

        var expected = participants.ToList();

        using var workbook = new XLWorkbook(path);
        var sheet = FirstSheet(workbook, path);
        var header = ReadHeader(sheet);

        var nameColumn = RequireColumn(header, ExcelSchema.Participants.Name, path);
        var mainStatusColumn = EnsureColumn(sheet, header, ExcelSchema.Participants.MainStatus);
        var bonusStatusColumn = EnsureColumn(sheet, header, ExcelSchema.Participants.BonusStatus);

        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? HeaderRow;
        var index = 0;

        // 走訪邏輯必須與 LoadParticipants 完全一致(同樣跳過空白列),否則列與人會對不起來
        for (var rowNumber = FirstDataRow; rowNumber <= lastRow; rowNumber++)
        {
            var row = sheet.Row(rowNumber);
            if (row.IsEmpty())
            {
                continue;
            }

            if (index >= expected.Count)
            {
                throw new InvalidDataException(
                    $"人員名單的資料列比待回寫的人數({expected.Count} 人)還多," +
                    $"檔案可能在抽獎期間被修改過。為避免寫錯狀態已中止回寫。檔案:{path}");
            }

            var participant = expected[index];
            var name = row.Cell(nameColumn).GetString().Trim();

            if (!string.Equals(name, participant.Name, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"人員名單第 {rowNumber} 列的姓名「{name}」與待回寫的「{participant.Name}」不一致," +
                    $"檔案可能在抽獎期間被修改過。為避免寫錯狀態已中止回寫。檔案:{path}");
            }

            row.Cell(mainStatusColumn).Value = participant.MainStatus.ToString();
            row.Cell(bonusStatusColumn).Value = participant.BonusStatus.ToString();
            index++;
        }

        if (index != expected.Count)
        {
            throw new InvalidDataException(
                $"人員名單只有 {index} 筆資料列,少於待回寫的 {expected.Count} 人," +
                $"檔案可能在抽獎期間被修改過。為避免寫錯狀態已中止回寫。檔案:{path}");
        }

        workbook.Save();
    }

    /// <inheritdoc />
    public IReadOnlyList<Prize> LoadOrCreatePrizes(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // 獎項檔允許不存在,自動補一份空白檔,不是錯誤情境
        if (!File.Exists(path))
        {
            CreateEmptyWorkbook(path, ExcelSchema.Prizes.SheetName, ExcelSchema.Prizes.Headers);
            return [];
        }

        using var workbook = new XLWorkbook(path);
        var sheet = FirstSheet(workbook, path);
        var header = ReadHeader(sheet);

        var orderColumn = RequireColumn(header, ExcelSchema.Prizes.Order, path);
        var nameColumn = RequireColumn(header, ExcelSchema.Prizes.Name, path);
        var quantityColumn = RequireColumn(header, ExcelSchema.Prizes.Quantity, path);

        var prizes = new List<Prize>();
        var lastRow = sheet.LastRowUsed()?.RowNumber() ?? HeaderRow;

        for (var rowNumber = FirstDataRow; rowNumber <= lastRow; rowNumber++)
        {
            var row = sheet.Row(rowNumber);
            if (row.IsEmpty())
            {
                continue;
            }

            var name = row.Cell(nameColumn).GetString().Trim();
            if (name.Length == 0)
            {
                throw new InvalidDataException(
                    $"獎項清單第 {rowNumber} 列缺少「{ExcelSchema.Prizes.Name}」。檔案:{path}");
            }

            prizes.Add(new Prize
            {
                Name = name,
                Order = ReadInt(row, orderColumn, ExcelSchema.Prizes.Order, rowNumber, path),
                Quantity = ReadInt(row, quantityColumn, ExcelSchema.Prizes.Quantity, rowNumber, path),
                IsBonusRound = ReadBool(row, header, ExcelSchema.Prizes.IsBonusRound, rowNumber, path),
                IsCompleted = ReadBool(row, header, ExcelSchema.Prizes.IsCompleted, rowNumber, path),
                ExcludeMainWinners = ReadBool(row, header, ExcelSchema.Prizes.ExcludeMainWinners, rowNumber, path),
            });
        }

        return prizes;
    }

    /// <inheritdoc />
    public void SavePrizeList(string path, IEnumerable<Prize> prizes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(prizes);

        EnsureDirectory(path);

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(ExcelSchema.Prizes.SheetName);
        WriteHeader(sheet, ExcelSchema.Prizes.Headers);

        var rowNumber = FirstDataRow;
        foreach (var prize in prizes.OrderBy(p => p.Order))
        {
            var row = sheet.Row(rowNumber++);
            row.Cell(1).Value = prize.Order;
            row.Cell(2).Value = prize.Name;
            row.Cell(3).Value = prize.Quantity;
            row.Cell(4).Value = ToYesNo(prize.IsBonusRound);
            row.Cell(5).Value = ToYesNo(prize.IsCompleted);
            row.Cell(6).Value = ToYesNo(prize.ExcludeMainWinners);
        }

        workbook.SaveAs(path);
    }

    /// <inheritdoc />
    public void ExportWinnerList(string path, Prize prize, IEnumerable<Participant> winners)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(prize);
        ArgumentNullException.ThrowIfNull(winners);

        EnsureDirectory(path);

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(ToSafeSheetName(prize.Name));
        WriteHeader(sheet, ExcelSchema.Winners.Headers);

        var rowNumber = FirstDataRow;
        foreach (var winner in winners)
        {
            var row = sheet.Row(rowNumber++);
            row.Cell(1).Value = prize.Name;
            row.Cell(2).Value = winner.Department;
            row.Cell(3).Value = winner.Name;

            // 簽收欄刻意留白,現場直接印這份 Excel 就能當簽收名冊
            row.Cell(4).Value = string.Empty;
            row.Height = SignatureRowHeight;
        }

        ApplySignatureSheetStyle(sheet, rowNumber - 1);
        workbook.SaveAs(path);
    }

    /// <inheritdoc />
    public void EnsureWinnerMasterFileExists(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (File.Exists(path))
        {
            return;
        }

        CreateEmptyWorkbook(path, ExcelSchema.Winners.MasterSheetName, ExcelSchema.Winners.Headers);
    }

    // ---------- 共用 ----------

    private static void CreateEmptyWorkbook(string path, string sheetName, string[] headers)
    {
        EnsureDirectory(path);

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(sheetName);
        WriteHeader(sheet, headers);
        workbook.SaveAs(path);
    }

    /// <summary>
    /// 把中獎名單排成可以直接列印的簽收名冊:全表加框線、簽收欄加寬、內容垂直置中,
    /// 並讓標題列在每一頁重複出現 —— 中獎人數多到分頁時,第二頁才看得出哪一欄要簽名。
    /// </summary>
    private static void ApplySignatureSheetStyle(IXLWorksheet sheet, int lastRow)
    {
        var columnCount = ExcelSchema.Winners.Headers.Length;
        var signatureColumn = Array.IndexOf(ExcelSchema.Winners.Headers, ExcelSchema.Winners.Signature) + 1;

        sheet.Column(signatureColumn).Width = SignatureColumnWidth;

        var table = sheet.Range(HeaderRow, 1, Math.Max(lastRow, HeaderRow), columnCount);
        table.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        table.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        table.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;

        sheet.SheetView.FreezeRows(HeaderRow);
        sheet.PageSetup.PaperSize = XLPaperSize.A4Paper;
        sheet.PageSetup.PageOrientation = XLPageOrientation.Portrait;
        sheet.PageSetup.SetRowsToRepeatAtTop(HeaderRow, HeaderRow);
    }

    private static void WriteHeader(IXLWorksheet sheet, string[] headers)
    {
        for (var i = 0; i < headers.Length; i++)
        {
            var cell = sheet.Cell(HeaderRow, i + 1);
            cell.Value = headers[i];
            cell.Style.Font.Bold = true;
            sheet.Column(i + 1).Width = 16;
        }
    }

    private static void EnsureDirectory(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private static IXLWorksheet FirstSheet(XLWorkbook workbook, string path) =>
        workbook.Worksheets.FirstOrDefault()
        ?? throw new InvalidDataException($"檔案裡沒有任何工作表。檔案:{path}");

    /// <summary>讀取第一列作為欄名 → 欄索引的對應表。</summary>
    private static Dictionary<string, int> ReadHeader(IXLWorksheet sheet)
    {
        var header = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var cell in sheet.Row(HeaderRow).CellsUsed())
        {
            var name = cell.GetString().Trim();
            if (name.Length > 0)
            {
                // 欄名重複時以第一次出現者為準
                header.TryAdd(name, cell.Address.ColumnNumber);
            }
        }

        return header;
    }

    /// <summary>
    /// 取得欄位索引;欄位不存在時在最後一欄之後新增一欄,並回傳新欄的索引。
    /// 現場的名單檔原本沒有狀態欄,第一次回寫就是靠這裡補上。
    /// </summary>
    private static int EnsureColumn(IXLWorksheet sheet, Dictionary<string, int> header, string columnName)
    {
        if (header.TryGetValue(columnName, out var existing))
        {
            return existing;
        }

        var lastUsed = Math.Max(
            header.Values.DefaultIfEmpty(0).Max(),
            sheet.LastColumnUsed()?.ColumnNumber() ?? 0);

        var column = lastUsed + 1;
        var cell = sheet.Cell(HeaderRow, column);
        cell.Value = columnName;
        cell.Style.Font.Bold = true;
        sheet.Column(column).Width = 16;

        header[columnName] = column;
        return column;
    }

    private static int RequireColumn(Dictionary<string, int> header, string columnName, string path) =>
        header.TryGetValue(columnName, out var column)
            ? column
            : throw new InvalidDataException($"檔案缺少必要欄位「{columnName}」。檔案:{path}");

    /// <summary>狀態欄不存在或儲存格空白時,一律視為未抽(N)。</summary>
    private static char ReadStatus(
        IXLRow row, Dictionary<string, int> header, string columnName, int rowNumber, string path)
    {
        if (!header.TryGetValue(columnName, out var column))
        {
            return DrawStatus.NotDrawn;
        }

        var raw = row.Cell(column).GetString().Trim();
        if (raw.Length == 0)
        {
            return DrawStatus.NotDrawn;
        }

        var status = char.ToUpperInvariant(raw[0]);
        if (raw.Length > 1 || !DrawStatus.IsDefined(status))
        {
            throw new InvalidDataException(
                $"第 {rowNumber} 列的「{columnName}」值「{raw}」不是合法狀態,只允許 " +
                $"{DrawStatus.NotDrawn}(未抽)、{DrawStatus.Won}(抽中)、{DrawStatus.Cancelled}(取消)。檔案:{path}");
        }

        return status;
    }

    private static int ReadInt(IXLRow row, int column, string columnName, int rowNumber, string path)
    {
        var raw = row.Cell(column).GetString().Trim();
        if (!int.TryParse(raw, out var value))
        {
            throw new InvalidDataException(
                $"第 {rowNumber} 列的「{columnName}」值「{raw}」不是整數。檔案:{path}");
        }

        return value;
    }

    /// <summary>布林欄不存在或空白時視為「否」。除了「是/否」也寬容接受常見的其他寫法。</summary>
    private static bool ReadBool(
        IXLRow row, Dictionary<string, int> header, string columnName, int rowNumber, string path)
    {
        if (!header.TryGetValue(columnName, out var column))
        {
            return false;
        }

        var raw = row.Cell(column).GetString().Trim();
        if (raw.Length == 0)
        {
            return false;
        }

        return raw.ToUpperInvariant() switch
        {
            ExcelSchema.Yes or "TRUE" or "Y" or "1" => true,
            ExcelSchema.No or "FALSE" or "N" or "0" => false,
            _ => throw new InvalidDataException(
                $"第 {rowNumber} 列的「{columnName}」值「{raw}」不是「{ExcelSchema.Yes}」或「{ExcelSchema.No}」。檔案:{path}"),
        };
    }

    private static string ToYesNo(bool value) => value ? ExcelSchema.Yes : ExcelSchema.No;

    /// <summary>Excel 工作表名稱不得含特殊字元且長度上限 31,獎項名稱需先清理過才能當工作表名。</summary>
    private static string ToSafeSheetName(string prizeName)
    {
        var cleaned = new string([.. prizeName.Where(c => !InvalidSheetNameChars.Contains(c))]).Trim();

        if (cleaned.Length == 0)
        {
            return ExcelSchema.Winners.FallbackSheetName;
        }

        return cleaned.Length > 31 ? cleaned[..31] : cleaned;
    }
}
