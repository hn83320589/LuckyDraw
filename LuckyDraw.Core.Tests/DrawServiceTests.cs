using LuckyDraw.Core.Models;
using LuckyDraw.Core.Services;

namespace LuckyDraw.Core.Tests;

public class DrawServiceTests
{
    // ---------- 抽獎與卡池 ----------

    [Fact]
    public void DrawCandidates_待確定階段_不寫入任何狀態()
    {
        var participants = TestData.Participants(10);
        var service = new DrawService(participants);

        var session = service.DrawCandidates(TestData.MainPrize(quantity: 3));

        Assert.Equal(3, session.PendingWinners.Count);
        Assert.All(session.PendingWinners, p => Assert.Equal(DrawStatus.NotDrawn, p.MainStatus));
        Assert.Equal(10, service.GetAvailablePool(TestData.MainPrize()).Count);
    }

    [Fact]
    public void ConfirmWinners_後_卡池人數減少中獎人數()
    {
        var prize = TestData.MainPrize(quantity: 3);
        var service = new DrawService(TestData.Participants(10));
        Assert.Equal(10, service.GetAvailablePool(prize).Count);

        var session = service.DrawCandidates(prize);
        service.ConfirmWinners(session);

        Assert.Equal(7, service.GetAvailablePool(prize).Count);
        Assert.All(session.PendingWinners, p => Assert.Equal(DrawStatus.Won, p.MainStatus));
        Assert.True(session.IsConfirmed);
    }

    [Fact]
    public void DrawCandidates_連續兩場_不會抽到已中獎者()
    {
        var participants = TestData.Participants(6);
        var service = new DrawService(participants);

        var first = service.DrawCandidates(TestData.MainPrize("三獎", quantity: 3));
        service.ConfirmWinners(first);

        var second = service.DrawCandidates(TestData.MainPrize("二獎", quantity: 3));

        Assert.Empty(first.PendingWinners.Intersect(second.PendingWinners));
    }

    [Fact]
    public void DrawCandidates_卡池人數不足_拋出明確錯誤()
    {
        var service = new DrawService(TestData.Participants(2));

        var ex = Assert.Throws<InvalidOperationException>(
            () => service.DrawCandidates(TestData.MainPrize("大獎", quantity: 5)));

        Assert.Contains("大獎", ex.Message);
        Assert.Contains("卡池人數不足", ex.Message);
    }

    [Fact]
    public void DrawCandidates_抽出人數必須大於零()
    {
        var service = new DrawService(TestData.Participants(5));

        Assert.Throws<ArgumentException>(() => service.DrawCandidates(TestData.MainPrize(quantity: 0)));
    }

    // ---------- 缺席重抽 ----------

    [Fact]
    public void MarkAbsent_缺席者立即寫入Cancelled_並補抽等量人數()
    {
        var prize = TestData.MainPrize(quantity: 3);
        var service = new DrawService(TestData.Participants(10));
        var session = service.DrawCandidates(prize);

        var absentees = session.PendingWinners.Take(2).ToList();
        service.MarkAbsent(session, absentees);

        Assert.All(absentees, p => Assert.Equal(DrawStatus.Cancelled, p.MainStatus));
        Assert.Equal(3, session.PendingWinners.Count);
        Assert.Equal(absentees, session.CancelledParticipants);
        // 10 人扣掉 2 位作廢者 = 8,再扣掉 3 位仍在待確定名單者(狀態尚未寫入)
        Assert.Equal(8, service.GetAvailablePool(prize).Count);
    }

    [Fact]
    public void MarkAbsent_缺席者不會回到卡池_也不會被重複抽中()
    {
        var prize = TestData.MainPrize(quantity: 5);

        // 用真實的密碼學亂數重複跑,避免只在某一組固定亂數下碰巧通過
        for (var round = 0; round < 50; round++)
        {
            var service = new DrawService(TestData.Participants(20));
            var session = service.DrawCandidates(prize);

            var absentees = session.PendingWinners.ToList();
            service.MarkAbsent(session, absentees);

            Assert.Equal(5, session.PendingWinners.Count);
            Assert.Empty(session.PendingWinners.Intersect(absentees));
            Assert.DoesNotContain(service.GetAvailablePool(prize), p => absentees.Contains(p));
        }
    }

