using LuckyDraw.Core.Models;

namespace LuckyDraw.Core.Services;

/// <summary>
/// 抽獎進度改變(獎項清單異動、或某個獎項抽完了)。
/// </summary>
public sealed class PrizeProgressEventArgs(Prize? currentPrize, Prize? nextPrize, IReadOnlyList<Prize> prizes)
    : EventArgs
{
    /// <summary>接下來要抽(或正在抽)的獎項,全部抽完則為 <c>null</c>。</summary>
    public Prize? CurrentPrize { get; } = currentPrize;

    /// <summary>目前獎項抽完之後的那一個。</summary>
    public Prize? NextPrize { get; } = nextPrize;

    public IReadOnlyList<Prize> Prizes { get; } = prizes;
}

/// <summary>
/// 抽出了一批待確定候選人。此時他們身上尚未寫入任何狀態。
/// </summary>
public sealed class CandidatesDrawnEventArgs(Prize prize, IReadOnlyList<Participant> candidates) : EventArgs
{
    public Prize Prize { get; } = prize;

    public IReadOnlyList<Participant> Candidates { get; } = candidates;
}

/// <summary>
/// 缺席重抽完成。同時帶著「補抽後的完整名單」與「本次剛被作廢的人」,
/// 動畫層可以據此做出「某幾位脫隊、另外幾位飛入」的效果。
/// </summary>
public sealed class CandidatesReplacedEventArgs(
    Prize prize,
    IReadOnlyList<Participant> candidates,
    IReadOnlyList<Participant> cancelled) : EventArgs
{
    public Prize Prize { get; } = prize;

    /// <summary>補抽後的完整待確定名單。</summary>
    public IReadOnlyList<Participant> Candidates { get; } = candidates;

    /// <summary>本次被標記為缺席作廢的人。</summary>
    public IReadOnlyList<Participant> Cancelled { get; } = cancelled;

    /// <summary>補抽進來的新面孔(<see cref="Candidates"/> 扣掉重抽前就在名單上的人)。</summary>
    public IReadOnlyList<Participant> Newcomers { get; init; } = [];
}

/// <summary>
/// 中獎名單已確認,狀態已寫入 Won。
/// </summary>
/// <remarks>
/// 這個事件在「狀態寫入完成、任何檔案動作開始之前」就觸發,
/// 讓展示畫面能立刻把中獎者轉成金色 —— 而不是等匯出 Excel、產生 PDF、送印全部跑完,
/// 現場才看到畫面突然變色。檔案寫入的結果由 <c>PersistConfirmedResult</c> 的回傳值回報。
/// </remarks>
public sealed class WinnersConfirmedEventArgs(Prize prize, IReadOnlyList<Participant> winners) : EventArgs
{
    public Prize Prize { get; } = prize;

    public IReadOnlyList<Participant> Winners { get; } = winners;
}
