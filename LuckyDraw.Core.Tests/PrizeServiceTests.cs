using System.Reflection;
using LuckyDraw.Core.Models;
using LuckyDraw.Core.Services;

namespace LuckyDraw.Core.Tests;

public class PrizeServiceTests
{
    private static Prize Prize(string name, int order, bool completed = false) =>
        new() { Name = name, Quantity = 1, Order = order, IsCompleted = completed };

    // ---------- 目前進度 ----------

    [Fact]
    public void CurrentProgress_沒有任何完成獎項_為零()
    {
        var service = new PrizeService([Prize("五獎", 1), Prize("四獎", 2)]);

        Assert.Equal(0, service.CurrentProgress);
    }

    [Fact]
    public void CurrentProgress_為已完成獎項中最大的Order()
    {
        var service = new PrizeService([
            Prize("五獎", 1, completed: true),
            Prize("四獎", 2, completed: true),
            Prize("三獎", 3),
            Prize("二獎", 4),
        ]);

        Assert.Equal(2, service.CurrentProgress);
    }

    [Fact]
    public void Prizes_建構時依Order排序()
    {
        var service = new PrizeService([Prize("二獎", 4), Prize("五獎", 1), Prize("三獎", 3)]);

        Assert.Equal(new[] { "五獎", "三獎", "二獎" }, service.Prizes.Select(p => p.Name));
    }

    // ---------- 新增獎項:還沒抽過任何獎 ----------

    [Fact]
    public void AddPrize_清單為空_Order為一()
    {
        var service = new PrizeService();

        var added = service.AddPrize(Prize("特別獎", order: 999));

        Assert.Equal(1, added.Order);
        Assert.Single(service.Prizes);
    }

    [Fact]
    public void AddPrize_還沒抽過任何獎_插在最前面_其餘全部往後挪()
    {
        var five = Prize("五獎", 1);
        var four = Prize("四獎", 2);
        var three = Prize("三獎", 3);
        var service = new PrizeService([five, four, three]);

        var added = service.AddPrize(Prize("特別獎", order: 0));

        Assert.Equal(0, service.CurrentProgress);
        Assert.Equal(1, added.Order);
        Assert.Equal(2, five.Order);
        Assert.Equal(3, four.Order);
        Assert.Equal(4, three.Order);
        Assert.Equal(new[] { "特別獎", "五獎", "四獎", "三獎" }, service.Prizes.Select(p => p.Name));
    }

    // ---------- 新增獎項:已抽過幾個獎 ----------

    [Fact]
    public void AddPrize_已抽過三個獎_插在進度加一的位置_已完成的獎項Order不變()
    {
        var five = Prize("五獎", 1, completed: true);
        var four = Prize("四獎", 2, completed: true);
        var three = Prize("三獎", 3, completed: true);
        var two = Prize("二獎", 4);
        var one = Prize("頭獎", 5);
        var service = new PrizeService([five, four, three, two, one]);

        var added = service.AddPrize(Prize("特別獎", order: 0));

        Assert.Equal(3, service.CurrentProgress);
        Assert.Equal(4, added.Order);

        // 已完成的獎項不受影響
        Assert.Equal(1, five.Order);
        Assert.Equal(2, four.Order);
        Assert.Equal(3, three.Order);
        // 插入位置(含)之後的獎項全部往後挪一位
        Assert.Equal(5, two.Order);
        Assert.Equal(6, one.Order);

        Assert.Equal(
            new[] { "五獎", "四獎", "三獎", "特別獎", "二獎", "頭獎" },
            service.Prizes.Select(p => p.Name));
    }

    [Fact]
    public void AddPrize_所有獎項都抽完_新獎項排在最後()
    {
        var five = Prize("五獎", 1, completed: true);
        var four = Prize("四獎", 2, completed: true);
        var service = new PrizeService([five, four]);

        var added = service.AddPrize(Prize("加碼獎", order: 0));

        Assert.Equal(3, added.Order);
        Assert.Equal(new[] { "五獎", "四獎", "加碼獎" }, service.Prizes.Select(p => p.Name));
    }

