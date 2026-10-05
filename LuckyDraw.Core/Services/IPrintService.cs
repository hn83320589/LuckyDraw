using LuckyDraw.Core.Models;

namespace LuckyDraw.Core.Services;

/// <summary>
/// 中獎名單列印。列印是錦上添花,中獎名單 Excel 的正確產生才是唯一不可退讓的底線。
/// </summary>
public interface IPrintService
{
    /// <summary>預設關閉,現場視需求開啟。</summary>
    bool IsPrintEnabled { get; set; }

    /// <summary>
    /// 呼叫端一律呼叫這個方法,<b>不要在呼叫端寫 if/else 判斷開關狀態</b>。
    /// 開關關閉時直接略過;開啟時嘗試列印,任何失敗都只回報警告,絕不拋出例外。
    /// </summary>
    /// <returns>需要讓現場知道的警告訊息。一切正常(含開關關閉)時為空清單。</returns>
    IReadOnlyList<string> TryPrintIfEnabled(Prize prize, IReadOnlyList<Participant> winners);
}

/// <summary>
/// 一份準備送印的文件。
/// </summary>
/// <param name="PdfFilePath">留檔備查、供事後補印用的 PDF。</param>
/// <param name="PageImageFilePaths">
/// 每一頁的點陣圖,依序排列。
/// 之所以連圖片一起給,是因為 Windows 上「透過 PDF 應用程式列印」並不可靠 ——
/// 有些 PDF 檢視器(例如 Edge)根本沒有註冊 print 動詞,送印會直接失敗。
/// 直接把點陣圖送到印表機就不需要依賴任何第三方應用程式。
/// </param>
public sealed record PrintableDocument(string PdfFilePath, IReadOnlyList<string> PageImageFilePaths);

/// <summary>
/// 把準備好的文件送到印表機。抽成 interface 是為了讓「印表機不存在」這種情境可以測試,
/// 也讓 Core 不必依賴任何平台專屬的列印 API。
/// </summary>
public interface IDocumentPrinter
{
    void Print(PrintableDocument document);
}
