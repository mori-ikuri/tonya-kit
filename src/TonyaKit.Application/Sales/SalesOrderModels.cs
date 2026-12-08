using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>受注の一覧の1行。BackorderQuantity は、受注残の数の合計(出荷を待っている受注だけ。ほかは0)。</summary>
public sealed record SalesOrderSummary(
    Guid Id,
    string Number,
    DateOnly OrderDate,
    string CustomerName,
    SalesOrderStatus Status,
    int LineCount,
    int TotalQuantity,
    int BackorderQuantity)
{
    /// <summary>受注残があるか。</summary>
    public bool HasBackorder => BackorderQuantity > 0;
}

/// <summary>
/// 受注1件の中身(明細つき)。
/// Version は、読み出したときの版。この中身をもとに保存や確定をするときに、そのまま渡す。
/// </summary>
public sealed record SalesOrderDetail(
    Guid Id,
    string Number,
    DateOnly OrderDate,
    Guid CustomerId,
    string CustomerName,
    Guid? ShipToId,
    string? ShipToName,
    DateOnly? RequestedDeliveryDate,
    SalesOrderStatus Status,
    RowVersion Version,
    IReadOnlyList<SalesOrderDetailLine> Lines);

/// <summary>
/// 受注の明細の1行。数量はバラの数。UnitsPerCase は、商品の入数。
/// 引当・出荷済み・受注残は、確定のあとに動く(出荷を待っている受注では、数量 = 引当 + 出荷済み + 受注残)。
/// 受注残(在庫が足りず、まだ引き当てていない分)は、出荷を待っている受注(確定・一部出荷)だけが持つ。ほかは0。
/// </summary>
public sealed record SalesOrderDetailLine(
    Guid ProductId,
    string ProductCode,
    string ProductName,
    int Quantity,
    decimal UnitPrice,
    int UnitsPerCase,
    int AllocatedQuantity,
    int ShippedQuantity,
    int BackorderQuantity);

/// <summary>
/// 出荷を待っている受注(確定・一部出荷)の1件。事務の「出荷の状況」に出す。
/// 明細ごとに、引当(出荷待ち)・出荷済み・受注残を持つ。
/// </summary>
public sealed record OpenSalesOrder(
    Guid Id,
    string Number,
    DateOnly OrderDate,
    string CustomerName,
    SalesOrderStatus Status,
    IReadOnlyList<OpenSalesOrderLine> Lines);

/// <summary>出荷を待っている受注の明細の1行。数量 = 引当 + 出荷済み + 受注残(どれもバラの数)。</summary>
public sealed record OpenSalesOrderLine(
    string ProductCode,
    string ProductName,
    int Quantity,
    int AllocatedQuantity,
    int ShippedQuantity,
    int BackorderQuantity);

/// <summary>
/// 下書きの保存と確定のときの入力(画面の中身)。Id が空なら、新しい受注として作る。
/// すでにある受注のときは、Version に、画面を開いたとき(読み出したとき)の版を入れる。新しい受注には要らない。
/// 納品先は、下書きのうちは空(null)でもよいが、確定には要る。希望の納期は、無くてもよい。
/// </summary>
public sealed record SalesOrderDraft(
    Guid? Id,
    RowVersion? Version,
    Guid CustomerId,
    Guid? ShipToId,
    DateOnly? RequestedDeliveryDate,
    IReadOnlyList<SalesOrderDraftLine> Lines);

/// <summary>
/// 明細の入力の1行。数量は、Unit で選んだ単位(バラかケース)の数。保存するときに、バラの数に直す。
/// 単価が null なら、保存するときに、得意先ごとの単価か、なければ商品の標準の単価を入れる。
/// </summary>
public sealed record SalesOrderDraftLine(
    Guid ProductId,
    int Quantity,
    QuantityUnit Unit = QuantityUnit.Piece,
    decimal? UnitPrice = null);

/// <summary>
/// 保存や確定が通ったあとに返すもの。Version は、保存したあとの新しい版。
/// 同じ画面から続けて保存や確定をするときは、この版を渡す(自分の保存とは、ぶつからない)。
/// </summary>
public sealed record SalesOrderSaved(Guid Id, RowVersion Version);

/// <summary>出荷待ちの一覧の1件。明細は、出荷の明細(引き当てた分のうち、この出荷で出すもの)。</summary>
public sealed record PendingShipment(
    Guid Id,
    string Number,
    string SalesOrderNumber,
    DateOnly OrderDate,
    string CustomerName,
    IReadOnlyList<ShipmentDetailLine> Lines);

/// <summary>出荷の明細の1行。数量はバラの数。</summary>
public sealed record ShipmentDetailLine(string ProductCode, string ProductName, int Quantity);

/// <summary>
/// 出荷1件の中身(倉庫の確かめの画面に出す)。
/// Version は、読み出したときの版。出荷を確定するときに、そのまま渡す(見たときから変わっていたら「ぶつかった」)。
/// 納品先は、期1-1までに確定した受注には無いことがある。
/// </summary>
public sealed record ShipmentDetail(
    Guid Id,
    string Number,
    ShipmentStatus Status,
    DateOnly? ShippedOn,
    string SalesOrderNumber,
    DateOnly OrderDate,
    string CustomerName,
    string? ShipToName,
    string? ShipToAddress,
    DateOnly? RequestedDeliveryDate,
    RowVersion Version,
    IReadOnlyList<ShipmentDetailLine> Lines);

/// <summary>取引先の窓口に出す、自分の会社の注文の一覧。</summary>
public sealed record PartnerOrderList(string CustomerName, IReadOnlyList<PartnerOrder> Orders);

public sealed record PartnerOrder(
    string Number,
    DateOnly OrderDate,
    SalesOrderStatus Status,
    IReadOnlyList<PartnerOrderLine> Lines);

public sealed record PartnerOrderLine(string ProductName, int Quantity);
