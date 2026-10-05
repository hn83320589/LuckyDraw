using LuckyDraw.Core.Models;

namespace LuckyDraw.Core.Services;

/// <summary>
/// 獎項清單異動通知。帶著異動後的完整清單(已依 <see cref="Prize.Order"/> 排序),
/// View 層直接拿去重繪即可,不需要自己維護一份獨立狀態。
/// </summary>
public sealed class PrizesChangedEventArgs(IReadOnlyList<Prize> prizes) : EventArgs
{
    public IReadOnlyList<Prize> Prizes { get; } = prizes;
}
