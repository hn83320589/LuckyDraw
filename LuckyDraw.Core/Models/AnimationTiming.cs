namespace LuckyDraw.Core.Models;

/// <summary>
/// 動畫秒數參數。由 <c>AnimationTimingService</c> 依人數計算後回傳給 View 層。
/// 這裡只有時間數字,絕不包含任何視覺資訊(顏色、座標、動畫曲線),
/// View 層拿到秒數後自行決定怎麼呈現。
/// </summary>
public sealed class AnimationTiming
{
    /// <summary>整段動畫的總秒數。</summary>
    public double TotalSeconds { get; init; }

    /// <summary>開場緩衝秒數,第一筆姓名出現前的等待。</summary>
    public double HeadBufferSeconds { get; init; }

    /// <summary>結尾緩衝秒數,最後一筆姓名定位後的停留。</summary>
    public double TailBufferSeconds { get; init; }

    /// <summary>相鄰兩筆姓名聚合的間隔秒數。</summary>
    public double PerItemIntervalSeconds { get; init; }
}
