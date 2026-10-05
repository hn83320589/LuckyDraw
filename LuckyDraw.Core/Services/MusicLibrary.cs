namespace LuckyDraw.Core.Services;

/// <summary>
/// 決定「要播哪個檔案」的規則。只看檔名,不碰任何播放器 —— 實際播放在 App 專案。
/// </summary>
/// <remarks>
/// 檔名固定為 01~99 的兩位數,現場換音樂只要把新檔案改成對應編號覆蓋即可,
/// 不需要改任何設定。不符合命名的檔案一律忽略,所以資料夾裡放說明文字檔也沒關係。
/// </remarks>
public static class MusicLibrary
{
    /// <summary>
    /// 支援的格式,依同編號時的優先序排列。都是 Windows 內建就能播的格式,不需要額外安裝解碼器。
    /// </summary>
    public static readonly IReadOnlyList<string> SupportedExtensions = [".mp3", ".wav", ".wma", ".m4a"];

    /// <summary>資料夾裡所有可播的檔案,依編號排序。資料夾不存在時回傳空清單。</summary>
    public static IReadOnlyList<string> FindTracks(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return [.. Directory.EnumerateFiles(directory)
            .Where(path => SortKey(path) is not null)
            .OrderBy(path => SortKey(path)!.Value)];
    }

    /// <summary>編號最小的檔案;沒有可播的檔案時回傳 null,代表不播放。</summary>
    public static string? FirstTrack(string directory) => FindTracks(directory).FirstOrDefault();

    /// <summary>
    /// <paramref name="current"/> 之後該播哪一首:排序在它之後的第一首,播完最後一首回到第一首。
    /// </summary>
    /// <remarks>
    /// 用「排序位置」而不是清單索引來找下一首,所以呼叫端每首播完重新掃描資料夾時,
    /// 就算現場剛好刪掉正在播的那首、或插入新的編號,也能接到正確的下一首。
    /// </remarks>
    /// <param name="tracks"><see cref="FindTracks"/> 的結果。</param>
    /// <param name="current">剛播完的檔案;還沒播過任何一首時傳 null。</param>
    /// <returns>下一首的路徑;沒有任何檔案時回傳 null。</returns>
    public static string? NextTrack(IReadOnlyList<string> tracks, string? current)
    {
        if (tracks.Count == 0)
        {
            return null;
        }

        var currentKey = current is null ? null : SortKey(current);
        if (currentKey is null)
        {
            return tracks[0];
        }

        return tracks.FirstOrDefault(track => SortKey(track)!.Value.CompareTo(currentKey.Value) > 0) ?? tracks[0];
    }

    /// <summary>建立背景音樂與得獎音效資料夾,讓現場知道音樂要放哪裡。已存在時不動裡面的檔案。</summary>
    public static void EnsureDirectories(AppPaths paths)
    {
        Directory.CreateDirectory(paths.BackgroundMusicDirectory);
        Directory.CreateDirectory(paths.WinningSoundDirectory);
    }

    /// <summary>(編號, 格式優先序);檔名不符合規則時回傳 null。</summary>
    private static (int Number, int Format)? SortKey(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (name.Length != 2 || !name.All(char.IsAsciiDigit))
        {
            return null;
        }

        var number = int.Parse(name);
        var format = IndexOfExtension(Path.GetExtension(path));
        return number is >= 1 and <= 99 && format >= 0 ? (number, format) : null;
    }

    private static int IndexOfExtension(string extension)
    {
        for (var i = 0; i < SupportedExtensions.Count; i++)
        {
            if (string.Equals(SupportedExtensions[i], extension, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }
}
