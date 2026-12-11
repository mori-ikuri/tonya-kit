using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>監査の記録に残す、受注の中身。</summary>
internal sealed record SalesOrderSnapshot(
    string Number,
    DateOnly OrderDate,
    Guid CustomerId,
    Guid? ShipToId,
    DateOnly? RequestedDeliveryDate,
    SalesOrderStatus Status,
    IReadOnlyList<SalesOrderLineSnapshot> Lines)
{
    public static SalesOrderSnapshot Of(SalesOrder order) => new(
        order.Number,
        order.OrderDate,
        order.CustomerId,
        order.ShipToId,
        order.RequestedDeliveryDate,
        order.Status,
        order.Lines
            .Select(line => new SalesOrderLineSnapshot(line.LineNumber, line.ProductId, line.Quantity, line.UnitPrice))
            .ToList());
}

internal sealed record SalesOrderLineSnapshot(int LineNumber, Guid ProductId, int Quantity, decimal UnitPrice);

/// <summary>監査の記録に残す、出荷の中身(明細つき)。</summary>
internal sealed record ShipmentSnapshot(
    string Number,
    Guid SalesOrderId,
    ShipmentStatus Status,
    DateOnly? ShippedOn,
    IReadOnlyList<ShipmentLineSnapshot> Lines)
{
    public static ShipmentSnapshot Of(Shipment shipment) => new(
        shipment.Number,
        shipment.SalesOrderId,
        shipment.Status,
        shipment.ShippedOn,
        shipment.Lines
            .Select(line => new ShipmentLineSnapshot(line.LineNumber, line.SalesOrderLineId, line.Quantity))
            .ToList());
}

internal sealed record ShipmentLineSnapshot(int LineNumber, Guid SalesOrderLineId, int Quantity);

/// <summary>監査の記録に残す、売上の中身(明細つき)。</summary>
internal sealed record SaleSnapshot(
    string Number,
    SaleKind Kind,
    Guid? ShipmentId,
    Guid? OriginalSaleId,
    Guid SalesOrderId,
    Guid CustomerId,
    DateOnly SalesDate,
    IReadOnlyList<SaleLineSnapshot> Lines)
{
    public static SaleSnapshot Of(Sale sale) => new(
        sale.Number,
        sale.Kind,
        sale.ShipmentId,
        sale.OriginalSaleId,
        sale.SalesOrderId,
        sale.CustomerId,
        sale.SalesDate,
        sale.Lines
            .Select(line => new SaleLineSnapshot(
                line.LineNumber,
                line.ProductId,
                line.Quantity,
                line.UnitPrice,
                line.Amount,
                line.TaxCategory,
                line.OriginalLineId))
            .ToList());
}

internal sealed record SaleLineSnapshot(
    int LineNumber,
    Guid ProductId,
    int Quantity,
    decimal UnitPrice,
    decimal Amount,
    TaxCategory TaxCategory,
    Guid? OriginalLineId);

/// <summary>監査の記録に残す、赤黒で足した2つの売上(赤と黒)。</summary>
internal sealed record SaleReversalSnapshot(SaleSnapshot Reversal, SaleSnapshot Correction)
{
    public static SaleReversalSnapshot Of(SaleReversal reversal) =>
        new(SaleSnapshot.Of(reversal.Reversal), SaleSnapshot.Of(reversal.Correction));
}