    [Fact]
    public void AddPrize_連續新增兩個_後新增者排在先新增者之前()
    {
        var service = new PrizeService([Prize("五獎", 1, completed: true), Prize("四獎", 2)]);

        var first = service.AddPrize(Prize("特別獎A", order: 0));
        var second = service.AddPrize(Prize("特別獎B", order: 0));

        // 規則就是「永遠插在目前進度 + 1」,進度沒推進,後新增者自然頂到前面
        Assert.Equal(2, second.Order);
        Assert.Equal(3, first.Order);
        Assert.Equal(new[] { "五獎", "特別獎B", "特別獎A", "四獎" }, service.Prizes.Select(p => p.Name));
    }

    [Fact]
    public void AddPrize_不接受已標記完成的獎項()
    {
        var service = new PrizeService();

        Assert.Throws<ArgumentException>(() => service.AddPrize(Prize("五獎", 1, completed: true)));
    }

    // ---------- 事件通知 ----------

    [Fact]
    public void AddPrize_觸發PrizesChanged_並帶著排序後的完整清單()
    {
        var service = new PrizeService([Prize("五獎", 1, completed: true), Prize("四獎", 2)]);
        var received = new List<IReadOnlyList<Prize>>();
        service.PrizesChanged += (_, e) => received.Add(e.Prizes);

        service.AddPrize(Prize("特別獎", order: 0));

        var snapshot = Assert.Single(received);
        Assert.Equal(new[] { "五獎", "特別獎", "四獎" }, snapshot.Select(p => p.Name));
    }

    [Fact]
    public void MarkCompleted_推進進度_並觸發PrizesChanged()
    {
        var five = Prize("五獎", 1);
        var service = new PrizeService([five, Prize("四獎", 2)]);
        var raised = 0;
        service.PrizesChanged += (_, _) => raised++;

        service.MarkCompleted(five);

        Assert.Equal(1, service.CurrentProgress);
        Assert.Equal(1, raised);

        // 重複標記不再觸發事件
        service.MarkCompleted(five);
        Assert.Equal(1, raised);
    }

    [Fact]
    public void MarkCompleted_獎項不在清單中_拋出錯誤()
    {
        var service = new PrizeService([Prize("五獎", 1)]);

        Assert.Throws<ArgumentException>(() => service.MarkCompleted(Prize("外來獎", 9)));
    }

    // ---------- 下一個獎項 ----------

    [Fact]
    public void GetNextPrize_回傳未完成獎項中Order最小者()
    {
        var four = Prize("四獎", 2);
        var service = new PrizeService([Prize("五獎", 1, completed: true), four, Prize("三獎", 3)]);

        Assert.Same(four, service.GetNextPrize());
    }

    [Fact]
    public void GetNextPrize_全部抽完_回傳null()
    {
        var service = new PrizeService([Prize("五獎", 1, completed: true)]);

        Assert.Null(service.GetNextPrize());
    }

    [Fact]
    public void AddPrize_在已全部抽完後_成為下一個要抽的獎項()
    {
        var service = new PrizeService([Prize("五獎", 1, completed: true)]);
        Assert.Null(service.GetNextPrize());

        var added = service.AddPrize(Prize("加碼獎", order: 0));

        Assert.Same(added, service.GetNextPrize());
    }

    // ---------- 未完成獎項的上移/下移 ----------

    [Fact]
    public void MoveUp_與前一個未完成獎項交換順序()
    {
        var five = Prize("五獎", 1, completed: true);
        var four = Prize("四獎", 2);
        var three = Prize("三獎", 3);
        var two = Prize("二獎", 4);
        var service = new PrizeService([five, four, three, two]);

        service.MoveUp(three);

        // 三獎往前,跟四獎交換 Order
        Assert.Equal(2, three.Order);
        Assert.Equal(3, four.Order);
        Assert.Equal(new[] { "五獎", "三獎", "四獎", "二獎" }, service.Prizes.Select(p => p.Name));
    }

