using LuckyDraw.Core.Models;
using LuckyDraw.Core.Services;

namespace LuckyDraw.Core.Tests;

public sealed class PrintServiceTests : IDisposable
{
    private readonly string _directory;
    private readonly AppPaths _paths;

    public PrintServiceTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "LuckyDrawPrintTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _paths = new AppPaths(_directory);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    /// <summary>記錄被送印的文件,可指定拋出例外來模擬印表機異常。</summary>
    private sealed class FakePrinter : IDocumentPrinter
    {
        public List<PrintableDocument> PrintedDocuments { get; } = [];

        /// <summary>送印當下每一頁的圖檔是否真的存在(暫存檔會在列印後被刪掉)。</summary>
        public List<bool> PageImagesExistedAtPrintTime { get; } = [];

        public Exception? ThrowOnPrint { get; set; }

        public List<string> PrintedFiles => [.. PrintedDocuments.Select(d => d.PdfFilePath)];

        public void Print(PrintableDocument document)
        {
            PrintedDocuments.Add(document);
            PageImagesExistedAtPrintTime.Add(
                document.PageImageFilePaths.Count > 0 && document.PageImageFilePaths.All(File.Exists));

            if (ThrowOnPrint is not null)
            {
                throw ThrowOnPrint;
            }
        }
    }

    private static Prize Prize(string name = "三獎", int order = 3) =>
        new() { Name = name, Order = order, Quantity = 2 };

    private static List<Participant> Winners() =>
    [
        new() { Name = "王小明", Department = "業務部" },
        new() { Name = "陳美玲(值班)", Department = "資訊部" },
    ];

    // ---------- 開關 ----------

    [Fact]
    public void IsPrintEnabled_預設為關閉()
    {
        var service = new PrintService(new FakePrinter(), _paths);

        Assert.False(service.IsPrintEnabled);
    }

    [Fact]
    public void 開關關閉時_直接略過_不產生PDF也不送印()
    {
        var printer = new FakePrinter();
        var service = new PrintService(printer, _paths) { IsPrintEnabled = false };

        var warnings = service.TryPrintIfEnabled(Prize(), Winners());

        Assert.Empty(warnings);
        Assert.Empty(printer.PrintedFiles);
        Assert.False(Directory.Exists(_paths.PrintDirectory));
    }

    [Fact]
    public void 開關開啟時_產生PDF並送印()
    {
        var printer = new FakePrinter();
        var service = new PrintService(printer, _paths) { IsPrintEnabled = true };
        var prize = Prize("三獎", order: 3);

        var warnings = service.TryPrintIfEnabled(prize, Winners());

        Assert.Empty(warnings);

        var expectedPath = _paths.WinnerPdfFileFor(prize);
        Assert.Equal(expectedPath, Assert.Single(printer.PrintedFiles));
        Assert.True(File.Exists(expectedPath));
        Assert.True(new FileInfo(expectedPath).Length > 0, "PDF 不應該是空檔");
        Assert.EndsWith("03_三獎_中獎名單.pdf", expectedPath);
    }

    [Fact]
    public void 開關開啟_單一中獎者也能產生PDF()
    {
        var printer = new FakePrinter();
        var service = new PrintService(printer, _paths) { IsPrintEnabled = true };

        var warnings = service.TryPrintIfEnabled(
            Prize("頭獎", order: 1), [new Participant { Name = "王小明", Department = "業務部" }]);

        Assert.Empty(warnings);
        Assert.True(File.Exists(Assert.Single(printer.PrintedFiles)));
    }

    [Fact]
    public void 開關開啟_中獎者沒有部門也能產生PDF()
    {
        var printer = new FakePrinter();
        var service = new PrintService(printer, _paths) { IsPrintEnabled = true };

        var warnings = service.TryPrintIfEnabled(Prize(), [new Participant { Name = "王小明" }]);

        Assert.Empty(warnings);
        Assert.True(File.Exists(Assert.Single(printer.PrintedFiles)));
    }

    [Fact]
    public void 開關開啟_人數很多時分頁不會出錯()
    {
        var printer = new FakePrinter();
        var service = new PrintService(printer, _paths) { IsPrintEnabled = true };
        var manyWinners = TestData.Participants(120);

        var warnings = service.TryPrintIfEnabled(Prize("大獎", order: 9), manyWinners);

        Assert.Empty(warnings);
        Assert.True(new FileInfo(Assert.Single(printer.PrintedFiles)).Length > 0);
    }

    // ---------- 印表機異常:絕不中斷流程 ----------

