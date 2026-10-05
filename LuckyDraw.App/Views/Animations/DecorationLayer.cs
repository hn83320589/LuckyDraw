using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace LuckyDraw.App.Views.Animations;

/// <summary>
/// 裝飾層:畫面四周的霓虹燈管邊框(顏色循環流動)+ 四個角落的像素風裝飾物(閃爍)。
/// 純視覺,不參與任何流程。
/// </summary>
public sealed class DecorationLayer : Canvas
{
    private const double TubeThickness = 10;

    /// <summary>
    /// 角落裝飾沿著兩條邊各延伸多長。裝飾呈「⌐」形貼著邊走,
    /// 中間的對角線區域刻意留空,才不會蓋到中央的得獎名單。
    /// </summary>
    private const double ArmLength = 380;

    /// <summary>每條臂的厚度。加上最大的裝飾尺寸後仍必須落在中央舞台(x 100~1820, y 250~910)之外。</summary>
    private const double ArmThickness = 70;

    /// <summary>錨點距離畫面邊緣的內縮距離,避開霓虹燈管。</summary>
    private const double Inset = 22;

    private readonly Random _random = new();
    private readonly List<Storyboard> _storyboards = [];

    public DecorationLayer()
    {
        IsHitTestVisible = false;

        BuildTubes();
        BuildPixelCorners();
    }

    public void Start()
    {
        foreach (var storyboard in _storyboards)
        {
            storyboard.Begin(this, isControllable: true);
        }
    }

    public void Stop()
    {
        foreach (var storyboard in _storyboards)
        {
            storyboard.Stop(this);
        }
    }

    // ---------- 霓虹燈管邊框 ----------

    private void BuildTubes()
    {
        AddTube(0, 0, NeonPalette.DesignWidth, TubeThickness, horizontal: true);
        AddTube(0, NeonPalette.DesignHeight - TubeThickness, NeonPalette.DesignWidth, TubeThickness, horizontal: true);
        AddTube(0, 0, TubeThickness, NeonPalette.DesignHeight, horizontal: false);
        AddTube(NeonPalette.DesignWidth - TubeThickness, 0, TubeThickness, NeonPalette.DesignHeight, horizontal: false);
    }

    private void AddTube(double left, double top, double width, double height, bool horizontal)
    {
        // 漸層本身不會動,靠動畫平移 StartPoint / EndPoint 造出顏色流動的錯覺
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = horizontal ? new Point(1, 0) : new Point(0, 1),
        };

        for (var i = 0; i < NeonPalette.TubeCycle.Length; i++)
        {
            var offset = (double)i / (NeonPalette.TubeCycle.Length - 1);
            brush.GradientStops.Add(new GradientStop(NeonPalette.TubeCycle[i], offset));
        }

        var tube = new Rectangle
        {
            Width = width,
            Height = height,
            Fill = brush,
            Opacity = 0.9,
        };

        SetLeft(tube, left);
        SetTop(tube, top);
        Children.Add(tube);

        var storyboard = new Storyboard();

        // 起點從 -1 掃到 1、終點從 0 掃到 2,兩者同步位移,漸層看起來就像沿著燈管跑。
        // 注意必須動整個 StartPoint / EndPoint:Point.X 只是 CLR 屬性,不是 DependencyProperty,
        // 用 DoubleAnimation 搭配 "StartPoint.X" 這種路徑會在 Begin 時直接拋例外。
        var (startFrom, startTo) = horizontal
            ? (new Point(-1, 0), new Point(1, 0))
            : (new Point(0, -1), new Point(0, 1));

        var (endFrom, endTo) = horizontal
            ? (new Point(0, 0), new Point(2, 0))
            : (new Point(0, 0), new Point(0, 2));

        AddPointAnimation(storyboard, brush, LinearGradientBrush.StartPointProperty, startFrom, startTo);
        AddPointAnimation(storyboard, brush, LinearGradientBrush.EndPointProperty, endFrom, endTo);