    [Fact]
    public void MarkAbsent_補抽不會抽到仍留在待確定名單中的人()
    {
        // 留在待確定名單的人狀態仍是 NotDrawn,若補抽時忘了排除他們,
        // 同一個人會出現在名單中兩次、領走兩份獎。刻意把卡池壓到很小以放大這個錯誤。
        var prize = TestData.MainPrize(quantity: 5);

        for (var round = 0; round < 30; round++)
        {
            var service = new DrawService(TestData.Participants(8));
            var session = service.DrawCandidates(prize);

            service.MarkAbsent(session, [session.PendingWinners[0]]);

            Assert.Equal(5, session.PendingWinners.Count);
            Assert.Equal(5, session.PendingWinners.Distinct().Count());
        }
    }

    [Fact]
    public void MarkAbsent_補抽的人選自剩餘卡池()
    {
        var participants = TestData.Participants(4);
        // 第一次抽:index 0 → 員工1。缺席後補抽:剩餘卡池為 [員工2, 員工3, 員工4],index 2 → 員工4
        var service = new DrawService(participants, new QueuedRandomSource(0, 2));
        var session = service.DrawCandidates(TestData.MainPrize(quantity: 1));

        Assert.Equal("員工1", session.PendingWinners.Single().Name);

        service.MarkAbsent(session, session.PendingWinners.ToList());

        Assert.Equal("員工4", session.PendingWinners.Single().Name);
        Assert.Equal(DrawStatus.Cancelled, participants[0].MainStatus);
    }

    [Fact]
    public void MarkAbsent_多次重抽_每次都補到滿()
    {
        var prize = TestData.MainPrize(quantity: 3);
        var service = new DrawService(TestData.Participants(12));
        var session = service.DrawCandidates(prize);

        service.MarkAbsent(session, [session.PendingWinners[0]]);
        service.MarkAbsent(session, [session.PendingWinners[0], session.PendingWinners[1]]);

        Assert.Equal(3, session.PendingWinners.Count);
        Assert.Equal(3, session.PendingWinners.Distinct().Count());
        Assert.Equal(3, session.CancelledParticipants.Count);
        Assert.Empty(session.PendingWinners.Intersect(session.CancelledParticipants));
    }

    [Fact]
    public void MarkAbsent_只影響對應場次的狀態欄位()
    {
        var participants = TestData.Participants(5);
        var service = new DrawService(participants);
        var session = service.DrawCandidates(TestData.MainPrize(quantity: 1));

        var absentee = session.PendingWinners[0];
        service.MarkAbsent(session, [absentee]);

        Assert.Equal(DrawStatus.Cancelled, absentee.MainStatus);
        Assert.Equal(DrawStatus.NotDrawn, absentee.BonusStatus);
    }

    [Fact]
    public void MarkAbsent_對象不在待確定名單_拋出錯誤()
    {
        var participants = TestData.Participants(5);
        var service = new DrawService(participants);
        var session = service.DrawCandidates(TestData.MainPrize(quantity: 1));

        var outsider = participants.First(p => !session.PendingWinners.Contains(p));

        Assert.Throws<ArgumentException>(() => service.MarkAbsent(session, [outsider]));
    }

    [Fact]
    public void MarkAbsent_已確認的場次_不能再變更()
    {
        var service = new DrawService(TestData.Participants(5));
        var session = service.DrawCandidates(TestData.MainPrize(quantity: 1));
        service.ConfirmWinners(session);

        Assert.Throws<InvalidOperationException>(() => service.MarkAbsent(session, [session.PendingWinners[0]]));
        Assert.Throws<InvalidOperationException>(() => service.ConfirmWinners(session));
    }

    // ---------- 加碼場次 ----------

    [Fact]
    public void 加碼池與原抽獎池互相獨立_原抽獎中獎不影響加碼池()
    {
        var mainPrize = TestData.MainPrize(quantity: 4);
        var bonusPrize = TestData.BonusPrize(excludeMainWinners: false);
        var service = new DrawService(TestData.Participants(10));

        service.ConfirmWinners(service.DrawCandidates(mainPrize));

        Assert.Equal(6, service.GetAvailablePool(mainPrize).Count);
        Assert.Equal(10, service.GetAvailablePool(bonusPrize).Count);
    }