    [Fact]
    public void 印表機不存在_只回報警告_不拋出例外()
    {
        var printer = new FakePrinter
        {
            ThrowOnPrint = new InvalidOperationException("找不到預設印表機"),
        };
        var service = new PrintService(printer, _paths) { IsPrintEnabled = true };

        var warnings = service.TryPrintIfEnabled(Prize(), Winners());

        var warning = Assert.Single(warnings);
        Assert.Contains("列印失敗", warning);
        Assert.Contains("不影響抽獎流程", warning);
        Assert.Contains("找不到預設印表機", warning);
    }

    [Theory]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(UnauthorizedAccessException))]
    [InlineData(typeof(TimeoutException))]
    public void 各種印表機錯誤_一律轉成警告而非例外(Type exceptionType)
    {
        var printer = new FakePrinter
        {
            ThrowOnPrint = (Exception)Activator.CreateInstance(exceptionType, "印表機掛了")!,
        };
        var service = new PrintService(printer, _paths) { IsPrintEnabled = true };

        var warnings = service.TryPrintIfEnabled(Prize(), Winners());

        Assert.Single(warnings);
    }

    [Fact]
    public void PDF產生失敗_也只回報警告()
    {
        // 把「列印」資料夾的位置換成一個已經存在的檔案,讓 Directory.CreateDirectory 失敗
        var blocker = Path.Combine(_directory, "列印");
        File.WriteAllText(blocker, "我是一個檔案,不是資料夾");

        var printer = new FakePrinter();
        var service = new PrintService(printer, _paths) { IsPrintEnabled = true };

        var warnings = service.TryPrintIfEnabled(Prize(), Winners());

        Assert.Single(warnings);
        Assert.Contains("列印失敗", warnings[0]);
        Assert.Empty(printer.PrintedFiles);
    }

    [Fact]
    public void 列印失敗後_下一個獎項仍然可以正常列印()
    {
        var printer = new FakePrinter { ThrowOnPrint = new IOException("紙匣沒紙") };
        var service = new PrintService(printer, _paths) { IsPrintEnabled = true };

        Assert.Single(service.TryPrintIfEnabled(Prize("三獎", 3), Winners()));

        // 現場換好紙之後
        printer.ThrowOnPrint = null;

        Assert.Empty(service.TryPrintIfEnabled(Prize("二獎", 4), Winners()));
        Assert.Equal(2, printer.PrintedFiles.Count);
    }

    // ---------- 送印的內容:PDF + 每頁點陣圖 ----------

    [Fact]
    public void 送印時同時提供PDF與每頁的點陣圖()
    {
        var printer = new FakePrinter();
        var service = new PrintService(printer, _paths) { IsPrintEnabled = true };

        service.TryPrintIfEnabled(Prize(), Winners());

        var document = Assert.Single(printer.PrintedDocuments);
        Assert.True(File.Exists(document.PdfFilePath), "PDF 應該留檔備查");

        // 送印當下每一頁的圖都必須真的存在,否則印表機拿到的是空氣
        Assert.NotEmpty(document.PageImageFilePaths);
        Assert.True(printer.PageImagesExistedAtPrintTime[0], "送印時圖檔必須存在");
    }

    [Fact]
    public void 列印結束後_暫存的點陣圖會被清掉_但PDF留著()
    {
        var printer = new FakePrinter();
        var service = new PrintService(printer, _paths) { IsPrintEnabled = true };
        var prize = Prize();

        service.TryPrintIfEnabled(prize, Winners());

        var document = Assert.Single(printer.PrintedDocuments);

        // PDF 留在「列印」資料夾,現場可以拿它補印
        Assert.True(File.Exists(_paths.WinnerPdfFileFor(prize)));

        // 點陣圖只是過程產物,不該留在硬碟上
        Assert.All(document.PageImageFilePaths, p => Assert.False(File.Exists(p)));
    }

    [Fact]
    public void 人數多到分頁時_每一頁都會被送印()
    {
        var printer = new FakePrinter();
        var service = new PrintService(printer, _paths) { IsPrintEnabled = true };

        // 一頁大約放得下 20 幾筆,120 筆必定分頁
        service.TryPrintIfEnabled(Prize("大獎", 9), TestData.Participants(120));

        var document = Assert.Single(printer.PrintedDocuments);
        Assert.True(document.PageImageFilePaths.Count > 1,
            $"120 人應該分成多頁,實際只有 {document.PageImageFilePaths.Count} 頁");
    }

    [Fact]
    public void 印表機在列印途中失敗_暫存圖檔仍會被清掉()
    {
        var printer = new FakePrinter { ThrowOnPrint = new IOException("印到一半沒紙了") };
        var service = new PrintService(printer, _paths) { IsPrintEnabled = true };

        Assert.Single(service.TryPrintIfEnabled(Prize(), Winners()));

        var document = Assert.Single(printer.PrintedDocuments);
        Assert.All(document.PageImageFilePaths, p => Assert.False(File.Exists(p)));
    }
}
