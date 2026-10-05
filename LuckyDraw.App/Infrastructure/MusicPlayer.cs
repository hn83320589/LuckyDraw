using System.IO;
using System.Windows.Media;
using LuckyDraw.Core.Services;

namespace LuckyDraw.App.Infrastructure;

/// <summary>
/// 操作面板看得到的音樂開關。抽成 interface 是為了讓 ControlPanelViewModel 不認識播放器本身。
/// </summary>
public interface IBackgroundMusic
{
    /// <summary>現場的背景音樂開關,預設開啟。關掉時得獎音效照常播放。</summary>
    bool IsBackgroundEnabled { get; set; }

    /// <summary>某個音樂檔播不了(格式不支援、檔案損壞)。參數是給現場看的說明。</summary>
    event EventHandler<string>? PlaybackFailed;
}

/// <summary>
/// 背景音樂輪播與得獎音效。用 WPF 內建的 <see cref="MediaPlayer"/>,不需要額外套件,也不連網。
/// </summary>
/// <remarks>
/// 「播哪個檔案」的規則都在 <see cref="MusicLibrary"/>,這裡只負責播放與兩個聲音之間的切換:
/// 得獎音效開始時暫停背景音樂,音效結束後從暫停處接著播,兩個聲音不會疊在一起。
///
/// 每首背景音樂播完都重新掃描資料夾,所以現場臨時加、刪、換檔案也接得上。
/// 播放失敗不中斷抽獎 —— 音樂是錦上添花,但也不靜默吞掉:透過 <see cref="PlaybackFailed"/>
/// 讓操作面板顯示原因,然後跳下一首。
///
/// 必須在 UI 執行緒建立與呼叫,<see cref="MediaPlayer"/> 綁定建立它的 Dispatcher。
/// </remarks>
public sealed class MusicPlayer : IBackgroundMusic
{
    private readonly AppPaths _paths;
    private readonly MediaPlayer _background = new();
    private readonly MediaPlayer _effect = new();

    /// <summary>目前載入背景播放器的檔案;null 代表沒有可播的背景音樂。</summary>
    private string? _currentTrack;

    private bool _isBackgroundEnabled = true;
    private bool _isEffectPlaying;

    /// <summary>連續播放失敗的次數。整個資料夾都播不了時停下來,不要無限重試。</summary>
    private int _consecutiveFailures;

    public MusicPlayer(AppPaths paths)
    {
        _paths = paths;

        _background.MediaOpened += (_, _) => _consecutiveFailures = 0;
        _background.MediaEnded += (_, _) => PlayNextBackground();
        _background.MediaFailed += (_, e) => OnBackgroundFailed(e.ErrorException);

        _effect.MediaEnded += (_, _) => OnEffectFinished();
        _effect.MediaFailed += (_, e) =>
        {
            ReportFailure(_effect.Source, e.ErrorException);
            OnEffectFinished();
        };
    }

    public event EventHandler<string>? PlaybackFailed;

    public bool IsBackgroundEnabled
    {
        get => _isBackgroundEnabled;
        set
        {
            if (_isBackgroundEnabled == value)
            {
                return;
            }

            _isBackgroundEnabled = value;
            if (!value)
            {
                _background.Pause();
            }
            else if (!_isEffectPlaying)
            {
                ResumeBackground();
            }
        }
    }

    /// <summary>開始輪播背景音樂。資料夾是空的就什麼都不做。</summary>
    public void Start() => PlayNextBackground();

    /// <summary>播放得獎音效(編號最小的一個)。資料夾是空的就什麼都不做,背景音樂也不受影響。</summary>
    public void PlayWinningSound()
    {
        var sound = MusicLibrary.FirstTrack(_paths.WinningSoundDirectory);
        if (sound is null)
        {
            return;
        }

        _background.Pause();
        _isEffectPlaying = true;

        // 連續兩輪抽得很快時,上一次的音效可能還沒播完:從頭重播
        _effect.Open(new Uri(sound));
        _effect.Play();
    }

    /// <summary>程式結束時停止播放並釋放檔案。</summary>
    public void Stop()
    {
        _background.Close();
        _effect.Close();
    }

    private void PlayNextBackground()
    {
        var tracks = MusicLibrary.FindTracks(_paths.BackgroundMusicDirectory);
        _currentTrack = MusicLibrary.NextTrack(tracks, _currentTrack);
        if (_currentTrack is null)
        {
            _background.Close();
            return;
        }

        _background.Open(new Uri(_currentTrack));
        if (_isBackgroundEnabled && !_isEffectPlaying)
        {
            _background.Play();
        }
    }

    private void ResumeBackground()
    {
        if (_currentTrack is null)
        {
            // 啟動時資料夾是空的,現場後來才放進音樂:重新開關一次就會開始播
            PlayNextBackground();
        }
        else
        {
            _background.Play();
        }
    }

    private void OnEffectFinished()
    {
        _isEffectPlaying = false;
        _effect.Close();

        if (_isBackgroundEnabled)
        {
            ResumeBackground();
        }
    }

    private void OnBackgroundFailed(Exception error)
    {
        ReportFailure(_background.Source, error);

        _consecutiveFailures++;
        if (_consecutiveFailures >= MusicLibrary.FindTracks(_paths.BackgroundMusicDirectory).Count)
        {
            // 每一首都播不了,再試下去只會一直跳錯誤
            _currentTrack = null;
            _background.Close();
            PlaybackFailed?.Invoke(this, "背景音樂資料夾裡的檔案都無法播放,已停止背景音樂。");
            return;
        }

        PlayNextBackground();
    }

    private void ReportFailure(Uri? source, Exception error)
    {
        var name = source is null ? "音樂檔" : Path.GetFileName(source.LocalPath);
        PlaybackFailed?.Invoke(this, $"{name} 無法播放,已略過:{error.Message}");
    }
}
