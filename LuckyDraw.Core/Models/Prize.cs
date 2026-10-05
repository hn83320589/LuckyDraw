namespace LuckyDraw.Core.Models;

/// <summary>
/// 獎項。純資料結構,不含任何邏輯方法。
/// </summary>
public sealed class Prize
{
    public string Name { get; set; } = string.Empty;

    /// <summary>這個獎項要抽出幾位中獎者。</summary>
    public int Quantity { get; set; }

    /// <summary>
    /// 抽獎順序。數值越大越晚抽(越大獎)。
    /// 由 <c>PrizeService</c> 統一維護,不要自行指派。
    /// </summary>
    public int Order { get; set; }

    /// <summary>是否已完成抽獎。「目前進度」= 已完成獎項中最大的 <see cref="Order"/>。</summary>
    public bool IsCompleted { get; set; }

    /// <summary>
    /// 是否為加碼場次。決定 <c>DrawService</c> 讀寫
    /// <see cref="Participant.BonusStatus"/> 還是 <see cref="Participant.MainStatus"/>。
    /// </summary>
    public bool IsBonusRound { get; set; }

    /// <summary>
    /// 加碼池子是否排除原抽獎已中獎者。可在操作視窗手動切換,不是寫死的規則。
    /// 僅在 <see cref="IsBonusRound"/> 為 <c>true</c> 時有意義。
    /// </summary>
    public bool ExcludeMainWinners { get; set; }
}
