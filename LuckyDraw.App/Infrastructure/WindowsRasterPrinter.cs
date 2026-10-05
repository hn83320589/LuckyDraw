using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using LuckyDraw.Core.Services;

namespace LuckyDraw.App.Infrastructure;

/// <summary>
/// 把每一頁的點陣圖直接送到 Windows 印表機。
/// </summary>
/// <remarks>
/// <para>
/// 刻意不走「用 PDF 檢視器列印」那條路。Windows 上的 .pdf 關聯很不可靠 ——
/// 例如 Edge 註冊的 MSEdgePDF 只有 open / runas 兩個動詞,根本沒有 print,
/// 送印會直接失敗並丟出「沒有任何應用程式與此操作的指定檔案有關聯」。
/// 直接畫點陣圖到印表機的 Graphics 上,只需要一台有效的印表機,不依賴任何第三方軟體。
/// </para>
/// <para>
/// 這裡拋出的任何例外都會被 <see cref="PrintService"/> 接住轉成警告,不會中斷抽獎。
/// </para>
/// </remarks>
public sealed class WindowsRasterPrinter(string? printerName = null) : IDocumentPrinter
{
    /// <summary>列印到檔案時使用(供測試驗證整條列印管線)。</summary>
    public string? PrintToFilePath { get; init; }

    public void Print(PrintableDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.PageImageFilePaths.Count == 0)
        {
            throw new InvalidOperationException("沒有任何可列印的頁面。");
        }

        using var printDocument = new PrintDocument();
        printDocument.DocumentName = Path.GetFileNameWithoutExtension(document.PdfFilePath);

        if (!string.IsNullOrWhiteSpace(printerName))
        {
            printDocument.PrinterSettings.PrinterName = printerName;
        }

        if (!printDocument.PrinterSettings.IsValid)
        {
            throw new InvalidOperationException(
                $"找不到可用的印表機「{printDocument.PrinterSettings.PrinterName}」。" +
                "請確認這台電腦已設定預設印表機。");
        }

        if (!string.IsNullOrWhiteSpace(PrintToFilePath))
        {
            printDocument.PrinterSettings.PrintToFile = true;
            printDocument.PrinterSettings.PrintFileName = PrintToFilePath;
        }

        // 頁面本身已經含有 2cm 邊界,這裡不要再疊一層印表機邊界
        printDocument.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
        printDocument.OriginAtMargins = false;

        var pageIndex = 0;

        printDocument.PrintPage += (_, e) =>
        {
            using var pageImage = Image.FromFile(document.PageImageFilePaths[pageIndex]);
            e.Graphics?.DrawImage(pageImage, e.PageBounds);

            pageIndex++;
            e.HasMorePages = pageIndex < document.PageImageFilePaths.Count;
        };

        printDocument.Print();
    }
}
