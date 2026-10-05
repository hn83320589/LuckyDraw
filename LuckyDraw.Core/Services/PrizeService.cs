using LuckyDraw.Core.Models;

namespace LuckyDraw.Core.Services;

/// <summary>
/// 獎項清單與抽獎順序的維護者。
/// </summary>
/// <remarks>
/// 本 Service 只操作記憶體中的清單,<b>任何方法都不會寫檔案</b>。
/// 檔案回寫只發生在兩個時機:獎項確認完成時、使用者手動觸發「更新獎項檔案」,
/// 兩者都由呼叫端負責,目的是避免抽獎進行中頻繁寫檔造成檔案鎖定或效能問題。
/// </remarks>
public sealed class PrizeService
{
    private readonly List<Prize> _prizes;

    public PrizeService(IEnumerable<Prize>? prizes = null)
    {
        _prizes = [.. prizes ?? []];
        SortByOrder();
    }

    /// <summary>獎項清單異動時觸發,讓 View 層即時更新畫面。</summary>
    public event EventHandler<PrizesChangedEventArgs>? PrizesChanged;

    /// <summary>依 <see cref="Prize.Order"/> 由小到大排序的獎項清單。</summary>
    public IReadOnlyList<Prize> Prizes => _prizes;

    /// <summary>
    /// 目前進度 = 已完成獎項中最大的 <see cref="Prize.Order"/> 值,
    /// 沒有任何完成獎項則為 0。
    /// </summary>
    public int CurrentProgress =>
        _prizes.Where(p => p.IsCompleted).Select(p => p.Order).DefaultIfEmpty(0).Max();

    /// <summary>
    /// 新增獎項。永遠插入在「目前進度 + 1」的位置,原本排在此位置(含)之後的獎項
    /// 全部 <see cref="Prize.Order"/> 加一往後挪。
    /// 不需要區分「已抽過 / 還沒抽過」兩種情境,這是同一條規則。
    /// </summary>
    public Prize AddPrize(Prize prize)
    {
        ArgumentNullException.ThrowIfNull(prize);

        if (prize.IsCompleted)
        {
            throw new ArgumentException(
                $"不能新增一個已標記為完成的獎項:「{prize.Name}」。", nameof(prize));
        }

        var insertOrder = CurrentProgress + 1;

        foreach (var existing in _prizes.Where(p => p.Order >= insertOrder))
        {
            existing.Order++;
        }

        prize.Order = insertOrder;
        _prizes.Add(prize);
        SortByOrder();

        RaisePrizesChanged();
        return prize;
    }

    /// <summary>
    /// 編輯未完成獎項的名稱、數量與是否加碼場次。已完成的獎項不能編輯。
    /// </summary>
    public void EditPrize(Prize prize, string name, int quantity, bool isBonusRound)
    {
        ArgumentNullException.ThrowIfNull(prize);

        if (!_prizes.Contains(prize))
        {
            throw new ArgumentException($"獎項「{prize.Name}」不在清單中。", nameof(prize));
        }

        if (prize.IsCompleted)
        {
            throw new InvalidOperationException($"獎項「{prize.Name}」已完成,不能編輯。");
        }

        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new ArgumentException("獎項名稱不能空白。", nameof(name));
        }

        if (quantity <= 0)
        {
            throw new ArgumentException($"數量必須大於 0,目前為 {quantity}。", nameof(quantity));
        }

        prize.Name = trimmed;
        prize.Quantity = quantity;
        prize.IsBonusRound = isBonusRound;

