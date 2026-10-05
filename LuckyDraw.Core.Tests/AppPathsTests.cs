using LuckyDraw.Core.Models;
using LuckyDraw.Core.Services;

namespace LuckyDraw.Core.Tests;

public sealed class AppPathsTests : IDisposable
{
    private readonly string _root;

    public AppPathsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "LuckyDrawPathTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // ---------- 資料夾位置的優先順序 ----------

    [Fact]
    public void ResolveDataDirectory_啟動參數優先於一切()
    {
        var custom = Path.Combine(_root, "現場資料");
        var baseDirectory = CreateSolutionTree();

        var resolved = AppPaths.ResolveDataDirectory(baseDirectory, ["--data", custom]);

        Assert.Equal(Path.GetFullPath(custom), resolved);
    }

    [Fact]
    public void ResolveDataDirectory_啟動參數不分大小寫()
    {
        var custom = Path.Combine(_root, "現場資料");

        var resolved = AppPaths.ResolveDataDirectory(_root, ["--DATA", custom]);

        Assert.Equal(Path.GetFullPath(custom), resolved);
    }

    [Fact]
    public void ResolveDataDirectory_開發情境_落在sln所在的專案根目錄()
    {
        // bin/Debug/net8.0-windows 往上三層才是 .sln 所在處
        var baseDirectory = CreateSolutionTree();

        var resolved = AppPaths.ResolveDataDirectory(baseDirectory, []);

        Assert.Equal(Path.Combine(_root, "Data"), resolved);
    }

    [Fact]
    public void ResolveDataDirectory_發布情境_找不到sln就落在執行檔旁邊()
    {
        // 發布出來的資料夾裡不會有 .sln
        var published = Path.Combine(_root, "published");
        Directory.CreateDirectory(published);

        var resolved = AppPaths.ResolveDataDirectory(published, []);

        Assert.Equal(Path.Combine(published, "Data"), resolved);
    }

    [Fact]
    public void ResolveDataDirectory_發布資料夾放在專案底下_仍然用執行檔旁的Data()
    {
        // 把發布結果放在專案資料夾裡(例如 LuckyDraw\publish\)。
        // 如果先往上找 .sln,資料就會寫進專案的 Data\ 而不是 exe 旁邊,
        // 整包複製到現場電腦之後會變成空的。
        File.WriteAllText(Path.Combine(_root, "LuckyDraw.sln"), string.Empty);

        var published = Path.Combine(_root, "publish");
        Directory.CreateDirectory(Path.Combine(published, "Data"));

        var resolved = AppPaths.ResolveDataDirectory(published, []);

        Assert.Equal(Path.Combine(published, "Data"), resolved);
        Assert.NotEqual(Path.Combine(_root, "Data"), resolved);
    }

    [Fact]
    public void ResolveDataDirectory_執行檔旁的Data優先於專案根目錄()
    {
        var baseDirectory = CreateSolutionTree();
        Directory.CreateDirectory(Path.Combine(baseDirectory, "Data"));

        var resolved = AppPaths.ResolveDataDirectory(baseDirectory, []);

        Assert.Equal(Path.Combine(baseDirectory, "Data"), resolved);
    }

    [Fact]
    public void ResolveDataDirectory_啟動參數仍然贏過執行檔旁的Data()
    {
        var custom = Path.Combine(_root, "現場資料");
        var published = Path.Combine(_root, "publish");
        Directory.CreateDirectory(Path.Combine(published, "Data"));

        var resolved = AppPaths.ResolveDataDirectory(published, ["--data", custom]);

        Assert.Equal(Path.GetFullPath(custom), resolved);
    }

    [Fact]
    public void ResolveDataDirectory_只有data但沒接資料夾_視為沒指定()
    {
        var published = Path.Combine(_root, "published");
        Directory.CreateDirectory(published);

        var resolved = AppPaths.ResolveDataDirectory(published, ["--data"]);

        Assert.Equal(Path.Combine(published, "Data"), resolved);
    }

    [Fact]
    public void ResolveDataDirectory_忽略其他啟動參數()
    {
        var published = Path.Combine(_root, "published");
        Directory.CreateDirectory(published);

        var resolved = AppPaths.ResolveDataDirectory(published, ["--single-screen"]);

        Assert.Equal(Path.Combine(published, "Data"), resolved);
    }

    // ---------- 各檔案的位置 ----------

    [Fact]
    public void 所有檔案都落在同一個資料夾底下()
    {
        var paths = new AppPaths(_root);

        Assert.Equal(Path.Combine(_root, "摸彩名單.xlsx"), paths.ParticipantsFile);
        Assert.Equal(Path.Combine(_root, "獎項清單.xlsx"), paths.PrizesFile);
        Assert.Equal(Path.Combine(_root, "中獎總表.xlsx"), paths.WinnerMasterFile);
        Assert.Equal(Path.Combine(_root, "設定.ini"), paths.SettingsFile);
        Assert.Equal(Path.Combine(_root, "中獎名單"), paths.WinnerListDirectory);
        Assert.Equal(Path.Combine(_root, "列印"), paths.PrintDirectory);
    }

    [Fact]
    public void 中獎名單與PDF共用同一組檔名前綴()
    {
        var paths = new AppPaths(_root);
        var prize = new Prize { Name = "三獎", Order = 3, Quantity = 1 };

        Assert.EndsWith("03_三獎_中獎名單.xlsx", paths.WinnerListFileFor(prize));
        Assert.EndsWith("03_三獎_中獎名單.pdf", paths.WinnerPdfFileFor(prize));
    }

    [Fact]
    public void 獎項名稱含檔名非法字元_自動清理()
    {
        var paths = new AppPaths(_root);
        var prize = new Prize { Name = "特別獎/限定", Order = 1, Quantity = 1 };

        Assert.EndsWith("01_特別獎限定_中獎名單.xlsx", paths.WinnerListFileFor(prize));
    }

    /// <summary>模擬開發時的目錄結構:根目錄有 .sln,執行檔在 bin/Debug/net8.0-windows。</summary>
    private string CreateSolutionTree()
    {
        File.WriteAllText(Path.Combine(_root, "LuckyDraw.sln"), string.Empty);

        var baseDirectory = Path.Combine(_root, "LuckyDraw.App", "bin", "Debug", "net8.0-windows");
        Directory.CreateDirectory(baseDirectory);

        return baseDirectory;
    }
}
