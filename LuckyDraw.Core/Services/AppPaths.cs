using LuckyDraw.Core.Models;

namespace LuckyDraw.Core.Services;

/// <summary>
/// 現場檔案的位置。純路徑組合,不含任何 UI 相依,所以放在 Core 讓 DrawFlowService 也能用。
/// </summary>
/// <remarks>
/// 資料夾一律叫 <c>Data</c>,位置由 <see cref="ResolveDataDirectory"/> 決定:
/// 開發時固定落在專案根目錄(跟 .sln 同層),不會躲在 bin 深處找不到;
/// 發布之後則落在 exe 旁邊,整個資料夾複製到現場電腦就能跑。
/// </remarks>
public sealed class AppPaths(string rootDirectory)
{
    /// <summary>啟動參數:強制指定資料夾位置。</summary>
    public const string DataDirectoryArgument = "--data";

    /// <summary>資料夾名稱。</summary>
    public const string DataDirectoryName = "Data";

    public string RootDirectory { get; } = rootDirectory;

    /// <summary>必要檔案。不存在時系統阻擋啟動。</summary>
    public string ParticipantsFile => Path.Combine(RootDirectory, "摸彩名單.xlsx");

    /// <summary>允許不存在,系統自動產生空白檔。</summary>
    public string PrizesFile => Path.Combine(RootDirectory, "獎項清單.xlsx");

    /// <summary>允許不存在,系統自動產生空白檔。</summary>
    public string WinnerMasterFile => Path.Combine(RootDirectory, "中獎總表.xlsx");

    /// <summary>現場設定檔(螢幕模式覆寫)。允許不存在,自動產生預設值。</summary>
    public string SettingsFile => Path.Combine(RootDirectory, "設定.ini");

    /// <summary>每個獎項一份中獎名單,統一放這個子資料夾。</summary>
    public string WinnerListDirectory => Path.Combine(RootDirectory, "中獎名單");

    /// <summary>列印用的 PDF,統一放這個子資料夾。</summary>
    public string PrintDirectory => Path.Combine(RootDirectory, "列印");

    /// <summary>背景音樂,檔名 01~99 依序輪播。資料夾是空的就不播。</summary>
    public string BackgroundMusicDirectory => Path.Combine(RootDirectory, "背景音樂");

    /// <summary>得獎音效,只播編號最小的一個。資料夾是空的就不播。</summary>
    public string WinningSoundDirectory => Path.Combine(RootDirectory, "得獎音效");

    /// <summary>解析資料夾位置並確保它存在。</summary>
    public static AppPaths Resolve(IReadOnlyList<string> args)
    {
        var directory = ResolveDataDirectory(AppContext.BaseDirectory, args);
        Directory.CreateDirectory(directory);

        return new AppPaths(directory);
    }

    /// <summary>
    /// 決定資料夾在哪裡。優先順序:
    /// <list type="number">
    ///   <item>啟動參數 <c>--data &lt;資料夾&gt;</c></item>
    ///   <item>執行檔旁邊已經有 <c>Data</c> 資料夾,就用它(發布之後的情境)</item>
    ///   <item>從執行檔往上找到 .sln 所在的專案根目錄,用其下的 <c>Data</c>(開發情境)</item>
    ///   <item>都找不到就用執行檔旁邊的 <c>Data</c></item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// 「執行檔旁的 Data」必須排在「往上找 .sln」之前。否則把發布結果放在專案資料夾底下時
    /// (例如 LuckyDraw\publish\),往上會找到專案的 .sln,資料就寫進專案的 Data\ 而不是 exe 旁邊,
    /// 整包複製到現場電腦之後就變成空的。發布產物本來就該帶著自己的 Data\。
    /// </remarks>
    public static string ResolveDataDirectory(string baseDirectory, IReadOnlyList<string> args)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        ArgumentNullException.ThrowIfNull(args);

        var explicitDirectory = ReadDataArgument(args);
        if (explicitDirectory is not null)
        {
            return Path.GetFullPath(explicitDirectory);
        }

        var besideExecutable = Path.Combine(baseDirectory, DataDirectoryName);
        if (Directory.Exists(besideExecutable))
        {
            return besideExecutable;
        }

        var solutionRoot = FindSolutionRoot(baseDirectory);

        return solutionRoot is null
            ? besideExecutable
            : Path.Combine(solutionRoot, DataDirectoryName);
    }

    private static string? ReadDataArgument(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i], DataDirectoryArgument, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    /// <summary>從執行檔位置往上找到含有 .sln 的資料夾。發布之後找不到,回傳 <c>null</c>。</summary>
    private static string? FindSolutionRoot(string baseDirectory)
    {
        var directory = new DirectoryInfo(baseDirectory);

        while (directory is not null)
        {
            if (directory.EnumerateFiles("*.sln").Any())
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return null;
    }

    /// <summary>單一獎項的中獎名單檔案路徑,例如「中獎名單/03_三獎_中獎名單.xlsx」。</summary>
    public string WinnerListFileFor(Prize prize) =>
        Path.Combine(WinnerListDirectory, $"{FileStemFor(prize)}_中獎名單.xlsx");

    /// <summary>單一獎項的列印用 PDF 路徑,例如「列印/03_三獎_中獎名單.pdf」。</summary>
    public string WinnerPdfFileFor(Prize prize) =>
        Path.Combine(PrintDirectory, $"{FileStemFor(prize)}_中獎名單.pdf");

    private static string FileStemFor(Prize prize)
    {
        ArgumentNullException.ThrowIfNull(prize);

        var safeName = new string([.. prize.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c))]).Trim();
        if (safeName.Length == 0)
        {
            safeName = "獎項";
        }

        return $"{prize.Order:D2}_{safeName}";
    }
}
