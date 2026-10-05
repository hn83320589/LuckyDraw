using LuckyDraw.Core.Services;

namespace LuckyDraw.Core.Tests;

public sealed class MusicLibraryTests : IDisposable
{
    private readonly string _root;

    public MusicLibraryTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "LuckyDrawMusicTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // ---------- 哪些檔案算數 ----------

    [Fact]
    public void FindTracks_只認01到99的兩位數檔名()
    {
        Touch("01.mp3", "99.mp3", "00.mp3", "1.mp3", "100.mp3", "001.mp3", "a1.mp3", "01a.mp3", "背景.mp3");

        Assert.Equal(["01.mp3", "99.mp3"], Names(MusicLibrary.FindTracks(_root)));
    }

    [Fact]
    public void FindTracks_只認支援的音訊格式且副檔名不分大小寫()
    {
        Touch("01.mp3", "02.WAV", "03.wma", "04.m4a", "05.txt", "06.mid", "07");

        Assert.Equal(["01.mp3", "02.WAV", "03.wma", "04.m4a"], Names(MusicLibrary.FindTracks(_root)));
    }

    [Fact]
    public void FindTracks_依編號排序_不依建立順序()
    {
        Touch("10.mp3", "02.mp3", "09.mp3");

        Assert.Equal(["02.mp3", "09.mp3", "10.mp3"], Names(MusicLibrary.FindTracks(_root)));
    }

    [Fact]
    public void FindTracks_同一個編號有兩種格式_依格式優先序排列()
    {
        Touch("01.wav", "01.mp3");

        Assert.Equal(["01.mp3", "01.wav"], Names(MusicLibrary.FindTracks(_root)));
    }

    [Fact]
    public void FindTracks_資料夾不存在_回傳空清單而不是拋例外()
    {
        Assert.Empty(MusicLibrary.FindTracks(Path.Combine(_root, "沒有這個資料夾")));
    }

    [Fact]
    public void FindTracks_不往子資料夾找()
    {
        Directory.CreateDirectory(Path.Combine(_root, "舊的"));
        File.WriteAllBytes(Path.Combine(_root, "舊的", "01.mp3"), []);

        Assert.Empty(MusicLibrary.FindTracks(_root));
    }

    // ---------- 得獎音效:只播一個 ----------

    [Fact]
    public void FirstTrack_有多個檔案時只取編號最小的()
    {
        Touch("03.mp3", "01.wav", "02.mp3");

        Assert.Equal("01.wav", Path.GetFileName(MusicLibrary.FirstTrack(_root)));
    }

    [Fact]
    public void FirstTrack_沒有檔案時回傳null代表不播放()
    {
        Touch("說明.txt");

        Assert.Null(MusicLibrary.FirstTrack(_root));
    }

    // ---------- 背景音樂:一直輪播 ----------

    [Fact]
    public void NextTrack_還沒播過_從第一首開始()
    {
        var tracks = Paths("01.mp3", "02.mp3");

        Assert.Equal(tracks[0], MusicLibrary.NextTrack(tracks, current: null));
    }

    [Fact]
    public void NextTrack_依序往下播_編號中間缺號也照順序()
    {
        var tracks = Paths("01.mp3", "03.mp3", "07.mp3");

        Assert.Equal(tracks[1], MusicLibrary.NextTrack(tracks, tracks[0]));
        Assert.Equal(tracks[2], MusicLibrary.NextTrack(tracks, tracks[1]));
    }

    [Fact]
    public void NextTrack_播完最後一首_回到第一首()
    {
        var tracks = Paths("01.mp3", "02.mp3");

        Assert.Equal(tracks[0], MusicLibrary.NextTrack(tracks, tracks[1]));
    }

    [Fact]
    public void NextTrack_只有一首_重複播同一首()
    {
        var tracks = Paths("05.mp3");

        Assert.Equal(tracks[0], MusicLibrary.NextTrack(tracks, tracks[0]));
    }

    [Fact]
    public void NextTrack_沒有任何檔案_回傳null代表不播放()
    {
        Assert.Null(MusicLibrary.NextTrack([], current: null));
        Assert.Null(MusicLibrary.NextTrack([], Path.Combine(_root, "01.mp3")));
    }

    [Fact]
    public void NextTrack_播放中的那首被刪掉了_接著播編號比它大的下一首()
    {
        // 每首播完都會重新掃描資料夾,所以現場臨時增刪檔案也能接得上
        var tracks = Paths("01.mp3", "05.mp3");

        Assert.Equal(tracks[1], MusicLibrary.NextTrack(tracks, Path.Combine(_root, "03.mp3")));
    }

    [Fact]
    public void NextTrack_同編號兩種格式_兩首都會輪到()
    {
        var tracks = Paths("01.mp3", "01.wav", "02.mp3");

        Assert.Equal(tracks[1], MusicLibrary.NextTrack(tracks, tracks[0]));
        Assert.Equal(tracks[2], MusicLibrary.NextTrack(tracks, tracks[1]));
    }

    // ---------- 資料夾 ----------

    [Fact]
    public void EnsureDirectories_建立背景音樂與得獎音效兩個資料夾()
    {
        var paths = new AppPaths(_root);

        MusicLibrary.EnsureDirectories(paths);

        Assert.True(Directory.Exists(paths.BackgroundMusicDirectory));
        Assert.True(Directory.Exists(paths.WinningSoundDirectory));
        Assert.Equal(Path.Combine(_root, "背景音樂"), paths.BackgroundMusicDirectory);
        Assert.Equal(Path.Combine(_root, "得獎音效"), paths.WinningSoundDirectory);
    }

    [Fact]
    public void EnsureDirectories_資料夾已存在且有檔案_不會動到裡面的檔案()
    {
        var paths = new AppPaths(_root);
        Directory.CreateDirectory(paths.BackgroundMusicDirectory);
        File.WriteAllText(Path.Combine(paths.BackgroundMusicDirectory, "01.mp3"), "音樂");

        MusicLibrary.EnsureDirectories(paths);

        Assert.Equal("音樂", File.ReadAllText(Path.Combine(paths.BackgroundMusicDirectory, "01.mp3")));
    }

    private void Touch(params string[] names)
    {
        foreach (var name in names)
        {
            File.WriteAllBytes(Path.Combine(_root, name), []);
        }
    }

    private string[] Paths(params string[] names) => [.. names.Select(n => Path.Combine(_root, n))];

    private static string[] Names(IEnumerable<string> paths) => [.. paths.Select(Path.GetFileName)!];
}
