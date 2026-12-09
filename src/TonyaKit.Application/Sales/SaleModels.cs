using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>
/// 売上の一覧の1行。金額は、行の金額の合計(税抜。返品と赤はマイナス)。
/// 出荷の番号は、納品書の番号(出荷の売上だけ)。元の売上の番号は、返品・赤・黒だけ。
/// </summary>
public sealed record SaleSummary(
    Guid Id,
    string Number,
    SaleKind Kind,
    DateOnly SalesDate,
    string CustomerName,
    string SalesOrderNumber,
    string? ShipmentNumber,
    string? OriginalSaleNumber,
    decimal TotalAmount);

/// <summary>
/// 納品書の中身。出荷につける書類で、番号は出荷の番号(SH)。出荷1回につき1枚。
/// 明細と金額は、その出荷で立った売上のもの。金額は税抜で、消費税額は載せない
/// (消費税は、請求書で、税率ごとにまとめて計算する。docs/03)。
/// </summary>
public sealed record DeliveryNote(
    Guid ShipmentId,
    string Number,
    DateOnly ShippedOn,
    string SalesOrderNumber,
    string CustomerName,
    string? ShipToName,
    string? ShipToAddress,
    DeliveryNoteIssuer? Issuer,
    IReadOnlyList<DeliveryNoteLine> Lines)
{
    /// <summary>合計の金額(税抜)。行の金額の合計。</summary>
    public decimal TotalAmount => Lines.Sum(line => line.Amount);
}

/// <summary>納品書の発行元(会社の設定の、会社名・住所・電話)。会社の設定がまだ無ければ、納品書には null で渡す。</summary>
public sealed record DeliveryNoteIssuer(string CompanyName, string? Address, string? Phone);

/// <summary>納品書の明細の1行(売上の明細と同じ中身)。数量はバラ、単価と金額は税抜。</summary>
public sealed record DeliveryNoteLine(
    string ProductCode, string ProductName, int Quantity, decimal UnitPrice, decimal Amount);

/// <summary>
/// 売上の中身(事務の、売上の詳細の画面用)。返品と赤黒の画面も、これを読んで開く。
/// 受注の版は、返品と赤黒の画面が持っておく版(返品と赤黒は、元の受注の版を進める。<see cref="ISalesOrderRepository.Touch"/>)。
/// </summary>
public sealed record SaleDetail(
    Guid Id,
    string Number,
    SaleKind Kind,
    DateOnly SalesDate,
    string CustomerName,
    Guid SalesOrderId,
    string SalesOrderNumber,
    RowVersion SalesOrderVersion,
    Guid? ShipmentId,
    string? ShipmentNumber,
    SaleReference? Original,
    IReadOnlyList<SaleDetailLine> Lines,
    IReadOnlyList<SaleReference> RelatedSales)
{
    /// <summary>合計の金額(税抜。返品と赤はマイナス)。</summary>
    public decimal TotalAmount => Lines.Sum(line => line.Amount);

    /// <summary>赤黒で取り消してあるか(この売上を指す赤がある)。</summary>
    public bool IsReversed => RelatedSales.Any(sale => sale.Kind == SaleKind.Reversal);

    /// <summary>返品があるか(この売上を指す返品がある)。</summary>
    public bool HasReturns => RelatedSales.Any(sale => sale.Kind == SaleKind.Return);

    /// <summary>返品できるか(出荷の売上か黒で、赤黒で取り消しておらず、まだ返せる数がある)。</summary>
    public bool CanReturn =>
        Kind is SaleKind.Shipment or SaleKind.Correction && !IsReversed && Lines.Any(line => line.ReturnableQuantity > 0);

    /// <summary>赤黒で直せるか(出荷の売上か黒で、赤黒で取り消しておらず、返品が無い)。</summary>
    public bool CanReverse => Kind is SaleKind.Shipment or SaleKind.Correction && !IsReversed && !HasReturns;
}

/// <summary>売上の明細の1行。数量はバラ(返品と赤はマイナス)。返品済みの数は、この明細を指す返品の数の合計(プラス)。</summary>
public sealed record SaleDetailLine(
    Guid Id,
    int LineNumber,
    string ProductCode,
    string ProductName,
    int UnitsPerCase,
    int Quantity,
    decimal UnitPrice,
    decimal Amount,
    TaxCategory TaxCategory,
    int ReturnedQuantity)
{
    /// <summary>まだ返せる数(売った数 − 返品済みの数)。返品と赤の明細では 0。</summary>
    public int ReturnableQuantity => Math.Max(0, Quantity - ReturnedQuantity);
}

/// <summary>ほかの売上を指すときの、売上の見出し(元の売上や、返品・赤・黒)。</summary>
public sealed record SaleReference(Guid Id, string Number, SaleKind Kind, DateOnly SalesDate, decimal TotalAmount);

/// <summary>返品の頼み。元の売上と、画面を開いたときの元の受注の版と、返す明細。</summary>
public sealed record SaleReturnRequest(Guid OriginalSaleId, RowVersion Version, IReadOnlyList<SaleReturnRequestLine> Lines);

/// <summary>返す明細の1行。元の売上の明細と、返す数と、その単位(バラかケース)。数が0の行は、返さない。</summary>
public sealed record SaleReturnRequestLine(Guid OriginalLineId, int Quantity, QuantityUnit Unit = QuantityUnit.Piece);

/// <summary>返品を立てた結果。戻った在庫で、受注残を引き当て直した受注も返す。</summary>
public sealed record SaleReturned(Guid SaleId, string Number, IReadOnlyList<ReallocatedOrder> Reallocated);

/// <summary>赤黒の頼み。元の売上と、画面を開いたときの元の受注の版と、明細ごとの直した単価。</summary>
public sealed record SaleReversalRequest(
    Guid OriginalSaleId, RowVersion Version, IReadOnlyList<SaleCorrectionRequestLine> Lines);

/// <summary>直す明細の1行。元の売上の明細と、直した単価(税抜)。渡さなかった明細は、元の単価のまま。</summary>
public sealed record SaleCorrectionRequestLine(Guid OriginalLineId, decimal UnitPrice);

/// <summary>赤黒で直した結果。赤(取り消しの伝票)と黒(正しい伝票)の Id と番号。</summary>
public sealed record SaleReversed(Guid ReversalId, string ReversalNumber, Guid CorrectionId, string CorrectionNumber);
