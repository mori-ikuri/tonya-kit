using TonyaKit.Domain.Sales;
using static TonyaKit.Domain.Tests.Sales.SalesTestData;

namespace TonyaKit.Domain.Tests.Sales;

public class SaleTests
{
    private static readonly Guid OtherProductId = Guid.CreateVersion7();

    [Fact(DisplayName = "売上は、確定した出荷から作る。明細は出荷の明細ごと、単価は受注の単価、売上の日は出荷日、得意先は受注の得意先")]
    public void Sale_is_made_from_a_shipped_shipment()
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
        var id = Guid.CreateVersion7();

        var sale = Sale.CreateFor(shipment, order, id, "SA-2701-0001", RoundingMode.Floor).Value;

        Assert.Equal(id, sale.Id);
        Assert.Equal("SA-2701-0001", sale.Number);
        Assert.Equal(shipment.Id, sale.ShipmentId);
        Assert.Equal(order.Id, sale.SalesOrderId);
        Assert.Equal(CustomerId, sale.CustomerId);
        Assert.Equal(new DateOnly(2027, 1, 4), sale.SalesDate);
        Assert.Equal(
            [(1, ProductId, 24, 89.50m, 2148m), (2, OtherProductId, 6, 178m, 1068m)],
            sale.Lines.Select(line => (line.LineNumber, line.ProductId, line.Quantity, line.UnitPrice, line.Amount)));
        Assert.Equal(3216m, sale.TotalAmount);
    }

    public static TheoryData<decimal, int, RoundingMode, decimal> RoundingCases => new()
    {
        // 72.50 × 3 = 217.5
        { 72.50m, 3, RoundingMode.Floor, 217m },
        { 72.50m, 3, RoundingMode.HalfUp, 218m },
        { 72.50m, 3, RoundingMode.Ceiling, 218m },

        // 33.33 × 7 = 233.31(四捨五入でも切り捨てになる側)
        { 33.33m, 7, RoundingMode.Floor, 233m },
        { 33.33m, 7, RoundingMode.HalfUp, 233m },
        { 33.33m, 7, RoundingMode.Ceiling, 234m },

        // 89.50 × 24 = 2148(端数が無ければ、どの端数処理でも同じ)
        { 89.50m, 24, RoundingMode.Floor, 2148m },
        { 89.50m, 24, RoundingMode.HalfUp, 2148m },
        { 89.50m, 24, RoundingMode.Ceiling, 2148m },
    };

    [Theory(DisplayName = "行の金額は、数量 × 単価を、会社の設定の端数処理で円に丸める")]
    [MemberData(nameof(RoundingCases))]
    public void Line_amount_is_rounded_with_the_company_rounding_mode(
        decimal unitPrice, int quantity, RoundingMode roundingMode, decimal expected)
    {
        var order = Draft();
        Assert.True(order.ChangeShipTo(ShipToId).IsSuccess);
        Assert.True(order.ReplaceLines([new SalesOrderLineInput(ProductId, quantity, unitPrice)]).IsSuccess);
        Assert.True(order.Confirm().IsSuccess);
        var stock = Stock(ProductId, 100);
        StockAllocation.AllocateBackorders(order, [stock]);
        var shipment = PendingShipmentFor(order);
        Assert.True(shipment.Confirm(order, [stock], Now).IsSuccess);

        var sale = Sale.CreateFor(shipment, order, Guid.CreateVersion7(), "SA-2701-0001", roundingMode).Value;

        Assert.Equal(expected, Assert.Single(sale.Lines).Amount);
        Assert.Equal(expected, sale.TotalAmount);
    }

    [Fact(DisplayName = "売上の明細は、受注の明細ではなく、出荷の明細から作る(在庫が無くて出せなかった明細は入らない)")]
    public void Lines_come_from_the_shipment_not_the_order()
    {
        var order = Draft();
        Assert.True(order.ChangeShipTo(ShipToId).IsSuccess);
        Assert.True(order.ReplaceLines(
        [
            new SalesOrderLineInput(OtherProductId, 6, 178m),
            new SalesOrderLineInput(ProductId, 12, 98m),
        ]).IsSuccess);
        Assert.True(order.Confirm().IsSuccess);

        // 1行めの商品は在庫が無く、2行めの商品だけ出荷する
        var stock = new[] { Stock(OtherProductId, 0, "B-02"), Stock(ProductId, 100) };
        StockAllocation.AllocateBackorders(order, stock);
        var shipment = PendingShipmentFor(order);
        Assert.True(shipment.Confirm(order, stock, Now).IsSuccess);

        var sale = Sale.CreateFor(shipment, order, Guid.CreateVersion7(), "SA-2701-0001", RoundingMode.Floor).Value;

        var line = Assert.Single(sale.Lines);
        Assert.Equal((1, ProductId, 12, 1176m), (line.LineNumber, line.ProductId, line.Quantity, line.Amount));
    }

    [Fact(DisplayName = "分けて出荷したときは、出荷ごとに1件ずつ、その出荷の数だけの売上になる。売上の日は、それぞれの出荷日")]
    public void Each_split_shipment_makes_its_own_sale()
    {
        var order = Draft();
        Assert.True(order.ChangeShipTo(ShipToId).IsSuccess);
        Assert.True(order.ReplaceLines([new SalesOrderLineInput(ProductId, 6, 98m)]).IsSuccess);
        Assert.True(order.Confirm().IsSuccess);

        // 在庫は4個。4個を出荷し、残りの2個は受注残
        var first = Stock(ProductId, 4);
        StockAllocation.AllocateBackorders(order, [first]);
        var firstShipment = PendingShipmentFor(order);
        Assert.True(firstShipment.Confirm(order, [first], Now).IsSuccess);

        // 2日後に在庫が増え、残りの2個を引き当てて出荷する
        var later = Now.AddDays(2);
        var second = Stock(ProductId, 5, "A-02");
        StockAllocation.AllocateBackorders(order, [first, second]);
        var secondShipment = Shipment.CreateFor(order, Guid.CreateVersion7(), "SH-2701-0002").Value;
        Assert.True(secondShipment.Confirm(order, [first, second], later).IsSuccess);

        var firstSale = Sale.CreateFor(firstShipment, order, Guid.CreateVersion7(), "SA-2701-0001", RoundingMode.Floor).Value;
        var secondSale = Sale.CreateFor(secondShipment, order, Guid.CreateVersion7(), "SA-2701-0002", RoundingMode.Floor).Value;

        Assert.Equal((new DateOnly(2027, 1, 4), 4, 392m), (firstSale.SalesDate, Assert.Single(firstSale.Lines).Quantity, firstSale.TotalAmount));
        Assert.Equal((new DateOnly(2027, 1, 6), 2, 196m), (secondSale.SalesDate, Assert.Single(secondSale.Lines).Quantity, secondSale.TotalAmount));
    }

    [Fact(DisplayName = "出荷待ちの出荷からは、売上を作れない")]
    public void Pending_shipment_cannot_make_a_sale()
    {
        var (order, _) = Allocated();
        var shipment = PendingShipmentFor(order);

        var sale = Sale.CreateFor(shipment, order, Guid.CreateVersion7(), "SA-2701-0001", RoundingMode.Floor);

        Assert.Equal(SalesErrors.ShipmentNotShipped, sale.Error);
    }

    [Fact(DisplayName = "取り消した出荷からは、売上を作れない")]
    public void Cancelled_shipment_cannot_make_a_sale()
    {
        var (order, _) = Allocated();
        var shipment = PendingShipmentFor(order);
        Assert.True(shipment.Cancel().IsSuccess);

        var sale = Sale.CreateFor(shipment, order, Guid.CreateVersion7(), "SA-2701-0001", RoundingMode.Floor);

        Assert.Equal(SalesErrors.ShipmentNotShipped, sale.Error);
    }

    [Fact(DisplayName = "出荷と、別の受注を渡すと、売上を作らない")]
    public void Sale_needs_the_order_of_the_shipment()
    {
        var (order, stock) = Allocated();
        var shipment = PendingShipmentFor(order);
        Assert.True(shipment.Confirm(order, [stock], Now).IsSuccess);

        var sale = Sale.CreateFor(shipment, Shipped(), Guid.CreateVersion7(), "SA-2701-0001", RoundingMode.Floor);

        Assert.Equal(SalesErrors.OrderMismatch, sale.Error);
    }
}
