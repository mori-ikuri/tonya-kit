using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.Tests.Sales;

/// <summary>
/// 出荷(docs/phase-1.md 1-2 の手順4)。状態は「出荷待ち → 出荷済み」(受注の取り消しでは「出荷待ち → 取消」)。
/// 出荷待ちは、引き当てた分から作る。確定すると、在庫と引当が減り、受注は一部出荷か出荷済みになる(分けて出荷)。
/// </summary>
public class ShipmentTests
{
    /// <summary>出荷を確定する時刻。UTC では 1/5 の夜、日本時間では 1/6 の朝。</summary>
    private static readonly DateTimeOffset ShippedAt = new(2027, 1, 5, 23, 30, 0, TimeSpan.Zero);

    private static readonly Guid Tea = Guid.CreateVersion7();
    private static readonly Guid Soap = Guid.CreateVersion7();

    [Fact(DisplayName = "引き当てた分から、出荷待ちの出荷を作る(明細は、引当のある受注の明細ごと)")]
    public void CreateFor_takes_the_allocated_quantities()
    {
        var order = Confirmed((Tea, 12), (Soap, 5));
        Assert.Equal(15, StockAllocation.AllocateBackorders(
            order, [SalesTestData.Stock(Tea, 12), SalesTestData.Stock(Soap, 3)]));
        var id = Guid.CreateVersion7();

        var result = Shipment.CreateFor(order, id, "SH-2701-0001");

        Assert.True(result.IsSuccess, result.Error?.Message);
        var shipment = result.Value;
        Assert.Equal(id, shipment.Id);
        Assert.Equal("SH-2701-0001", shipment.Number);
        Assert.Equal(order.Id, shipment.SalesOrderId);
        Assert.Equal(ShipmentStatus.Pending, shipment.Status);
        Assert.Null(shipment.ShippedOn);
        Assert.Equal([1, 2], shipment.Lines.Select(line => line.LineNumber));
        Assert.Equal(order.Lines.Select(line => line.Id), shipment.Lines.Select(line => line.SalesOrderLineId));
        Assert.Equal([12, 3], shipment.Lines.Select(line => line.Quantity));
    }

    [Fact(DisplayName = "引き当てた分が無ければ、出荷待ちは作らない(受注残だけでは出荷できない)")]
    public void CreateFor_without_allocation_fails()
    {
        var order = SalesTestData.Confirmed();

        var result = Shipment.CreateFor(order, Guid.CreateVersion7(), "SH-2701-0001");

        Assert.Equal(SalesErrors.NothingToShip, result.Error);
    }

    [Fact(DisplayName = "引当の無い明細は、出荷の明細に入れない")]
    public void CreateFor_skips_lines_without_allocation()
    {
        var order = Confirmed((Tea, 12), (Soap, 5));
        Assert.Equal(5, StockAllocation.AllocateBackorders(order, [SalesTestData.Stock(Soap, 10)]));

        var shipment = SalesTestData.PendingShipmentFor(order);

        var line = Assert.Single(shipment.Lines);
        Assert.Equal((1, order.Lines[1].Id, 5), (line.LineNumber, line.SalesOrderLineId, line.Quantity));
    }

    [Fact(DisplayName = "下書き・出荷済み・取り消した受注からは、出荷を作れない")]
    public void CreateFor_needs_an_open_order()
    {
        var cancelled = SalesTestData.Confirmed();
        Assert.True(StockAllocation.Cancel(cancelled, []).IsSuccess);

        Assert.Equal(SalesErrors.OrderNotConfirmed, Shipment.CreateFor(SalesTestData.DraftWithLine(), Guid.CreateVersion7(), "SH-2701-0001").Error);
        Assert.Equal(SalesErrors.OrderNotConfirmed, Shipment.CreateFor(SalesTestData.Shipped(), Guid.CreateVersion7(), "SH-2701-0001").Error);
        Assert.Equal(SalesErrors.OrderNotConfirmed, Shipment.CreateFor(cancelled, Guid.CreateVersion7(), "SH-2701-0001").Error);
    }

