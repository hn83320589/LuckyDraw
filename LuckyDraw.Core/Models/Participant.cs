namespace LuckyDraw.Core.Models;

/// <summary>
/// 參加人員。純資料結構,不含任何邏輯方法。
/// </summary>
/// <remarks>
/// <see cref="MainStatus"/> 與 <see cref="BonusStatus"/> 是兩個互不影響的獨立狀態欄位,
/// 各自跑各自的卡池。原抽獎中獎不會讓人失去加碼場次的抽獎資格
/// (是否排除由 <see cref="Prize.ExcludeMainWinners"/> 決定)。
/// </remarks>
public sealed class Participant
{
    /// <summary>對應 Excel 的「姓名」欄。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>對應 Excel 的「單位」欄。</summary>
    public string Department { get; set; } = string.Empty;

    /// <summary>原抽獎狀態,值取自 <see cref="DrawStatus"/>。</summary>
    public char MainStatus { get; set; } = DrawStatus.NotDrawn;

    /// <summary>加碼場次狀態,值取自 <see cref="DrawStatus"/>。</summary>
    public char BonusStatus { get; set; } = DrawStatus.NotDrawn;
}
