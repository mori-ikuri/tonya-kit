using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.Tests.Sales;

/// <summary>出荷の状態の移り変わり(出荷待ち → 出荷済み)と、受注とのつながり。</summary>
public class ShipmentTests
{
    private static readonly DateOnly ShippedOn = new(2027, 1, 5);

    [Fact(DisplayName = "確定した受注から、出荷待ちの出荷を作れる")]
    public void CreateFor_ConfirmedOrder_StartsAsPending()
    {
        var order = SalesTestData.Confirmed();
        var id = Guid.CreateVersion7();

        var result = Shipment.CreateFor(order, id, "SH-2701-0001");

        Assert.True(result.IsSuccess);
        var shipment = result.Value;
        Assert.Equal(id, shipment.Id);
        Assert.Equal("SH-2701-0001", shipment.Number);
        Assert.Equal(order.Id, shipment.SalesOrderId);
        Assert.Equal(ShipmentStatus.Pending, shipment.Status);
        Assert.Null(shipment.ShippedOn);
    }

    [Fact(DisplayName = "下書きの受注からは、出荷を作れない")]
    public void CreateFor_DraftOrder_Fails()
    {
        var order = SalesTestData.DraftWithLine();

        var result = Shipment.CreateFor(order, Guid.CreateVersion7(), "SH-2701-0001");

        Assert.Equal(SalesErrors.OrderNotConfirmed, result.Error);
    }

    [Fact(DisplayName = "出荷済みの受注からは、出荷を作れない")]
    public void CreateFor_ShippedOrder_Fails()
    {
        var order = SalesTestData.Shipped();

        var result = Shipment.CreateFor(order, Guid.CreateVersion7(), "SH-2701-0002");

        Assert.Equal(SalesErrors.OrderNotConfirmed, result.Error);
    }

    [Fact(DisplayName = "出荷を確定すると、出荷も受注も出荷済みになる")]
    public void Confirm_PendingShipment_ShipsBothShipmentAndOrder()
    {
        var order = SalesTestData.Confirmed();
        var shipment = SalesTestData.PendingShipmentFor(order);

        var result = shipment.Confirm(order, ShippedOn);

        Assert.True(result.IsSuccess);
        Assert.Equal(ShipmentStatus.Shipped, shipment.Status);
        Assert.Equal(ShippedOn, shipment.ShippedOn);
        Assert.Equal(SalesOrderStatus.Shipped, order.Status);
    }

    [Fact(DisplayName = "出荷済みの出荷は、もう一度は確定できない")]
    public void Confirm_ShippedShipment_FailsAndKeepsDate()
    {
        var order = SalesTestData.Confirmed();
        var shipment = SalesTestData.PendingShipmentFor(order);
        Assert.True(shipment.Confirm(order, ShippedOn).IsSuccess);

        var result = shipment.Confirm(order, ShippedOn.AddDays(1));

        Assert.Equal(SalesErrors.AlreadyShipped, result.Error);
        Assert.Equal(ShippedOn, shipment.ShippedOn);
        Assert.Equal(SalesOrderStatus.Shipped, order.Status);
    }

    [Fact(DisplayName = "ほかの受注を渡しても、出荷は確定できない(どちらも変わらない)")]
    public void Confirm_WithAnotherOrder_FailsAndChangesNothing()
    {
        var order = SalesTestData.Confirmed();
        var another = SalesTestData.Confirmed();
        var shipment = SalesTestData.PendingShipmentFor(order);

        var result = shipment.Confirm(another, ShippedOn);

        Assert.Equal(SalesErrors.OrderMismatch, result.Error);
        Assert.Equal(ShipmentStatus.Pending, shipment.Status);
        Assert.Null(shipment.ShippedOn);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
        Assert.Equal(SalesOrderStatus.Confirmed, another.Status);
    }

    [Fact(DisplayName = "受注がすでに出荷済みなら、出荷待ちの出荷は確定できない(出荷は出荷待ちのまま)")]
    public void Confirm_WhenOrderAlreadyShipped_FailsAndStaysPending()
    {
        // 期0では受注1件に出荷は1つだが、決まりとして、受注が確定でなければ出荷は進まないことを確かめる
        var order = SalesTestData.Confirmed();
        var first = SalesTestData.PendingShipmentFor(order);
        var second = SalesTestData.PendingShipmentFor(order);
        Assert.True(first.Confirm(order, ShippedOn).IsSuccess);

        var result = second.Confirm(order, ShippedOn);

        Assert.Equal(SalesErrors.OrderNotConfirmed, result.Error);
        Assert.Equal(ShipmentStatus.Pending, second.Status);
        Assert.Null(second.ShippedOn);
    }

    [Fact(DisplayName = "出荷待ちの出荷は、取り消せる(出荷待ち → 取消)。取り消した出荷は、確定できない")]
    public void Pending_shipment_can_be_cancelled_and_then_not_confirmed()
    {
        var order = SalesTestData.Confirmed();
        var shipment = SalesTestData.PendingShipmentFor(order);

        Assert.True(shipment.Cancel().IsSuccess);
        Assert.Equal(ShipmentStatus.Cancelled, shipment.Status);

        var confirmed = shipment.Confirm(order, ShippedOn);
        Assert.Equal(SalesErrors.ShipmentCancelled, confirmed.Error);
        Assert.Equal(ShipmentStatus.Cancelled, shipment.Status);
        Assert.Null(shipment.ShippedOn);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
        Assert.Equal(SalesErrors.ShipmentCancelled, shipment.Cancel().Error);
    }

    [Fact(DisplayName = "出荷済みの出荷は、取り消せない")]
    public void Shipped_shipment_cannot_be_cancelled()
    {
        var order = SalesTestData.Confirmed();
        var shipment = SalesTestData.PendingShipmentFor(order);
        Assert.True(shipment.Confirm(order, ShippedOn).IsSuccess);

        Assert.Equal(SalesErrors.AlreadyShipped, shipment.Cancel().Error);
        Assert.Equal(ShipmentStatus.Shipped, shipment.Status);
    }
}
