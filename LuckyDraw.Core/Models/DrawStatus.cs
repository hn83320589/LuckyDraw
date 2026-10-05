namespace LuckyDraw.Core.Models;

/// <summary>
/// 抽獎狀態常數。刻意用 <see cref="char"/> 而非 enum,
/// 讓值直接對應 Excel 儲存格內容,不需要額外的字串轉換映射層。
/// </summary>
public static class DrawStatus
{
    /// <summary>未抽。只有這個狀態的人會進入卡池。</summary>
    public const char NotDrawn = 'N';

    /// <summary>抽中。</summary>
    public const char Won = 'Y';

    /// <summary>取消(缺席作廢)。不會回到卡池,也不會被重複抽中。</summary>
    public const char Cancelled = 'C';

    /// <summary>判斷是否為系統認得的狀態值,供讀檔時驗證用。</summary>
    public static bool IsDefined(char status) =>
        status is NotDrawn or Won or Cancelled;
}