        _storyboards.Add(storyboard);
    }

    private static void AddPointAnimation(
        Storyboard storyboard, LinearGradientBrush brush, DependencyProperty property, Point from, Point to)
    {
        var animation = new PointAnimation
        {
            From = from,
            To = to,
            Duration = TimeSpan.FromSeconds(3.2),
            RepeatBehavior = RepeatBehavior.Forever,
        };

        Storyboard.SetTarget(animation, brush);
        Storyboard.SetTargetProperty(animation, new PropertyPath(property));
        storyboard.Children.Add(animation);
    }

    // ---------- 角落像素風裝飾 ----------

    /// <summary>每個角落的錨點與往畫面內側延伸的方向。</summary>
    private static readonly (double X, double Y, int DirX, int DirY)[] Corners =
    [
        (Inset, Inset, 1, 1),
        (NeonPalette.DesignWidth - Inset, Inset, -1, 1),
        (Inset, NeonPalette.DesignHeight - Inset, 1, -1),
        (NeonPalette.DesignWidth - Inset, NeonPalette.DesignHeight - Inset, -1, -1),
    ];

    /// <summary>像素感的基本格子,所有裝飾尺寸都是它的整數倍。</summary>
    private const double PixelUnit = 6;

    private void BuildPixelCorners()
    {
        // 幾百個閃爍元素如果一人一個 Storyboard,光是 Begin 就很可觀;
        // 相位已經靠各自的 BeginTime 錯開了,全部塞進同一個 Storyboard 即可。
        var blinking = new Storyboard();

        foreach (var corner in Corners)
        {
            // 先鋪外框線,再疊實心方塊 —— 線在下方,看起來像方塊交疊處透出來的輪廓
            BuildCornerOutlines(corner, blinking);
            BuildCornerBlocks(corner, blinking);
        }

        _storyboards.Add(blinking);
    }

    /// <summary>底層的方框線。互相交錯,像是方塊重疊處的交集外框。</summary>
    private void BuildCornerOutlines((double X, double Y, int DirX, int DirY) corner, Storyboard blinking)
    {
        var outlineCount = _random.Next(12, 19);

        for (var i = 0; i < outlineCount; i++)
        {
            // 靠角落 72px,沿著臂往外縮到 24px
            var (offsetX, offsetY, size) = NextArmPlacement(nearUnits: 12, farUnits: 4);

            var outline = new Rectangle
            {
                Width = size,
                Height = size,
                Fill = null,
                Stroke = NeonPalette.FrozenBrush(NeonPalette.Neon[_random.Next(NeonPalette.Neon.Length)]),
                StrokeThickness = 1.2,
                Opacity = 0.16,
            };

            Place(outline, corner, offsetX, offsetY, size);
            Children.Add(outline);

            // 線條閃得比方塊慢、也更淡,才不會搶走方塊的節奏
            AddBlinking(blinking, outline, minOpacity: 0.06, maxOpacity: 0.34, minSeconds: 1.8, maxSeconds: 3.6);
        }
    }

    /// <summary>上層的實心方塊。數量多、刻意互相重疊,靠近角落最密最大。</summary>
    private void BuildCornerBlocks((double X, double Y, int DirX, int DirY) corner, Storyboard blinking)
    {
        var blockCount = _random.Next(36, 49);

        for (var i = 0; i < blockCount; i++)
        {
            // 靠角落 42px,沿著臂往外縮到 6px
            var (offsetX, offsetY, size) = NextArmPlacement(nearUnits: 7, farUnits: 1);

            var block = new Rectangle
            {
                Width = size,
                Height = size,
                Fill = NeonPalette.FrozenBrush(NeonPalette.Neon[_random.Next(NeonPalette.Neon.Length)]),
                Opacity = 0.2,
            };

            Place(block, corner, offsetX, offsetY, size);
            Children.Add(block);

            AddBlinking(blinking, block, minOpacity: 0.12, maxOpacity: 0.75, minSeconds: 0.5, maxSeconds: 1.9);
        }
    }

    /// <summary>
    /// 沿著角落的其中一條臂(水平或垂直)抽一個位置與尺寸。
    /// </summary>
    /// <remarks>
    /// 裝飾只長在兩條邊上,不填滿整個角落方塊區 —— 對角線方向留空,得獎名單才不會被蓋到。
    /// 沿臂位置取 pow 讓分布偏向角落,越往外越稀疏;尺寸同樣隨沿臂距離遞減。
    /// 橫向(厚度方向)的位移會扣掉元素自身尺寸,確保整個元素都落在臂的厚度之內。
    /// </remarks>
    private (double OffsetX, double OffsetY, double Size) NextArmPlacement(int nearUnits, int farUnits)
    {
        var horizontal = _random.Next(2) == 0;

        // t = 沿著臂往外的距離(0 = 貼著角落, 1 = 臂的末端)
        var t = Math.Pow(_random.NextDouble(), 1.6);
        var size = SizeFor(t, nearUnits, farUnits);

        var along = t * ArmLength;

        // 大尺寸的元素只能貼著邊放,否則會往舞台方向溢出
        var across = Math.Pow(_random.NextDouble(), 1.4) * Math.Max(0, ArmThickness - size);

        return horizontal ? (along, across, size) : (across, along, size);
    }

    /// <summary>越靠角落越大,越往外圍越小。尺寸維持像素單位的整數倍。</summary>
    private double SizeFor(double distance, int nearUnits, int farUnits)
    {
        var units = nearUnits + ((farUnits - nearUnits) * distance);

        // 加一格抖動,免得同一圈的方塊大小完全一致
        units += _random.NextDouble() - 0.5;

        return Math.Clamp(Math.Round(units), farUnits, nearUnits) * PixelUnit;
    }

    private static void Place(
        Rectangle element, (double X, double Y, int DirX, int DirY) corner, double offsetX, double offsetY, double size)
    {
        var left = corner.X + (corner.DirX * offsetX);
        var top = corner.Y + (corner.DirY * offsetY);

        // 往左上長的角落要把元素自身的尺寸扣掉,否則會超出畫面
        if (corner.DirX < 0)
        {
            left -= size;
        }

        if (corner.DirY < 0)
        {
            top -= size;
        }

        SetLeft(element, left);
        SetTop(element, top);
    }

    /// <summary>每個元素的閃爍週期與起始相位都不同,才不會整片一起亮暗。</summary>
    private void AddBlinking(
        Storyboard storyboard, Rectangle element, double minOpacity, double maxOpacity, double minSeconds, double maxSeconds)
    {
        var animation = new DoubleAnimation
        {
            From = minOpacity,
            To = minOpacity + (_random.NextDouble() * (maxOpacity - minOpacity)),
            Duration = TimeSpan.FromSeconds(minSeconds + (_random.NextDouble() * (maxSeconds - minSeconds))),
            BeginTime = TimeSpan.FromSeconds(_random.NextDouble() * 2.5),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };

        Storyboard.SetTarget(animation, element);
        Storyboard.SetTargetProperty(animation, new PropertyPath("Opacity"));
        storyboard.Children.Add(animation);
    }
}
