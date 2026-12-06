using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>受注の一覧の1行。</summary>
public sealed record SalesOrderSummary(
    Guid Id,
    string Number,
    DateOnly OrderDate,
    string CustomerName,
    SalesOrderStatus Status,
    int LineCount,
    int TotalQuantity);

/// <summary>受注1件の中身(明細つき)。</summary>
public sealed record SalesOrderDetail(
    Guid Id,
    string Number,
    DateOnly OrderDate,
    Guid CustomerId,
    string CustomerName,
    SalesOrderStatus Status,
    IReadOnlyList<SalesOrderDetailLine> Lines);

public sealed record SalesOrderDetailLine(
    Guid ProductId,
    string ProductCode,
    string ProductName,
    int Quantity,
    decimal UnitPrice);

/// <summary>
/// 下書きで保存するときの入力。Id が空なら、新しい受注として作る。
/// 単価は入力に含めない。保存するときに、商品の標準の単価を入れる。
/// </summary>
public sealed record SalesOrderDraft(
    Guid? Id,
    Guid CustomerId,
    IReadOnlyList<SalesOrderDraftLine> Lines);

public sealed record SalesOrderDraftLine(Guid ProductId, int Quantity);

/// <summary>出荷待ちの一覧の1件。期0では、受注の明細をそのまま出す。</summary>
public sealed record PendingShipment(
    Guid Id,
    string Number,
    string SalesOrderNumber,
    DateOnly OrderDate,
    string CustomerName,
    IReadOnlyList<ShipmentLine> Lines);

public sealed record ShipmentLine(string ProductCode, string ProductName, int Quantity);

/// <summary>取引先の窓口に出す、自分の会社の注文の一覧。</summary>
public sealed record PartnerOrderList(string CustomerName, IReadOnlyList<PartnerOrder> Orders);

public sealed record PartnerOrder(
    string Number,
    DateOnly OrderDate,
    SalesOrderStatus Status,
    IReadOnlyList<PartnerOrderLine> Lines);

public sealed record PartnerOrderLine(string ProductName, int Quantity);
