using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LuckyDraw.Core.Models;

namespace LuckyDraw.App.Views.Animations;

/// <summary>
/// 背景常駐的姓名飄流層。
/// </summary>
/// <remarks>
/// 每個姓名有各自隨機的方向、速度、字級與透明度,刻意避免整齊劃一。
/// 位置更新走 <see cref="CompositionTarget.Rendering"/> + <see cref="TranslateTransform"/>,
/// 不用 Storyboard 也不動 Canvas.Left/Top —— 後者每幀都會觸發 layout,幾百個元素會直接卡死。
/// </remarks>
public sealed class BackgroundFlowLayer : Canvas
{
    /// <summary>同時飄流的姓名上限。577 人全上畫面會糊成一片,也吃掉整個 render thread。</summary>
    private const int MaxFloatingNames = 150;

    private const double MinSpeed = 14;
    private const double MaxSpeed = 58;

    /// <summary>
    /// 頂部標題區(活動標題 + 即將抽出 + 目前獎項/下一個)佔到的高度。
    /// 姓名飄到這條線以上會被降到全透明,才不會蓋住標題文字。
    /// </summary>
    private const double HeaderClearHeight = 258;

    /// <summary>從全透明淡回原本透明度的過渡帶,讓姓名平滑進出標題區,不會硬生生跳出來。</summary>
    private const double HeaderFadeBand = 62;

    /// <summary>純視覺用亂數,與抽獎公正性無關,不需要密碼學等級。</summary>
    private readonly Random _random = new();

    private readonly List<Floater> _floaters = [];
    private TimeSpan _lastRenderTime = TimeSpan.Zero;
    private bool _running;

    public BackgroundFlowLayer()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
    }

    /// <summary>從完整名單隨機取樣,建立飄流的姓名。可重複呼叫。</summary>
    public void Initialize(IReadOnlyList<Participant> participants)
    {
        ArgumentNullException.ThrowIfNull(participants);

        Stop();
        Children.Clear();
        _floaters.Clear();

        foreach (var participant in Sample(participants, MaxFloatingNames))
        {
            var floater = CreateFloater(participant);
            _floaters.Add(floater);
            Children.Add(floater.Text);
        }
    }

    public void Start()
    {
        if (_running || _floaters.Count == 0)
        {
            return;
        }

        _running = true;
        _lastRenderTime = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
    }

    public void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    /// <summary>
    /// 抽獎時把背景壓暗,讓中央聚合層突出。
    /// 姓名流仍持續飄動、也仍看得見 —— 壓得太暗畫面會變得很單調,
    /// 姓名流本來就是這個主題的主角之一。
    /// </summary>
    public void SetDimmed(bool dimmed) => Fade(dimmed ? 0.28 : 1.0);

    /// <summary>
    /// 把整層姓名流淡到指定透明度。放煙火時先淡到 0(讓煙火獨佔背景),放完再淡回 0.28。
    /// </summary>
    public void Fade(double to, double seconds = 0.8)
    {
        var animation = new DoubleAnimation
        {
            To = to,
            Duration = TimeSpan.FromSeconds(seconds),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };

        BeginAnimation(OpacityProperty, animation);
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (e is not RenderingEventArgs args)
        {
            return;
        }

        // 第一幀沒有前一次時間可以比,先記下來就好
        if (_lastRenderTime == TimeSpan.Zero)
        {
            _lastRenderTime = args.RenderingTime;
            return;
        }

        var elapsed = (args.RenderingTime - _lastRenderTime).TotalSeconds;
        _lastRenderTime = args.RenderingTime;

        // 視窗被拖動或系統忙碌時 elapsed 可能暴增,夾住避免姓名瞬間飛過整個畫面
        elapsed = Math.Clamp(elapsed, 0, 0.05);

        foreach (var floater in _floaters)
        {
            floater.Advance(elapsed);
        }
    }

    private Floater CreateFloater(Participant participant)
    {
        var baseOpacity = 0.25 + (_random.NextDouble() * 0.4);

        var text = new TextBlock
        {
            Text = participant.Name,
            FontSize = _random.Next(18, 35),
            FontWeight = FontWeights.SemiBold,
            Foreground = NeonPalette.FrozenBrush(NeonPalette.Neon[_random.Next(NeonPalette.Neon.Length)]),
        };

        var startY = _random.NextDouble() * NeonPalette.DesignHeight;
        var transform = new TranslateTransform(_random.NextDouble() * NeonPalette.DesignWidth, startY);
        text.RenderTransform = transform;

        // 一開始就套用垂直淡化,避免有姓名剛好生在標題區、第一幀閃一下才淡出
        text.Opacity = baseOpacity * VerticalOpacityFactor(startY);

        return new Floater(text, transform, RandomVelocity(), baseOpacity);
    }

    /// <summary>
    /// 依垂直位置回傳透明度倍率:標題區(<see cref="HeaderClearHeight"/> 以上)為 0,
    /// 往下經過 <see cref="HeaderFadeBand"/> 的過渡帶回到 1。
    /// </summary>
    private static double VerticalOpacityFactor(double y)
    {
        if (y >= HeaderClearHeight + HeaderFadeBand)
        {
            return 1.0;
        }

        if (y <= HeaderClearHeight)
        {
            return 0.0;
        }

        return (y - HeaderClearHeight) / HeaderFadeBand;
    }

    /// <summary>隨機方向與速度。刻意避開接近零的速度,免得有些姓名看起來卡住不動。</summary>
    private Vector RandomVelocity()
    {
        var angle = _random.NextDouble() * Math.PI * 2;
        var speed = MinSpeed + (_random.NextDouble() * (MaxSpeed - MinSpeed));

        return new Vector(Math.Cos(angle) * speed, Math.Sin(angle) * speed);
    }

    private IEnumerable<Participant> Sample(IReadOnlyList<Participant> participants, int max)
    {
        if (participants.Count <= max)
        {
            return participants;
        }

        return participants.OrderBy(_ => _random.Next()).Take(max);
    }

    /// <summary>一個飄流中的姓名。超出畫面就從對側繞回來,維持常駐感。</summary>
    private sealed class Floater(TextBlock text, TranslateTransform transform, Vector velocity, double baseOpacity)
    {
        private const double Margin = 220;

        public TextBlock Text { get; } = text;

        public void Advance(double elapsedSeconds)
        {
            var x = transform.X + (velocity.X * elapsedSeconds);
            var y = transform.Y + (velocity.Y * elapsedSeconds);

            if (x < -Margin)
            {
                x = NeonPalette.DesignWidth + Margin;
            }
            else if (x > NeonPalette.DesignWidth + Margin)
            {
                x = -Margin;
            }

            if (y < -Margin)
            {
                y = NeonPalette.DesignHeight + Margin;
            }
            else if (y > NeonPalette.DesignHeight + Margin)
            {
                y = -Margin;
            }

            transform.X = x;
            transform.Y = y;

            // 飄進頂部標題區就淡到全透明,離開再淡回來 —— 標題文字才不會被姓名蓋住
            Text.Opacity = baseOpacity * VerticalOpacityFactor(y);
        }
    }
}
