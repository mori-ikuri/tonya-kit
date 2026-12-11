using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.Tests.Sales;

/// <summary>受注と出荷のテストで使い回す、見本の作り方。</summary>
internal static class SalesTestData
{
    public static readonly Guid CustomerId = Guid.CreateVersion7();
    public static readonly Guid ShipToId = Guid.CreateVersion7();
    public static readonly Guid ProductId = Guid.CreateVersion7();
    public static readonly DateOnly OrderDate = new(2027, 1, 4);

    /// <summary>見本の時刻(日本時間の 1/4 の朝)。</summary>
    public static readonly DateTimeOffset Now = new(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(9));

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

    /// <summary>確定した受注(まだ引き当てていない。受注残が12個)。</summary>
    public static SalesOrder Confirmed()
    {
        var order = DraftWithLine();
        Assert.True(order.Confirm().IsSuccess);
        return order;
    }

    /// <summary>確定して、在庫(100個)から全部を引き当てた受注と、その在庫。</summary>
    public static (SalesOrder Order, StockLevel Stock) Allocated()
    {
        var order = Confirmed();
        var stock = Stock(ProductId, 100);
        Assert.Equal(12, StockAllocation.AllocateBackorders(order, [stock]));
        return (order, stock);
    }

    /// <summary>引き当てた分から、出荷待ちの出荷を作る。</summary>
    public static Shipment PendingShipmentFor(SalesOrder order) =>
        Shipment.CreateFor(order, Guid.CreateVersion7(), "SH-2701-0001").Value;

    /// <summary>全部を出荷した受注。</summary>
    public static SalesOrder Shipped()
    {
        var (order, stock) = Allocated();
        Assert.True(PendingShipmentFor(order).Confirm(order, [stock], Now).IsSuccess);
        return order;
    }

    /// <summary>出荷の売上の見本で使う、もう1つの商品(標準の税率)。</summary>
    public static readonly Guid OtherProductId = Guid.CreateVersion7();

    /// <summary>
    /// 出荷の売上(番号は、渡さなければ SA-2701-0001。Id は、渡さなければ新しく作る)。明細は2行:1行目は軽減の商品 24個 × 89.50円(2,148円)、
    /// 2行目は標準の商品 6個 × 178円(1,068円)。売上の日は 2027/1/4。
    /// </summary>
    public static Sale ShippedSale(string number = "SA-2701-0001", Guid? id = null)
    {
        var order = Draft();
        Assert.True(order.ChangeShipTo(ShipToId).IsSuccess);
        Assert.True(order.ReplaceLines(
        [
            new SalesOrderLineInput(ProductId, 24, 89.50m),
            new SalesOrderLineInput(OtherProductId, 6, 178m),
        ]).IsSuccess);
        Assert.True(order.Confirm().IsSuccess);
        var stock = new[] { Stock(ProductId, 240), Stock(OtherProductId, 120, "B-02") };
        Assert.Equal(30, StockAllocation.AllocateBackorders(order, stock));
        var shipment = PendingShipmentFor(order);
        Assert.True(shipment.Confirm(order, stock, Now).IsSuccess);
        var taxCategories = new Dictionary<Guid, TaxCategory>
        {
            [ProductId] = TaxCategory.Reduced,
            [OtherProductId] = TaxCategory.Standard,
        };
        return Sale.CreateFor(shipment, order, taxCategories, id ?? Guid.CreateVersion7(), number, RoundingMode.Floor).Value;
    }

    /// <summary>商品の、ある棚の在庫(調整の受け払いで、数を入れておく)。</summary>
    public static StockLevel Stock(Guid productId, int quantity, string locationCode = "A-01")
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
