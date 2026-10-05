using LuckyDraw.Core.Models;

namespace LuckyDraw.Core.Services;

public interface IAnimationTimingService
{
    /// <summary>依中獎人數回傳動畫的秒數參數。</summary>
    AnimationTiming GetTiming(int participantCount);
}

/// <summary>
/// 依人數計算動畫秒數。這是 Service 層的職責,View 只拿到數字,
/// 自行決定要用什麼聚合方式呈現。這裡不回傳任何視覺資訊。
/// </summary>
/// <remarks>
/// CLAUDE.md 的基準表在邊界上有重疊(5 同時落在「5 人以下」與「5~10 人」,
/// 10 同時落在「5~10 人」與「10 人以上」)。這裡採用不重疊的解讀:
/// <c>1</c> / <c>2~4</c> / <c>5~10</c> / <c>11 以上</c>。
///
/// 單筆間隔一律是「扣掉頭尾緩衝後的時間 ÷ 人數」。
/// 這與 CLAUDE.md 對 10 人以上明寫的「間隔 = 6 秒 ÷ 人數」完全吻合
/// (總 8 秒 − 頭 1 秒 − 尾 1 秒 = 6 秒),所以四個區間共用同一條公式,不必分開寫。
/// </remarks>
public sealed class AnimationTimingService : IAnimationTimingService
{
    public AnimationTiming GetTiming(int participantCount)
    {
        if (participantCount <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(participantCount), participantCount, "動畫人數必須大於 0。");
        }

        var (totalSeconds, bufferSeconds) = participantCount switch
        {
            1 => (11.0, 3.0),
            <= 4 => (8.5, 2.0),
            <= 10 => (8.0, 1.5),
            _ => (8.0, 1.0),
        };

        return new AnimationTiming
        {
            TotalSeconds = totalSeconds,
            HeadBufferSeconds = bufferSeconds,
            TailBufferSeconds = bufferSeconds,
            PerItemIntervalSeconds = (totalSeconds - (bufferSeconds * 2)) / participantCount,
        };
    }
}
