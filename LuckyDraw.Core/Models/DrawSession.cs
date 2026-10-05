namespace LuckyDraw.Core.Models;

/// <summary>
/// 一次抽獎的進行中狀態。純資料結構,不含任何邏輯方法,
/// 所有狀態轉移都由 <c>DrawService</c> 負責。
/// </summary>
public sealed class DrawSession
{
    public required Prize Prize { get; init; }

    /// <summary>
    /// 待確定的中獎者。在按下確認之前,這些人身上「尚未寫入任何狀態」,
    /// 仍然維持 <see cref="DrawStatus.NotDrawn"/>。
    /// </summary>
    public List<Participant> PendingWinners { get; } = [];

    /// <summary>
    /// 本場次因缺席而作廢的人。他們的狀態已即時寫入 <see cref="DrawStatus.Cancelled"/>,
    /// 不會回到卡池。保留這份清單純粹是為了讓操作視窗顯示本場重抽紀錄。
    /// </summary>
    public List<Participant> CancelledParticipants { get; } = [];

    /// <summary>是否已確認。確認後 <see cref="PendingWinners"/> 全數寫入 <see cref="DrawStatus.Won"/>。</summary>
    public bool IsConfirmed { get; set; }
}
