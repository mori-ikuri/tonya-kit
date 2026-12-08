using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.Tests.Sales;

/// <summary>受注と出荷のテストで使い回す、見本の作り方。</summary>
internal static class SalesTestData
{
    public static readonly Guid CustomerId = Guid.CreateVersion7();
    public static readonly Guid ShipToId = Guid.CreateVersion7();
    public static readonly Guid ProductId = Guid.CreateVersion7();
    public static readonly DateOnly OrderDate = new(2027, 1, 4);

    public static SalesOrder Draft() =>
        SalesOrder.CreateDraft(Guid.CreateVersion7(), "SO-2701-0001", CustomerId, OrderDate).Value;

    /// <summary>明細が1行(12個)と、納品先のある下書き(そのまま確定できる)。</summary>
    public static SalesOrder DraftWithLine()
    {
        var order = Draft();
        Assert.True(order.ChangeShipTo(ShipToId).IsSuccess);
        Assert.True(order.ReplaceLines([new SalesOrderLineInput(ProductId, 12, 98m)]).IsSuccess);
        return order;
    }

    public static SalesOrder Confirmed()
    {
        var order = DraftWithLine();
        Assert.True(order.Confirm().IsSuccess);
        return order;
    }

    public static Shipment PendingShipmentFor(SalesOrder order) =>
        Shipment.CreateFor(order, Guid.CreateVersion7(), "SH-2701-0001").Value;

    public static SalesOrder Shipped()
    {
        var order = Confirmed();
        Assert.True(PendingShipmentFor(order).Confirm(order, OrderDate).IsSuccess);
        return order;
    }
}