    [Fact(DisplayName = "出荷を確定すると、出荷も受注も出荷済みになり、在庫と引当が同じだけ減る(使える在庫は変わらない)")]
    public void Confirm_ships_everything()
    {
        var (order, stock) = SalesTestData.Allocated();
        var shipment = SalesTestData.PendingShipmentFor(order);

        var result = shipment.Confirm(order, [stock], ShippedAt);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(ShipmentStatus.Shipped, shipment.Status);
        Assert.Equal(new DateOnly(2027, 1, 6), shipment.ShippedOn);
        Assert.Equal(SalesOrderStatus.Shipped, order.Status);
        var line = Assert.Single(order.Lines);
        Assert.Equal((0, 12, 0), (line.AllocatedQuantity, line.ShippedQuantity, line.BackorderQuantity));
        Assert.Equal((88, 0, 88), (stock.Quantity, stock.AllocatedQuantity, stock.AvailableQuantity));
    }

    [Fact(DisplayName = "在庫が足りずに一部だけ出すと、受注は一部出荷。残りは引き当て直して、次の出荷で出す(分けて出荷・S07)")]
    public void Partial_shipments_complete_the_order()
    {
        // 6本の注文に、在庫は4本。4本を引き当てて出荷し、2本は受注残
        var order = Confirmed((Tea, 6));
        var stock = SalesTestData.Stock(Tea, 4);
        Assert.Equal(4, StockAllocation.AllocateBackorders(order, [stock]));
        var first = SalesTestData.PendingShipmentFor(order);

        Assert.True(first.Confirm(order, [stock], ShippedAt).IsSuccess);

        Assert.Equal(SalesOrderStatus.PartiallyShipped, order.Status);
        Assert.Equal((0, 4, 2), (order.Lines[0].AllocatedQuantity, order.Lines[0].ShippedQuantity, order.Lines[0].BackorderQuantity));
        Assert.True(order.HasBackorder);
        Assert.Equal((0, 0), (stock.Quantity, stock.AllocatedQuantity));

        // 入荷の代わりに在庫を足し、残りの2本を引き当て直して、2回めの出荷で出す
        Assert.True(stock.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, 5, ShippedAt).IsSuccess);
        Assert.Equal([order], StockAllocation.Reallocate([order], [stock]));
        var second = Shipment.CreateFor(order, Guid.CreateVersion7(), "SH-2701-0002").Value;
        Assert.Equal([2], second.Lines.Select(line => line.Quantity));

        Assert.True(second.Confirm(order, [stock], ShippedAt.AddDays(2)).IsSuccess);

