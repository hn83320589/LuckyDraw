using LuckyDraw.Core.Models;
using LuckyDraw.Core.Services;

namespace LuckyDraw.Core.Tests;

/// <summary>永遠抽取卡池的第一個元素,用來讓抽出結果可預測。</summary>
internal sealed class FirstItemRandomSource : IRandomSource
{
    public int Next(int exclusiveMax) => 0;
}

/// <summary>依照預先排定的索引序列回傳,用來精確控制抽出的是誰。</summary>
internal sealed class QueuedRandomSource(params int[] indices) : IRandomSource
{
    private readonly Queue<int> _indices = new(indices);

    public int Next(int exclusiveMax)
    {
        if (_indices.Count == 0)
        {
            throw new InvalidOperationException("預排的亂數索引已用盡,測試預期的抽取次數與實際不符。");
        }

        var value = _indices.Dequeue();
        if (value < 0 || value >= exclusiveMax)
        {
            throw new InvalidOperationException($"預排索引 {value} 超出卡池範圍 [0, {exclusiveMax})。");
        }

        return value;
    }
}

internal static class TestData
{
    public static List<Participant> Participants(int count) =>
        [.. Enumerable.Range(1, count).Select(i => new Participant
        {
            Name = $"員工{i}",
            Department = "測試部",
        })];

    public static Prize MainPrize(string name = "三獎", int quantity = 1, int order = 1) =>
        new() { Name = name, Quantity = quantity, Order = order };

    public static Prize BonusPrize(
        string name = "加碼獎", int quantity = 1, int order = 1, bool excludeMainWinners = false) =>
        new()
        {
            Name = name,
            Quantity = quantity,
            Order = order,
            IsBonusRound = true,
            ExcludeMainWinners = excludeMainWinners,
        };
}
