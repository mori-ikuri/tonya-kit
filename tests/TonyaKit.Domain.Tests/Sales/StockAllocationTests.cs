using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.Tests.Sales;

/// <summary>
/// 引当と受注残(docs/phase-1.md 1-2 の手順3)。
/// 確定で、使える在庫の範囲で引き当て、足りない分は受注残にする。在庫が増えたら、古い受注から順に引き当て直す。
/// 取り消しで、引当を戻す。在庫の引当の合計は、いつも、出荷を待っている受注の引当の合計と一致する。
/// </summary>
public class StockAllocationTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 13, 9, 0, 0, TimeSpan.FromHours(9));
    private static readonly DateOnly Jan13 = new(2027, 1, 13);
    private static readonly Guid Water = Guid.CreateVersion7();
    private static readonly Guid Tea = Guid.CreateVersion7();

    [Fact(DisplayName = "在庫が足りれば、全部を引き当てる(受注残なし)。使える在庫は、引き当てた分だけ減る")]
    public void Allocates_everything_when_stock_is_enough()
    {
        var order = Confirmed(Jan13, (Water, 12));
        var level = Stock(Water, 30);

        var allocated = StockAllocation.AllocateBackorders(order, [level]);

        Assert.Equal(12, allocated);
        var line = Assert.Single(order.Lines);
        Assert.Equal((12, 0, 0), (line.AllocatedQuantity, line.ShippedQuantity, line.BackorderQuantity));
        Assert.False(order.HasBackorder);
        Assert.Equal((30, 12, 18), (level.Quantity, level.AllocatedQuantity, level.AvailableQuantity));
    }

    [Fact(DisplayName = "在庫が足りなければ、ある分だけ引き当て、足りない分は受注残になる(S07)")]
    public void Shortage_becomes_a_backorder()
    {
        // 見本の P0012 は4本だけ。1ケース(6本)の注文で、2本が受注残になる
        var order = Confirmed(Jan13, (Water, 6));
        var level = Stock(Water, 4);

        var allocated = StockAllocation.AllocateBackorders(order, [level]);

        Assert.Equal(4, allocated);
        var line = Assert.Single(order.Lines);
        Assert.Equal((4, 2), (line.AllocatedQuantity, line.BackorderQuantity));
        Assert.True(order.HasBackorder);
        Assert.Equal((4, 4, 0), (level.Quantity, level.AllocatedQuantity, level.AvailableQuantity));
    }

    [Fact(DisplayName = "在庫が無ければ、何も引き当てず、全部が受注残になる")]
    public void Without_stock_everything_is_a_backorder()
    {
        var order = Confirmed(Jan13, (Water, 6));
        var empty = Stock(Water, 0);

        Assert.Equal(0, StockAllocation.AllocateBackorders(order, [empty]));
        Assert.Equal(0, StockAllocation.AllocateBackorders(order, []));

        Assert.Equal(6, Assert.Single(order.Lines).BackorderQuantity);
        Assert.True(order.HasBackorder);
        Assert.Equal(0, empty.AllocatedQuantity);
    }

    [Fact(DisplayName = "棚が2つあれば、渡された順(棚のコードの順)に使う")]
    public void Uses_stock_levels_in_the_given_order()
    {
        var order = Confirmed(Jan13, (Water, 12));
        var first = Stock(Water, 4, "A-01");
        var second = Stock(Water, 10, "A-02");

        Assert.Equal(12, StockAllocation.AllocateBackorders(order, [first, second]));

        Assert.Equal(4, first.AllocatedQuantity);
        Assert.Equal(8, second.AllocatedQuantity);
    }

    [Fact(DisplayName = "ほかの商品の在庫は使わない")]
    public void Does_not_use_other_products()
    {
        var order = Confirmed(Jan13, (Water, 6));
        var tea = Stock(Tea, 100);

        Assert.Equal(0, StockAllocation.AllocateBackorders(order, [tea]));

        Assert.Equal(6, Assert.Single(order.Lines).BackorderQuantity);
        Assert.Equal(0, tea.AllocatedQuantity);
    }

    [Fact(DisplayName = "明細の順に引き当てる(在庫が足りなければ、下の行が受注残になる)")]
    public void Allocates_lines_in_order()
    {
        var order = Confirmed(Jan13, (Water, 8), (Tea, 5), (Water, 8));
        var water = Stock(Water, 10);
        var tea = Stock(Tea, 5);

        Assert.Equal(15, StockAllocation.AllocateBackorders(order, [water, tea]));

        Assert.Equal([8, 5, 2], order.Lines.Select(line => line.AllocatedQuantity));
        Assert.Equal([0, 0, 6], order.Lines.Select(line => line.BackorderQuantity));
    }

    [Fact(DisplayName = "使える在庫は、ほかの受注が引き当てた分を除いた残り")]
    public void Allocation_of_another_order_is_not_available()
    {
        var first = Confirmed(Jan13, (Water, 10));
        var second = Confirmed(Jan13, (Water, 10));
        var level = Stock(Water, 12);

        Assert.Equal(10, StockAllocation.AllocateBackorders(first, [level]));
        Assert.Equal(2, StockAllocation.AllocateBackorders(second, [level]));

        Assert.Equal(8, Assert.Single(second.Lines).BackorderQuantity);
        Assert.Equal((12, 0), (level.AllocatedQuantity, level.AvailableQuantity));
    }

    [Fact(DisplayName = "出荷を待っていない受注(下書き・取消)に引き当てようとするのは、呼ぶ側のまちがいとして止める")]
    public void Only_open_orders_can_be_allocated()
    {
        var draft = SalesTestData.DraftWithLine();
        var cancelled = Confirmed(Jan13, (Water, 6));
        Assert.True(StockAllocation.Cancel(cancelled, []).IsSuccess);
        var level = Stock(SalesTestData.ProductId, 100);

        Assert.Throws<InvalidOperationException>(() => StockAllocation.AllocateBackorders(draft, [level]));
        Assert.Throws<InvalidOperationException>(() => StockAllocation.AllocateBackorders(cancelled, [level]));
        Assert.Equal(0, level.AllocatedQuantity);
    }

    [Fact(DisplayName = "受注残と言うのは、出荷を待っている受注だけ(下書きは、まだ受注残ではない)")]
    public void Only_open_orders_have_backorders()
    {
        var draft = SalesTestData.DraftWithLine();

        Assert.Equal(12, Assert.Single(draft.Lines).BackorderQuantity);
        Assert.False(draft.IsOpen);
        Assert.False(draft.HasBackorder);
    }

    [Fact(DisplayName = "在庫が増えたら、受注残を、古い受注(受注日の順)から順に引き当て直す(S07)")]
    public void Reallocates_oldest_orders_first()
    {
        var level = Stock(Water, 0);
        var jan15 = Confirmed(new DateOnly(2027, 1, 15), (Water, 6));
        var jan13 = Confirmed(Jan13, (Water, 6));
        var jan14 = Confirmed(new DateOnly(2027, 1, 14), (Water, 6));

        // 入荷の代わりに、在庫を足す(9本:1/13 の6本と、1/14 の3本の分)
        Assert.True(level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, 9, Now).IsSuccess);
        var reallocated = StockAllocation.Reallocate([jan15, jan13, jan14], [level]);

        Assert.Equal([jan13, jan14], reallocated);
        Assert.Equal(0, jan13.Lines[0].BackorderQuantity);
        Assert.Equal(3, jan14.Lines[0].BackorderQuantity);
        Assert.Equal(6, jan15.Lines[0].BackorderQuantity);
        Assert.Equal((9, 0), (level.AllocatedQuantity, level.AvailableQuantity));
    }

    [Fact(DisplayName = "同じ受注日なら、先に登録した受注(Id の順。時刻順の UUID)から引き当て直す")]
    public void Same_day_orders_are_reallocated_in_registration_order()
    {
        var earlier = Confirmed(Jan13, Guid.CreateVersion7(Now), (Water, 6));
        var later = Confirmed(Jan13, Guid.CreateVersion7(Now.AddMinutes(5)), (Water, 6));
        var level = Stock(Water, 6);

        var reallocated = StockAllocation.Reallocate([later, earlier], [level]);

        Assert.Equal([earlier], reallocated);
        Assert.False(earlier.HasBackorder);
        Assert.Equal(6, later.Lines[0].BackorderQuantity);
    }

    [Fact(DisplayName = "引き当て直しは、受注残の無い受注と、取り消した受注をとばす")]
    public void Reallocation_skips_orders_without_backorders()
    {
        var level = Stock(Water, 6);
        var full = Confirmed(Jan13, (Water, 6));
        Assert.Equal(6, StockAllocation.AllocateBackorders(full, [level]));
        var cancelled = Confirmed(Jan13, (Water, 6));
        Assert.True(StockAllocation.Cancel(cancelled, [level]).IsSuccess);
        var waiting = Confirmed(new DateOnly(2027, 1, 20), (Water, 6));

        Assert.True(level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, 6, Now).IsSuccess);
        var reallocated = StockAllocation.Reallocate([full, cancelled, waiting], [level]);

        Assert.Equal([waiting], reallocated);
        Assert.Equal(6, full.Lines[0].AllocatedQuantity);
        Assert.Equal(0, cancelled.Lines[0].AllocatedQuantity);
        Assert.Equal(6, waiting.Lines[0].AllocatedQuantity);
    }

    [Fact(DisplayName = "取り消すと、引当を同じだけ戻し、使える在庫が増える")]
    public void Cancel_releases_the_allocation()
    {
        var order = Confirmed(Jan13, (Water, 12), (Tea, 3));
        var first = Stock(Water, 4, "A-01");
        var second = Stock(Water, 10, "A-02");
        var tea = Stock(Tea, 3);
        Assert.Equal(15, StockAllocation.AllocateBackorders(order, [first, second, tea]));

        var cancelled = StockAllocation.Cancel(order, [first, second, tea]);

        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
        Assert.Equal(SalesOrderStatus.Cancelled, order.Status);
        Assert.All(order.Lines, line => Assert.Equal(0, line.AllocatedQuantity));
        Assert.False(order.HasBackorder);
        Assert.Equal([0, 0, 0], new[] { first, second, tea }.Select(level => level.AllocatedQuantity));
        Assert.Equal([4, 10, 3], new[] { first, second, tea }.Select(level => level.AvailableQuantity));
    }

    [Fact(DisplayName = "取り消しで戻した在庫は、受注残のある受注に引き当て直せる")]
    public void Released_stock_can_be_reallocated()
    {
        var level = Stock(Water, 6);
        var first = Confirmed(Jan13, (Water, 6));
        var second = Confirmed(Jan13, (Water, 4));
        Assert.Equal(6, StockAllocation.AllocateBackorders(first, [level]));
        Assert.Equal(0, StockAllocation.AllocateBackorders(second, [level]));

        Assert.True(StockAllocation.Cancel(first, [level]).IsSuccess);
        var reallocated = StockAllocation.Reallocate([first, second], [level]);

        Assert.Equal([second], reallocated);
        Assert.Equal(4, second.Lines[0].AllocatedQuantity);
        Assert.Equal((4, 2), (level.AllocatedQuantity, level.AvailableQuantity));
    }

    [Fact(DisplayName = "取り消せない受注は、引当を戻さない")]
    public void Not_cancellable_order_keeps_its_allocation()
    {
        var level = Stock(Water, 6);
        var order = Confirmed(Jan13, (Water, 6));
        Assert.Equal(6, StockAllocation.AllocateBackorders(order, [level]));
        Assert.True(StockAllocation.Cancel(order, [level]).IsSuccess);
        var again = Confirmed(Jan13, (Water, 6));
        Assert.Equal(6, StockAllocation.AllocateBackorders(again, [level]));

        // 取り消した受注を、もう一度取り消しても、ほかの受注の引当は動かない
        Assert.Equal(SalesErrors.NotCancellable, StockAllocation.Cancel(order, [level]).Error);
        Assert.Equal(6, level.AllocatedQuantity);
        Assert.Equal(6, again.Lines[0].AllocatedQuantity);
    }

    [Fact(DisplayName = "戻す先の在庫が渡されていなければ、何も変えずに止める(呼ぶ側のまちがい)")]
    public void Cancel_without_the_stock_levels_is_a_caller_mistake()
    {
        var level = Stock(Water, 6);
        var order = Confirmed(Jan13, (Water, 6));
        Assert.Equal(6, StockAllocation.AllocateBackorders(order, [level]));

        Assert.Throws<InvalidOperationException>(() => StockAllocation.Cancel(order, []));

        Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
        Assert.Equal(6, order.Lines[0].AllocatedQuantity);
        Assert.Equal(6, level.AllocatedQuantity);
    }

    [Fact(DisplayName = "引き当てた分は、在庫から減らせない(引当を戻すまで、取り置いたまま)")]
    public void Allocated_stock_cannot_be_taken_away()
    {
        var level = Stock(Water, 10);
        var order = Confirmed(Jan13, (Water, 8));
        Assert.Equal(8, StockAllocation.AllocateBackorders(order, [level]));

        var tooMuch = level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, -3, Now);
        var available = level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, -2, Now);

        Assert.Equal(InventoryErrors.BelowAllocated, tooMuch.Error);
        Assert.True(available.IsSuccess, available.Error?.Message);
        Assert.Equal((8, 8, 0), (level.Quantity, level.AllocatedQuantity, level.AvailableQuantity));
    }

    [Fact(DisplayName = "確定・在庫の追加・引き当て直し・取り消しを重ねても、在庫の引当の合計 = 受注の引当の合計")]
    public void Stock_allocation_always_matches_order_allocation()
    {
        var levels = new[] { Stock(Water, 5, "A-01"), Stock(Water, 3, "A-02"), Stock(Tea, 4, "A-03") };
        var orders = new List<SalesOrder>();

        void Check()
        {
            foreach (var product in new[] { Water, Tea })
            {
                var held = levels.Where(level => level.ProductId == product).Sum(level => level.AllocatedQuantity);
                var allocated = orders
                    .Where(order => order.IsOpen)
                    .SelectMany(order => order.Lines)
                    .Where(line => line.ProductId == product)
                    .Sum(line => line.AllocatedQuantity);
                Assert.Equal(allocated, held);
            }

            Assert.All(levels, level => Assert.InRange(level.AllocatedQuantity, 0, level.Quantity));
            Assert.All(
                orders.SelectMany(order => order.Lines),
                line => Assert.InRange(line.AllocatedQuantity + line.ShippedQuantity, 0, line.Quantity));
        }

        void Confirm(DateOnly date, params (Guid ProductId, int Quantity)[] lines)
        {
            var order = Confirmed(date, lines);
            orders.Add(order);
            StockAllocation.AllocateBackorders(order, levels);
            Check();
        }

        void Add(int index, int quantity)
        {
            Assert.True(levels[index].Record(Guid.CreateVersion7(), StockMovementType.Adjustment, quantity, Now).IsSuccess);
            StockAllocation.Reallocate(orders, levels);
            Check();
        }

        void Cancel(int index)
        {
            Assert.True(StockAllocation.Cancel(orders[index], levels).IsSuccess);
            StockAllocation.Reallocate(orders, levels);
            Check();
        }

        Confirm(Jan13, (Water, 6), (Tea, 2));
        Confirm(Jan13, (Water, 6));
        Confirm(new DateOnly(2027, 1, 14), (Tea, 5), (Water, 1));
        Add(1, 2);
        Cancel(0);
        Add(2, 10);
        Confirm(new DateOnly(2027, 1, 15), (Water, 3));
        Cancel(1);
        Add(0, 20);

        Assert.All(orders.Where(order => order.IsOpen), order => Assert.False(order.HasBackorder));
    }

    /// <summary>確定した受注(明細は入れた順。単価は見本の値)。</summary>
    private static SalesOrder Confirmed(DateOnly orderDate, params (Guid ProductId, int Quantity)[] lines) =>
        Confirmed(orderDate, Guid.CreateVersion7(), lines);

    private static SalesOrder Confirmed(DateOnly orderDate, Guid id, params (Guid ProductId, int Quantity)[] lines)
    {
        var order = SalesOrder.CreateDraft(id, "SO-2701-0001", SalesTestData.CustomerId, orderDate).Value;
        Assert.True(order.ChangeShipTo(SalesTestData.ShipToId).IsSuccess);
        Assert.True(order.ReplaceLines(lines.Select(line => new SalesOrderLineInput(line.ProductId, line.Quantity, 98m))).IsSuccess);
        Assert.True(order.Confirm().IsSuccess);
        return order;
    }

    /// <summary>商品の、ある棚の在庫(調整の受け払いで、数を入れておく)。</summary>
    private static StockLevel Stock(Guid productId, int quantity, string locationCode = "A-01")
    {
        var warehouse = Warehouse.Create(Guid.CreateVersion7(), "W01", "本社倉庫").Value;
        var location = warehouse.AddLocation(Guid.CreateVersion7(), locationCode).Value;
        var level = StockLevel.Open(Guid.CreateVersion7(), productId, location);
        if (quantity > 0)
        {
            Assert.True(level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, quantity, Now).IsSuccess);
        }

        return level;
    }
}
