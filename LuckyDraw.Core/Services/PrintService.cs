using LuckyDraw.Core.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace LuckyDraw.Core.Services;

/// <summary>
/// 以 QuestPDF 產生中獎名單 PDF 並送印。
/// </summary>
/// <remarks>
/// <para>
/// 這個 Service 的核心原則:<b>列印永遠不能中斷抽獎流程</b>。
/// 不論是 PDF 產不出來、印表機不存在、還是列印程序啟動失敗,一律吞下例外、回報警告,
/// 讓確認流程繼續把中獎名單 Excel 與獎項清單寫完。
/// </para>
/// </remarks>
public sealed class PrintService : IPrintService
{
    private readonly IDocumentPrinter _printer;
    private readonly AppPaths _paths;

    /// <summary>送印用的點陣圖解析度。200 DPI 的 A4 約 1654×2339,文字清晰又不會太肥。</summary>
    private const int PrintRasterDpi = 200;

    static PrintService()
    {
        QuestPDF.Settings.License = LicenseType.Community;

        // 現場的 Windows 有微軟正黑體,但開發/測試機(macOS、CI)不一定有中文字型。
        // 預設的字形檢查會在缺字時直接拋例外 —— 那等於讓字型問題有機會中斷抽獎,不可接受。
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;
    }

    public PrintService(IDocumentPrinter printer, AppPaths paths)
    {
        _printer = printer ?? throw new ArgumentNullException(nameof(printer));
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    /// <inheritdoc />
    public bool IsPrintEnabled { get; set; }

    /// <inheritdoc />
    public IReadOnlyList<string> TryPrintIfEnabled(Prize prize, IReadOnlyList<Participant> winners)
    {
        ArgumentNullException.ThrowIfNull(prize);
        ArgumentNullException.ThrowIfNull(winners);

        if (!IsPrintEnabled)
        {
            return [];
        }

        // 送印用的點陣圖只是過程產物,印完就刪,不要留在現場的資料夾裡
        var imageDirectory = Path.Combine(
            Path.GetTempPath(), "LuckyDrawPrint", Guid.NewGuid().ToString("N"));

        try
        {
            var pdfPath = _paths.WinnerPdfFileFor(prize);
            Directory.CreateDirectory(_paths.PrintDirectory);
            Directory.CreateDirectory(imageDirectory);

            var document = CreateWinnerListDocument(prize, winners, DateTime.Now);

            // PDF 留檔備查(現場想補印時直接拿它),點陣圖則是實際送印的內容
            document.GeneratePdf(pdfPath);
            var pageImages = RenderPageImages(document, imageDirectory);

            _printer.Print(new PrintableDocument(pdfPath, pageImages));

            return [];
        }
        catch (Exception ex)
        {
            // 絕不讓例外往上拋。中獎名單 Excel 已經(或即將)產生,列印失敗不該讓現場停下來。
            return [$"列印失敗(不影響抽獎流程,中獎名單 Excel 仍會正常產生):{ex.Message}"];
        }
        finally
        {
            TryDeleteDirectory(imageDirectory);
        }
    }

    /// <summary>把文件逐頁轉成 PNG,回傳依序排列的檔案路徑。</summary>
    private static List<string> RenderPageImages(IDocument document, string imageDirectory)
    {
        var settings = new ImageGenerationSettings
        {
            ImageFormat = ImageFormat.Png,
            RasterDpi = PrintRasterDpi,
        };

        var pageImages = new List<string>();
        var pageNumber = 0;

        foreach (var imageBytes in document.GenerateImages(settings))
        {
            var imagePath = Path.Combine(imageDirectory, $"page{++pageNumber}.png");
            File.WriteAllBytes(imagePath, imageBytes);
            pageImages.Add(imagePath);
        }

        return pageImages;
    }

    /// <summary>清暫存檔失敗不該連累列印結果,更不該影響抽獎。</summary>
    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception)
        {
            // 暫存檔留著就留著,Windows 遲早會清掉
        }
    }

    /// <summary>
    /// 建立單一獎項的中獎名單文件,含給中獎者現場簽名的簽核欄位。
    /// 公開出來是為了讓排版可以被單獨檢視與驗證,不必真的送印。
    /// </summary>
    public static IDocument CreateWinnerListDocument(
        Prize prize, IReadOnlyList<Participant> winners, DateTime printedAt)
    {
        ArgumentNullException.ThrowIfNull(prize);
        ArgumentNullException.ThrowIfNull(winners);

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2, Unit.Centimetre);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontSize(11).FontFamily("Microsoft JhengHei"));

                page.Header().Column(header =>
                {
                    header.Item().AlignCenter().Text(prize.Name).FontSize(24).Bold();
                    header.Item().AlignCenter().PaddingTop(4).Text("中獎名單 / 領獎簽收單").FontSize(13);
                    header.Item().PaddingTop(10).Text(text =>
                    {
                        text.Span("中獎人數:").SemiBold();
                        text.Span($" {winners.Count} 位          ");
                        text.Span("列印時間:").SemiBold();
                        text.Span($" {printedAt:yyyy/MM/dd HH:mm}");
                    });
                });

                page.Content().PaddingVertical(12).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(40);   // 序號
                        columns.RelativeColumn(2);    // 部門
                        columns.RelativeColumn(2);    // 姓名
                        columns.RelativeColumn(3);    // 簽名
                    });

                    table.Header(header =>
                    {
                        header.Cell().Element(Cell).Text("序號");
                        header.Cell().Element(Cell).Text("單位");
                        header.Cell().Element(Cell).Text("姓名");
                        header.Cell().Element(Cell).Text("簽名");
                    });

                    for (var i = 0; i < winners.Count; i++)
                    {
                        var winner = winners[i];

                        table.Cell().Element(Cell).Text($"{i + 1}");
                        table.Cell().Element(Cell).Text(winner.Department);
                        table.Cell().Element(Cell).Text(winner.Name);

                        // 簽核欄位刻意留白且拉高,給中獎者現場簽名
                        table.Cell().Element(Cell).MinHeight(36).Text(string.Empty);
                    }
                });

                page.Footer().AlignCenter().Text(text =>
                {
                    text.Span("第 ");
                    text.CurrentPageNumber();
                    text.Span(" 頁,共 ");
                    text.TotalPages();
                    text.Span(" 頁");
                });
            });
        });

        // 一般的表格格線,標題列與內容列一視同仁。
        // 邊框畫在 Padding 之前,否則線會跑進格子內側、把文字壓住。
        static IContainer Cell(IContainer container) =>
            container.Border(1).BorderColor(Colors.Grey.Medium).Padding(6).AlignMiddle();
    }
}