    [Fact]
    public void MoveDown_與後一個未完成獎項交換順序()
    {
        var five = Prize("五獎", 1, completed: true);
        var four = Prize("四獎", 2);
        var three = Prize("三獎", 3);
        var service = new PrizeService([five, four, three]);

        service.MoveDown(four);

        Assert.Equal(3, four.Order);
        Assert.Equal(2, three.Order);
        Assert.Equal(new[] { "五獎", "三獎", "四獎" }, service.Prizes.Select(p => p.Name));
    }

    [Fact]
    public void MoveUp_已在未完成清單最前面_不動也不跟已完成的交換()
    {
        var five = Prize("五獎", 1, completed: true);
        var four = Prize("四獎", 2);
        var three = Prize("三獎", 3);
        var service = new PrizeService([five, four, three]);

        service.MoveUp(four);   // 四獎是第一個未完成的,往上頂到已完成的五獎

        // 什麼都不該變,尤其五獎的 Order 不能被動到
        Assert.Equal(1, five.Order);
        Assert.Equal(2, four.Order);
        Assert.Equal(3, three.Order);
        Assert.Equal(new[] { "五獎", "四獎", "三獎" }, service.Prizes.Select(p => p.Name));
    }

    [Fact]
    public void MoveDown_已在最後面_不動()
    {
        var four = Prize("四獎", 1);
        var three = Prize("三獎", 2);
        var service = new PrizeService([four, three]);

        service.MoveDown(three);

        Assert.Equal(new[] { "四獎", "三獎" }, service.Prizes.Select(p => p.Name));
    }

    [Fact]
    public void MoveUp_已完成的獎項_拋出錯誤()
    {
        var five = Prize("五獎", 1, completed: true);
        var service = new PrizeService([five, Prize("四獎", 2)]);

        Assert.Throws<InvalidOperationException>(() => service.MoveUp(five));
    }

    [Fact]
    public void 移動只在未完成之間_已完成獎項的Order永遠不變()
    {
        var five = Prize("五獎", 1, completed: true);
        var four = Prize("四獎", 2, completed: true);
        var three = Prize("三獎", 3);
        var two = Prize("二獎", 4);
        var one = Prize("頭獎", 5);
        var service = new PrizeService([five, four, three, two, one]);

        service.MoveDown(three);
        service.MoveUp(one);
        service.MoveDown(two);

        // 兩個已完成的獎項不管怎麼移都維持原 Order
        Assert.Equal(1, five.Order);
        Assert.Equal(2, four.Order);
        // 未完成的三個仍然全部排在已完成之後
        Assert.All(new[] { three, two, one }, p => Assert.True(p.Order > four.Order));
    }

    [Fact]
    public void CanMoveUp與CanMoveDown_正確反映邊界()
    {
        var five = Prize("五獎", 1, completed: true);
        var four = Prize("四獎", 2);
        var three = Prize("三獎", 3);
        var service = new PrizeService([five, four, three]);

        Assert.False(service.CanMoveUp(five));    // 已完成
        Assert.False(service.CanMoveUp(four));     // 未完成清單的第一個
        Assert.True(service.CanMoveDown(four));
        Assert.True(service.CanMoveUp(three));
        Assert.False(service.CanMoveDown(three));  // 未完成清單的最後一個
        Assert.False(service.CanMoveUp(null));
    }

    [Fact]
    public void MoveUp_觸發PrizesChanged()
    {
        var service = new PrizeService([Prize("五獎", 1, completed: true), Prize("四獎", 2), Prize("三獎", 3)]);
        var raised = 0;
        service.PrizesChanged += (_, _) => raised++;

        service.MoveUp(service.Prizes[2]);

        Assert.Equal(1, raised);
    }

    // ---------- 編輯未完成獎項 ----------

    [Fact]
    public void EditPrize_改名稱數量與加碼_並觸發事件()
    {
        var four = Prize("四獎", 1);
        var service = new PrizeService([four]);
        var raised = 0;
        service.PrizesChanged += (_, _) => raised++;

        service.EditPrize(four, "四獎(改)", 8, isBonusRound: true);

        Assert.Equal("四獎(改)", four.Name);
        Assert.Equal(8, four.Quantity);
        Assert.True(four.IsBonusRound);
        Assert.Equal(1, four.Order);   // 順序不變
        Assert.Equal(1, raised);
    }

