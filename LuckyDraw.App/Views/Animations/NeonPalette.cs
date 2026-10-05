using System.Windows.Media;

namespace LuckyDraw.App.Views.Animations;

/// <summary>
/// 90 年代復古霓虹色盤。純視覺常數,只有 View 層會用到。
/// </summary>
public static class NeonPalette
{
    /// <summary>展示畫面的設計基準,搭配 Viewbox 等比適配其他 16:9 解析度。</summary>
    public const double DesignWidth = 1920;

    public const double DesignHeight = 1080;

    public static readonly Color Background = Color.FromRgb(0x0A, 0x0A, 0x12);

    /// <summary>背景飄流姓名用的高飽和霓虹色。</summary>
    public static readonly Color[] Neon =
    [
        Color.FromRgb(0xFF, 0x2D, 0x95), // 桃紅
        Color.FromRgb(0x00, 0xE5, 0xFF), // 青
        Color.FromRgb(0x7C, 0xFF, 0x4F), // 螢光綠
        Color.FromRgb(0xFF, 0xD5, 0x4A), // 琥珀
        Color.FromRgb(0xB4, 0x7C, 0xFF), // 紫
        Color.FromRgb(0xFF, 0x6B, 0x35), // 橘
    ];

    /// <summary>中獎後的金色。</summary>
    public static readonly Color Gold = Color.FromRgb(0xFF, 0xD7, 0x00);

    /// <summary>中獎後的亮白(帶一點暖調,免得在深色背景上顯得死白)。</summary>
    public static readonly Color BrightWhite = Color.FromRgb(0xFF, 0xF6, 0xC8);

    /// <summary>裝飾層燈管的循環色序。</summary>
    public static readonly Color[] TubeCycle =
    [
        Color.FromRgb(0xFF, 0x2D, 0x95),
        Color.FromRgb(0x00, 0xE5, 0xFF),
        Color.FromRgb(0xB4, 0x7C, 0xFF),
        Color.FromRgb(0x7C, 0xFF, 0x4F),
    ];

    public static SolidColorBrush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