        Assert.Equal(SalesOrderStatus.Shipped, order.Status);
        Assert.Equal((0, 6, 0), (order.Lines[0].AllocatedQuantity, order.Lines[0].ShippedQuantity, order.Lines[0].BackorderQuantity));
        Assert.Equal((3, 0, 3), (stock.Quantity, stock.AllocatedQuantity, stock.AvailableQuantity));
        Assert.Equal(new DateOnly(2027, 1, 8), second.ShippedOn);
    }

    [Fact(DisplayName = "明細の一部だけを出しても、一部出荷になる(引当の無い明細は、受注残のまま残る)")]
    public void Shipping_some_lines_is_a_partial_shipment()
    {
        var order = Confirmed((Tea, 6), (Soap, 3));
        var tea = SalesTestData.Stock(Tea, 6);
        Assert.Equal(6, StockAllocation.AllocateBackorders(order, [tea]));

        Assert.True(SalesTestData.PendingShipmentFor(order).Confirm(order, [tea], ShippedAt).IsSuccess);

        Assert.Equal(SalesOrderStatus.PartiallyShipped, order.Status);
        Assert.Equal([6, 0], order.Lines.Select(line => line.ShippedQuantity));
        Assert.Equal([0, 3], order.Lines.Select(line => line.BackorderQuantity));
    }

    [Fact(DisplayName = "出荷待ちの明細は、引当が増えたら、そろえ直す(同じ出荷に足す)")]
    public void Pending_lines_follow_the_allocation()
    {
        var order = Confirmed((Tea, 6), (Soap, 3));
        var tea = SalesTestData.Stock(Tea, 4);
        var soap = SalesTestData.Stock(Soap, 0);
        Assert.Equal(4, StockAllocation.AllocateBackorders(order, [tea, soap]));
        var shipment = SalesTestData.PendingShipmentFor(order);
        var firstLineId = shipment.Lines[0].Id;

        // 中身が変わらなければ、何もしない(明細を作り直さない)
        Assert.True(shipment.SyncWithAllocation(order).IsSuccess);
        Assert.Equal(firstLineId, Assert.Single(shipment.Lines).Id);

        Assert.True(tea.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, 2, ShippedAt).IsSuccess);
        Assert.True(soap.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, 3, ShippedAt).IsSuccess);
        Assert.Equal([order], StockAllocation.Reallocate([order], [tea, soap]));
        var synced = shipment.SyncWithAllocation(order);

        Assert.True(synced.IsSuccess, synced.Error?.Message);
        Assert.Equal([1, 2], shipment.Lines.Select(line => line.LineNumber));
        Assert.Equal([6, 3], shipment.Lines.Select(line => line.Quantity));
    }

    [Fact(DisplayName = "出荷済み・取り消した出荷や、ほかの受注には、明細をそろえ直さない")]
    public void Only_pending_shipments_follow_the_allocation()
    {
        var (order, stock) = SalesTestData.Allocated();
        var shipped = SalesTestData.PendingShipmentFor(order);
        Assert.True(shipped.Confirm(order, [stock], ShippedAt).IsSuccess);
        var (another, _) = SalesTestData.Allocated();
        var cancelled = SalesTestData.PendingShipmentFor(another);
        Assert.True(cancelled.Cancel().IsSuccess);

        Assert.Equal(SalesErrors.AlreadyShipped, shipped.SyncWithAllocation(order).Error);
        Assert.Equal(SalesErrors.ShipmentCancelled, cancelled.SyncWithAllocation(another).Error);
        Assert.Equal(SalesErrors.OrderMismatch, SalesTestData.PendingShipmentFor(another).SyncWithAllocation(order).Error);
        Assert.Equal([12], shipped.Lines.Select(line => line.Quantity));
    }

    [Fact(DisplayName = "棚が2つあれば、渡された順に、引当のある在庫から減らす")]
    public void Confirm_takes_stock_in_the_given_order()
    {
        var order = Confirmed((Tea, 10));
        var first = SalesTestData.Stock(Tea, 4, "A-01");
        var second = SalesTestData.Stock(Tea, 10, "A-02");
        Assert.Equal(10, StockAllocation.AllocateBackorders(order, [first, second]));

        Assert.True(SalesTestData.PendingShipmentFor(order).Confirm(order, [first, second], ShippedAt).IsSuccess);

        Assert.Equal((0, 0), (first.Quantity, first.AllocatedQuantity));
        Assert.Equal((4, 0), (second.Quantity, second.AllocatedQuantity));
    }

    [Fact(DisplayName = "出荷済みの出荷は、もう一度は確定できない")]
    public void Confirm_twice_fails_and_keeps_the_date()
    {
        var (order, stock) = SalesTestData.Allocated();
        var shipment = SalesTestData.PendingShipmentFor(order);
        Assert.True(shipment.Confirm(order, [stock], ShippedAt).IsSuccess);

        var result = shipment.Confirm(order, [stock], ShippedAt.AddDays(1));

        Assert.Equal(SalesErrors.AlreadyShipped, result.Error);
        Assert.Equal(new DateOnly(2027, 1, 6), shipment.ShippedOn);
        Assert.Equal(88, stock.Quantity);
    }

    [Fact(DisplayName = "ほかの受注を渡しても、出荷は確定できない(どちらも、在庫も変わらない)")]
    public void Confirm_with_another_order_changes_nothing()
    {
        var (order, stock) = SalesTestData.Allocated();
        var (another, anotherStock) = SalesTestData.Allocated();
        var shipment = SalesTestData.PendingShipmentFor(order);

        var result = shipment.Confirm(another, [stock, anotherStock], ShippedAt);

        Assert.Equal(SalesErrors.OrderMismatch, result.Error);
        Assert.Equal(ShipmentStatus.Pending, shipment.Status);
        Assert.Null(shipment.ShippedOn);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
        Assert.Equal(SalesOrderStatus.Confirmed, another.Status);
        Assert.Equal((100, 12), (stock.Quantity, stock.AllocatedQuantity));
    }

    [Fact(DisplayName = "受注が出荷済みなら、出荷待ちの出荷は確定できない(出荷は出荷待ちのまま。在庫も変わらない)")]
    public void Confirm_when_the_order_is_already_shipped_fails()
    {
        // 受注1件の出荷待ちは1つだが、決まりとして、出荷を待っていない受注の出荷は進まないことを確かめる
        // (1-1 の同じテストを、引当のある形に書き直したもの)
        var (order, stock) = SalesTestData.Allocated();
        var first = SalesTestData.PendingShipmentFor(order);
        var second = SalesTestData.PendingShipmentFor(order);
        Assert.True(first.Confirm(order, [stock], ShippedAt).IsSuccess);
        Assert.Equal(SalesOrderStatus.Shipped, order.Status);

        var result = second.Confirm(order, [stock], ShippedAt);

        Assert.Equal(SalesErrors.OrderNotConfirmed, result.Error);
        Assert.Equal(ShipmentStatus.Pending, second.Status);
        Assert.Null(second.ShippedOn);
        Assert.Equal((88, 0), (stock.Quantity, stock.AllocatedQuantity));
    }

    [Fact(DisplayName = "引当のある在庫が渡されていないのは、呼ぶ側のまちがいとして止める(何も変えない)")]
    public void Confirm_without_the_stock_is_a_caller_mistake()
    {
        var (order, stock) = SalesTestData.Allocated();
        var shipment = SalesTestData.PendingShipmentFor(order);

        Assert.Throws<InvalidOperationException>(() => shipment.Confirm(order, [], ShippedAt));

        Assert.Equal(ShipmentStatus.Pending, shipment.Status);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
        Assert.Equal((12, 0), (order.Lines[0].AllocatedQuantity, order.Lines[0].ShippedQuantity));
        Assert.Equal((100, 12), (stock.Quantity, stock.AllocatedQuantity));
    }

    [Fact(DisplayName = "出荷待ちの出荷は、取り消せる(出荷待ち → 取消)。取り消した出荷は、確定できない")]
    public void Pending_shipment_can_be_cancelled_and_then_not_confirmed()
    {
        var (order, stock) = SalesTestData.Allocated();
        var shipment = SalesTestData.PendingShipmentFor(order);

        Assert.True(shipment.Cancel().IsSuccess);
        Assert.Equal(ShipmentStatus.Cancelled, shipment.Status);

        var confirmed = shipment.Confirm(order, [stock], ShippedAt);
        Assert.Equal(SalesErrors.ShipmentCancelled, confirmed.Error);
        Assert.Equal(ShipmentStatus.Cancelled, shipment.Status);
        Assert.Null(shipment.ShippedOn);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
        Assert.Equal(SalesErrors.ShipmentCancelled, shipment.Cancel().Error);
    }

    [Fact(DisplayName = "出荷済みの出荷は、取り消せない。一部出荷の受注も、取り消せない")]
    public void Shipped_shipment_and_partially_shipped_order_cannot_be_cancelled()
    {
        var order = Confirmed((Tea, 6));
        var stock = SalesTestData.Stock(Tea, 4);
        Assert.Equal(4, StockAllocation.AllocateBackorders(order, [stock]));
        var shipment = SalesTestData.PendingShipmentFor(order);
        Assert.True(shipment.Confirm(order, [stock], ShippedAt).IsSuccess);

        Assert.Equal(SalesErrors.AlreadyShipped, shipment.Cancel().Error);
        Assert.Equal(ShipmentStatus.Shipped, shipment.Status);
        Assert.Equal(SalesErrors.NotCancellable, StockAllocation.Cancel(order, [stock]).Error);
        Assert.Equal(SalesOrderStatus.PartiallyShipped, order.Status);
    }

    /// <summary>確定した受注(明細は入れた順。まだ引き当てていない)。</summary>
    private static SalesOrder Confirmed(params (Guid ProductId, int Quantity)[] lines)
    {
        var order = SalesTestData.Draft();
        Assert.True(order.ChangeShipTo(SalesTestData.ShipToId).IsSuccess);
        Assert.True(order.ReplaceLines(lines.Select(line => new SalesOrderLineInput(line.ProductId, line.Quantity, 98m))).IsSuccess);
        Assert.True(order.Confirm().IsSuccess);
        return order;
    }
}