    [Fact]
    public void EditPrize_已完成的獎項_拋出錯誤()
    {
        var five = Prize("五獎", 1, completed: true);
        var service = new PrizeService([five]);

        Assert.Throws<InvalidOperationException>(() => service.EditPrize(five, "改名", 3, false));
        Assert.Equal("五獎", five.Name);   // 沒被動到
    }

    [Fact]
    public void EditPrize_名稱空白_拋出錯誤()
    {
        var four = Prize("四獎", 1);
        var service = new PrizeService([four]);

        Assert.Throws<ArgumentException>(() => service.EditPrize(four, "   ", 3, false));
    }

    [Fact]
    public void EditPrize_數量小於等於零_拋出錯誤()
    {
        var four = Prize("四獎", 1);
        var service = new PrizeService([four]);

        Assert.Throws<ArgumentException>(() => service.EditPrize(four, "四獎", 0, false));
    }

    [Fact]
    public void EditPrize_名稱前後空白會被去除()
    {
        var four = Prize("四獎", 1);
        var service = new PrizeService([four]);

        service.EditPrize(four, "  四獎  ", 2, false);

        Assert.Equal("四獎", four.Name);
    }

    // ---------- 刪除未完成獎項 ----------

    [Fact]
    public void RemovePrize_從清單移除_並觸發事件()
    {
        var five = Prize("五獎", 1, completed: true);
        var four = Prize("四獎", 2);
        var three = Prize("三獎", 3);
        var service = new PrizeService([five, four, three]);
        var raised = 0;
        service.PrizesChanged += (_, _) => raised++;

        service.RemovePrize(four);

        Assert.Equal(new[] { "五獎", "三獎" }, service.Prizes.Select(p => p.Name));
        Assert.Equal(1, raised);
    }

    [Fact]
    public void RemovePrize_已完成的獎項_拋出錯誤()
    {
        var five = Prize("五獎", 1, completed: true);
        var service = new PrizeService([five, Prize("四獎", 2)]);

        Assert.Throws<InvalidOperationException>(() => service.RemovePrize(five));
        Assert.Contains(five, service.Prizes);   // 沒被移除
    }

    [Fact]
    public void RemovePrize_留下的Order空號不影響後續新增與進度()
    {
        var five = Prize("五獎", 1, completed: true);
        var four = Prize("四獎", 2);
        var three = Prize("三獎", 3);
        var two = Prize("二獎", 4);
        var service = new PrizeService([five, four, three, two]);

        service.RemovePrize(three);   // 移除中間的,Order 3 變成空號

        // 新增仍插在未完成最前(CurrentProgress + 1 = 2),其後全部往後挪
        var added = service.AddPrize(Prize("特別獎", 0));
        Assert.Equal(2, added.Order);
        Assert.Equal("特別獎", service.GetNextPrize()?.Name);
        Assert.Equal(1, service.CurrentProgress);   // 只看已完成的五獎,不受刪除影響
        Assert.Equal(1, five.Order);                // 已完成的五獎不受影響
    }

    // ---------- 架構規則 ----------

    [Fact]
    public void PrizeService_完全不認識ExcelService_新增獎項不可能寫檔()
    {
        // 「新增獎項只更新記憶體,不寫檔案」這條規則靠的是 PrizeService 拿不到任何檔案 IO 的門路。
        // 這個測試防止日後有人為了圖方便把 IExcelService 注進來,讓 AddPrize 偷偷回寫檔案。
        static bool IsExcelDependency(Type type) =>
            typeof(IExcelService).IsAssignableFrom(type) || type == typeof(ExcelService);

        var fieldTypes = typeof(PrizeService)
            .GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(f => f.FieldType);
        Assert.DoesNotContain(fieldTypes, IsExcelDependency);

        var parameterTypes = typeof(PrizeService)
            .GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType);
        Assert.DoesNotContain(parameterTypes, IsExcelDependency);
    }
}
