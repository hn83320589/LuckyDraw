using LuckyDraw.Core.Services;

namespace LuckyDraw.Core.Tests;

public class AnimationTimingServiceTests
{
    private readonly AnimationTimingService _service = new();

    [Theory]
    [InlineData(1, 11.0, 3.0)]
    [InlineData(2, 8.5, 2.0)]
    [InlineData(4, 8.5, 2.0)]
    [InlineData(5, 8.0, 1.5)]
    [InlineData(10, 8.0, 1.5)]
    [InlineData(11, 8.0, 1.0)]
    [InlineData(50, 8.0, 1.0)]
    public void GetTiming_依人數區間回傳基準秒數(int count, double total, double buffer)
    {
        var timing = _service.GetTiming(count);

        Assert.Equal(total, timing.TotalSeconds);
        Assert.Equal(buffer, timing.HeadBufferSeconds);
        Assert.Equal(buffer, timing.TailBufferSeconds);
    }

    [Theory]
    [InlineData(1, 5.0)]      // (11 - 3 - 3) / 1
    [InlineData(3, 1.5)]      // (8.5 - 2 - 2) / 3
    [InlineData(10, 0.5)]     // (8 - 1.5 - 1.5) / 10
    [InlineData(20, 0.3)]     // (8 - 1 - 1) / 20
    public void GetTiming_單筆間隔等於扣掉頭尾緩衝後平均分配(int count, double expectedInterval)
    {
        var timing = _service.GetTiming(count);

        Assert.Equal(expectedInterval, timing.PerItemIntervalSeconds, precision: 6);
    }

    [Fact]
    public void GetTiming_十人以上_間隔等於六秒除以人數()
    {
        // CLAUDE.md 對 10 人以上明寫「間隔 = 6 秒 ÷ 人數」
        foreach (var count in new[] { 11, 12, 20, 30, 100 })
        {
            var timing = _service.GetTiming(count);
            Assert.Equal(6.0 / count, timing.PerItemIntervalSeconds, precision: 6);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(25)]
    public void GetTiming_頭部緩衝加上所有間隔加上尾部緩衝_剛好等於總秒數(int count)
    {
        var timing = _service.GetTiming(count);

        var reconstructed =
            timing.HeadBufferSeconds + (timing.PerItemIntervalSeconds * count) + timing.TailBufferSeconds;

        Assert.Equal(timing.TotalSeconds, reconstructed, precision: 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GetTiming_人數必須大於零(int count) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => _service.GetTiming(count));

    [Fact]
    public void GetTiming_人數越多_單筆間隔越短()
    {
        var intervals = new[] { 5, 10, 20, 50 }.Select(c => _service.GetTiming(c).PerItemIntervalSeconds).ToList();

        Assert.Equal(intervals.OrderByDescending(i => i), intervals);
    }
}
