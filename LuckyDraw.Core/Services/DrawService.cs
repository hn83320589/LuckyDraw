using LuckyDraw.Core.Models;

namespace LuckyDraw.Core.Services;

/// <summary>
/// 抽獎狀態機。負責卡池篩選、隨機抽取、缺席重抽與最終確認,
/// 不碰任何 UI 元件,也不回傳視覺相關資訊。
/// </summary>
public sealed class DrawService
{
    private readonly List<Participant> _participants;
    private readonly IRandomSource _random;

    public DrawService(IEnumerable<Participant> participants, IRandomSource? random = null)
    {
        ArgumentNullException.ThrowIfNull(participants);

        _participants = [.. participants];
        _random = random ?? new CryptoRandomSource();
    }

    /// <summary>全體參加人員(含已中獎與已作廢者)。</summary>
    public IReadOnlyList<Participant> Participants => _participants;

    /// <summary>
    /// 取得指定獎項當下的卡池。只有對應狀態欄位為 <see cref="DrawStatus.NotDrawn"/> 的人在池內,
    /// 缺席作廢者不會回到卡池。加碼場次且 <see cref="Prize.ExcludeMainWinners"/> 開啟時,
    /// 額外排除原抽獎已中獎者。
    /// </summary>
    public IReadOnlyList<Participant> GetAvailablePool(Prize prize)
    {
        ArgumentNullException.ThrowIfNull(prize);

        return [.. _participants.Where(p => IsInPool(p, prize))];
    }

    /// <summary>
    /// 從卡池隨機抽出 <see cref="Prize.Quantity"/> 位候選人,建立一次抽獎場次。
    /// 此時「尚未寫入任何狀態」,中獎者要等到 <see cref="ConfirmWinners"/> 才會落定。
    /// </summary>
    public DrawSession DrawCandidates(Prize prize)
    {
        ArgumentNullException.ThrowIfNull(prize);

        if (prize.Quantity <= 0)
        {
            throw new ArgumentException(
                $"獎項「{prize.Name}」的抽出人數必須大於 0,目前為 {prize.Quantity}。", nameof(prize));
        }

        var session = new DrawSession { Prize = prize };
        session.PendingWinners.AddRange(PickFromPool(session, prize.Quantity));
        return session;
    }

    /// <summary>
    /// 標記缺席者。缺席者的狀態立即寫入 <see cref="DrawStatus.Cancelled"/>
    /// (這是唯一在「待確定」階段就會寫狀態的動作),接著從卡池補抽等量人數。
    /// 作廢者不會回到卡池,因此不可能被重複抽中。
    /// </summary>
    public void MarkAbsent(DrawSession session, IEnumerable<Participant> absentees)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(absentees);
        EnsureNotConfirmed(session);

        var targets = absentees.Distinct().ToList();
        if (targets.Count == 0)
        {
            return;
        }

        foreach (var absentee in targets)
        {
            if (!session.PendingWinners.Contains(absentee))
            {
                throw new ArgumentException(
                    $"「{absentee.Name}」不在待確定名單中,無法標記缺席。", nameof(absentees));
            }
        }

        foreach (var absentee in targets)
        {
            SetStatus(absentee, session.Prize, DrawStatus.Cancelled);
            session.PendingWinners.Remove(absentee);
            session.CancelledParticipants.Add(absentee);
        }

        session.PendingWinners.AddRange(PickFromPool(session, targets.Count));
    }

    /// <summary>
    /// 確認中獎名單。<see cref="DrawSession.PendingWinners"/> 全數寫入 <see cref="DrawStatus.Won"/>。
    /// 產生中獎 Excel、列印、回寫獎項清單都由呼叫端在此之後負責,不屬於本 Service 的職責。
    /// </summary>
    public void ConfirmWinners(DrawSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        EnsureNotConfirmed(session);

        if (session.PendingWinners.Count == 0)
        {
            throw new InvalidOperationException(
                $"獎項「{session.Prize.Name}」的待確定名單是空的,無法確認。");
        }

        foreach (var winner in session.PendingWinners)
        {
            SetStatus(winner, session.Prize, DrawStatus.Won);
        }

        session.IsConfirmed = true;
    }

    /// <summary>
    /// 從卡池抽出指定人數。已在待確定名單中的人雖然狀態仍是 <see cref="DrawStatus.NotDrawn"/>,
    /// 但必須排除,否則補抽時會抽到同一個人兩次。
    /// </summary>
    private List<Participant> PickFromPool(DrawSession session, int count)
    {
        var prize = session.Prize;
        var pool = _participants
            .Where(p => IsInPool(p, prize) && !session.PendingWinners.Contains(p))
            .ToList();

        if (pool.Count < count)
        {
            throw new InvalidOperationException(
                $"獎項「{prize.Name}」卡池人數不足:需要 {count} 位,可抽人數只有 {pool.Count} 位。");
        }

        var picked = new List<Participant>(count);
        for (var i = 0; i < count; i++)
        {
            // Partial Fisher-Yates:抽出後把尾端元素填補到空位,保證每次抽取都是均勻分布。
            var index = _random.Next(pool.Count);
            picked.Add(pool[index]);
            pool[index] = pool[^1];
            pool.RemoveAt(pool.Count - 1);
        }

        return picked;
    }

    private static bool IsInPool(Participant participant, Prize prize)
    {
        if (GetStatus(participant, prize) != DrawStatus.NotDrawn)
        {
            return false;
        }

        if (prize.IsBonusRound && prize.ExcludeMainWinners && participant.MainStatus == DrawStatus.Won)
        {
            return false;
        }

        return true;
    }

    private static char GetStatus(Participant participant, Prize prize) =>
        prize.IsBonusRound ? participant.BonusStatus : participant.MainStatus;

    private static void SetStatus(Participant participant, Prize prize, char status)
    {
        if (prize.IsBonusRound)
        {
            participant.BonusStatus = status;
        }
        else
        {
            participant.MainStatus = status;
        }
    }

    private static void EnsureNotConfirmed(DrawSession session)
    {
        if (session.IsConfirmed)
        {
            throw new InvalidOperationException(
                $"獎項「{session.Prize.Name}」的抽獎場次已確認,不能再變更名單。");
        }
    }
}