    [Fact]
    public void 加碼池與原抽獎池互相獨立_加碼中獎與作廢不影響原抽獎池()
    {
        var mainPrize = TestData.MainPrize(quantity: 1);
        var bonusPrize = TestData.BonusPrize(quantity: 3);
        var service = new DrawService(TestData.Participants(10));

        var bonusSession = service.DrawCandidates(bonusPrize);
        service.MarkAbsent(bonusSession, [bonusSession.PendingWinners[0]]);
        service.ConfirmWinners(bonusSession);

        // 加碼場次:10 人扣掉 3 位中獎 + 1 位作廢 = 6
        Assert.Equal(6, service.GetAvailablePool(bonusPrize).Count);
        // 原抽獎完全不受影響
        Assert.Equal(10, service.GetAvailablePool(mainPrize).Count);
        Assert.All(service.Participants, p => Assert.Equal(DrawStatus.NotDrawn, p.MainStatus));
    }

    [Fact]
    public void ExcludeMainWinners_開啟時_加碼池排除原抽獎中獎者()
    {
        var mainPrize = TestData.MainPrize(quantity: 4);
        var service = new DrawService(TestData.Participants(10));
        var mainSession = service.DrawCandidates(mainPrize);
        service.ConfirmWinners(mainSession);

        var bonusPrize = TestData.BonusPrize(excludeMainWinners: true);
        var bonusPool = service.GetAvailablePool(bonusPrize);

        Assert.Equal(6, bonusPool.Count);
        Assert.Empty(bonusPool.Intersect(mainSession.PendingWinners));
    }

    [Fact]
    public void ExcludeMainWinners_關閉時_加碼池不排除原抽獎中獎者()
    {
        var mainPrize = TestData.MainPrize(quantity: 4);
        var service = new DrawService(TestData.Participants(10));
        var mainSession = service.DrawCandidates(mainPrize);
        service.ConfirmWinners(mainSession);

        var bonusPrize = TestData.BonusPrize(excludeMainWinners: false);
        var bonusPool = service.GetAvailablePool(bonusPrize);

        Assert.Equal(10, bonusPool.Count);
        Assert.Equal(4, bonusPool.Intersect(mainSession.PendingWinners).Count());
    }

    [Fact]
    public void ExcludeMainWinners_可在抽獎前切換_不是寫死的規則()
    {
        var service = new DrawService(TestData.Participants(10));
        service.ConfirmWinners(service.DrawCandidates(TestData.MainPrize(quantity: 4)));

        var bonusPrize = TestData.BonusPrize(excludeMainWinners: false);
        Assert.Equal(10, service.GetAvailablePool(bonusPrize).Count);

        bonusPrize.ExcludeMainWinners = true;
        Assert.Equal(6, service.GetAvailablePool(bonusPrize).Count);

        bonusPrize.ExcludeMainWinners = false;
        Assert.Equal(10, service.GetAvailablePool(bonusPrize).Count);
    }

    [Fact]
    public void ExcludeMainWinners_開啟時_原抽獎的作廢者仍在加碼池中()
    {
        var service = new DrawService(TestData.Participants(10));
        var mainSession = service.DrawCandidates(TestData.MainPrize(quantity: 2));
        var absentee = mainSession.PendingWinners[0];
        service.MarkAbsent(mainSession, [absentee]);

        var bonusPool = service.GetAvailablePool(TestData.BonusPrize(excludeMainWinners: true));

        // 只排除 MainStatus 為 Won 的人,缺席作廢者(Cancelled)不受影響
        Assert.Contains(absentee, bonusPool);
        Assert.Equal(10, bonusPool.Count);
    }

    // ---------- 隨機來源 ----------

    [Fact]
    public void 預設使用密碼學亂數_抽出結果不固定()
    {
        var firstPicks = new HashSet<string>();

        for (var round = 0; round < 60; round++)
        {
            var service = new DrawService(TestData.Participants(50));
            var session = service.DrawCandidates(TestData.MainPrize(quantity: 1));
            firstPicks.Add(session.PendingWinners[0].Name);
        }

        // 60 次抽 50 人中的 1 位,若實作退化成固定順序這裡會只有 1 種結果
        Assert.True(firstPicks.Count > 1, "抽獎結果應隨機分布,不應每次都抽到同一人。");
    }

    [Fact]
    public void 抽取邏輯不會遺漏卡池尾端的人()
    {
        var participants = TestData.Participants(3);
        // partial Fisher-Yates 會把尾端元素搬到被抽走的位置,這裡驗證搬移後仍抽得到原尾端的人
        var service = new DrawService(participants, new QueuedRandomSource(0, 0));
        var session = service.DrawCandidates(TestData.MainPrize(quantity: 2));

        Assert.Equal(new[] { "員工1", "員工3" }, session.PendingWinners.Select(p => p.Name));
    }
}