        RaisePrizesChanged();
    }

    /// <summary>
    /// 刪除未完成的獎項。已完成的獎項不能刪除(那會讓已寫入的中獎狀態失去對應的獎項)。
    /// </summary>
    /// <remarks>
    /// 刪除只會在未完成獎項的 Order 之間留下一個空號,這不影響任何邏輯:
    /// <see cref="GetNextPrize"/> 取的是排序後第一個未完成者,<see cref="CurrentProgress"/> 只看已完成者,
    /// <see cref="AddPrize"/> 的位移邏輯對有空號的序列一樣正確。
    /// </remarks>
    public void RemovePrize(Prize prize)
    {
        ArgumentNullException.ThrowIfNull(prize);

        if (prize.IsCompleted)
        {
            throw new InvalidOperationException($"獎項「{prize.Name}」已完成,不能刪除。");
        }

        if (!_prizes.Remove(prize))
        {
            throw new ArgumentException($"獎項「{prize.Name}」不在清單中。", nameof(prize));
        }

        RaisePrizesChanged();
    }

    /// <summary>
    /// 標記獎項為已完成,推進「目前進度」。
    /// </summary>
    public void MarkCompleted(Prize prize)
    {
        ArgumentNullException.ThrowIfNull(prize);

        if (!_prizes.Contains(prize))
        {
            throw new ArgumentException($"獎項「{prize.Name}」不在清單中。", nameof(prize));
        }

        if (prize.IsCompleted)
        {
            return;
        }

        prize.IsCompleted = true;
        RaisePrizesChanged();
    }

    /// <summary>
    /// 下一個要抽的獎項:尚未完成的獎項中 <see cref="Prize.Order"/> 最小者。
    /// 全部抽完則回傳 <c>null</c>。
    /// </summary>
    public Prize? GetNextPrize() =>
        _prizes.FirstOrDefault(p => !p.IsCompleted);

    /// <summary>選取的獎項能不能往前移(它是未完成的,且前面還有另一個未完成的獎項)。</summary>
    public bool CanMoveUp(Prize? prize) => CanMove(prize, -1);

    /// <summary>選取的獎項能不能往後移。</summary>
    public bool CanMoveDown(Prize? prize) => CanMove(prize, +1);

    /// <summary>把未完成的獎項往前移一格,與前一個未完成的獎項交換順序。</summary>
    public void MoveUp(Prize prize) => Move(prize, -1);

    /// <summary>把未完成的獎項往後移一格,與後一個未完成的獎項交換順序。</summary>
    public void MoveDown(Prize prize) => Move(prize, +1);

    /// <summary>
    /// 只在「未完成」的獎項之間調整順序。
    /// </summary>
    /// <remarks>
    /// 已完成的獎項 <see cref="Prize.Order"/> 絕不更動 —— 它記錄了抽獎進度,動了會讓
    /// <see cref="CurrentProgress"/> 與 <see cref="GetNextPrize"/> 錯亂。
    /// 只交換兩個未完成獎項的 Order,因此未完成獎項永遠維持在已完成獎項之後。
    /// 移到未完成清單的頭/尾就停住,不會跨界跟已完成的獎項交換。
    /// </remarks>
    private void Move(Prize prize, int step)
    {
        ArgumentNullException.ThrowIfNull(prize);

        if (prize.IsCompleted)
        {
            throw new InvalidOperationException($"獎項「{prize.Name}」已完成,不能調整順序。");
        }

        var uncompleted = UncompletedByOrder();
        var index = uncompleted.IndexOf(prize);

        if (index < 0)
        {
            throw new ArgumentException($"獎項「{prize.Name}」不在清單中。", nameof(prize));
        }

        var target = index + step;
        if (target < 0 || target >= uncompleted.Count)
        {
            return; // 已在未完成清單的邊界,不動(也不會跟已完成的獎項交換)
        }

        var other = uncompleted[target];
        (prize.Order, other.Order) = (other.Order, prize.Order);

        SortByOrder();
        RaisePrizesChanged();
    }

    private bool CanMove(Prize? prize, int step)
    {
        if (prize is null || prize.IsCompleted || !_prizes.Contains(prize))
        {
            return false;
        }

        var uncompleted = UncompletedByOrder();
        var target = uncompleted.IndexOf(prize) + step;

        return target >= 0 && target < uncompleted.Count;
    }

    private List<Prize> UncompletedByOrder() =>
        [.. _prizes.Where(p => !p.IsCompleted).OrderBy(p => p.Order)];

    private void SortByOrder() => _prizes.Sort((a, b) => a.Order.CompareTo(b.Order));

    private void RaisePrizesChanged() =>
        PrizesChanged?.Invoke(this, new PrizesChangedEventArgs(_prizes.ToList()));
}
