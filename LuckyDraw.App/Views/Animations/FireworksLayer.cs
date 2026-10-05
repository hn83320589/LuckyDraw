using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace LuckyDraw.App.Views.Animations;

/// <summary>
/// 煙火層:不同顏色的光圈由小擴大、同時淡出,加上中央一閃,模擬煙火綻放。
/// </summary>
/// <remarks>
/// 刻意不用粒子 —— 每幀重繪上百顆粒子現場機器扛不住。
/// 改用少量 <see cref="Ellipse"/> + <see cref="ScaleTransform"/>/Opacity 動畫:
/// 這些由 WPF 合成執行緒處理,不吃 managed 逐幀回呼,也不掛任何 Effect(模糊/陰影很貴)。
/// 整場只有數十個短命圓圈,效能負擔極低。
/// </remarks>
public sealed class FireworksLayer : Canvas
{
    /// <summary>整場煙火的長度。</summary>
    private const double ShowDuration = 3.2;

    /// <summary>整場放幾發。</summary>
    private const int BurstCount = 12;

    // 綻放位置:水平留邊。MinY 壓到 430,是為了讓光圈擴到最大(半徑約 160)時上緣仍落在
    // 標題區(y < 258)之下,綻放才不會擦到標題文字。
    private const double MinX = 240;
    private const double MaxX = 1680;
    private const double MinY = 430;
    private const double MaxY = 820;

    /// <summary>純視覺用亂數。</summary>
    private readonly Random _random = new();

    private readonly DispatcherTimer _finishTimer;

    public FireworksLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;

        _finishTimer = new DispatcherTimer();
        _finishTimer.Tick += (_, _) => Finish();
    }

    /// <summary>整場煙火放完時發出,讓外層把姓名流淡回來。</summary>
    public event Action? Completed;

    /// <summary>放一場煙火。會先清掉上一場的殘留。</summary>
    public void Play()
    {
        Stop();

        for (var i = 0; i < BurstCount; i++)
        {
            // 綻放時間錯開整場;留 1 秒尾巴讓最後一發放完
            var beginTime = TimeSpan.FromSeconds(_random.NextDouble() * (ShowDuration - 1.0));
            var center = new Point(
                MinX + (_random.NextDouble() * (MaxX - MinX)),
                MinY + (_random.NextDouble() * (MaxY - MinY)));
            var color = NeonPalette.Neon[_random.Next(NeonPalette.Neon.Length)];

            SpawnBurst(center, color, beginTime);
        }

        _finishTimer.Interval = TimeSpan.FromSeconds(ShowDuration);
        _finishTimer.Start();
    }

    /// <summary>中止煙火(例如現場按了回到準備畫面)。不發 <see cref="Completed"/>,姓名流由呼叫端自行處理。</summary>
    public void Stop()
    {
        _finishTimer.Stop();
        Children.Clear();
    }

    private void Finish()
    {
        _finishTimer.Stop();
        Children.Clear();
        Completed?.Invoke();
    }

    private void SpawnBurst(Point center, Color color, TimeSpan beginTime)
    {
        // 中央一閃:綻放瞬間的火光
        AddCoreFlash(center, color, beginTime);

        // 兩圈光圈,稍微錯開時間與大小,做出層次
        var maxScale = 6.0 + (_random.NextDouble() * 2.0);
        AddRing(center, color, beginTime, baseDiameter: 46, thickness: 5.0, maxScale: maxScale, duration: 0.9);
        AddRing(
            center, color, beginTime + TimeSpan.FromSeconds(0.08),
            baseDiameter: 34, thickness: 3.5, maxScale: maxScale * 0.7, duration: 0.8);
    }

    /// <summary>一圈光圈:從很小擴大到 <paramref name="maxScale"/> 倍,同時淡出。</summary>
    private void AddRing(
        Point center, Color color, TimeSpan beginTime,
        double baseDiameter, double thickness, double maxScale, double duration)
    {
        var ring = new Ellipse
        {
            Width = baseDiameter,
            Height = baseDiameter,
            Stroke = NeonPalette.FrozenBrush(color),
            StrokeThickness = thickness,
            Fill = null,
            Opacity = 0, // BeginTime 之前保持隱形
            RenderTransformOrigin = new Point(0.5, 0.5),
        };

        var scale = new ScaleTransform(0.2, 0.2);
        ring.RenderTransform = scale;

        SetLeft(ring, center.X - (baseDiameter / 2));
        SetTop(ring, center.Y - (baseDiameter / 2));
        Children.Add(ring);

        var dur = TimeSpan.FromSeconds(duration);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var scaleAnim = new DoubleAnimation(0.2, maxScale, dur) { BeginTime = beginTime, EasingFunction = ease };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);

        var fade = new DoubleAnimation(0.9, 0, dur) { BeginTime = beginTime, EasingFunction = ease };
        fade.Completed += (_, _) => Children.Remove(ring);
        ring.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>中央的火光一閃:快速放大並淡出。</summary>
    private void AddCoreFlash(Point center, Color color, TimeSpan beginTime)
    {
        const double size = 26;

        var core = new Ellipse
        {
            Width = size,
            Height = size,
            Fill = NeonPalette.FrozenBrush(color),
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5),
        };

        var scale = new ScaleTransform(0.5, 0.5);
        core.RenderTransform = scale;

        SetLeft(core, center.X - (size / 2));
        SetTop(core, center.Y - (size / 2));
        Children.Add(core);

        var dur = TimeSpan.FromSeconds(0.3);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var scaleAnim = new DoubleAnimation(0.5, 1.8, dur) { BeginTime = beginTime, EasingFunction = ease };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);

        var fade = new DoubleAnimation(0.95, 0, dur) { BeginTime = beginTime };
        fade.Completed += (_, _) => Children.Remove(core);
        core.BeginAnimation(OpacityProperty, fade);
    }
}
