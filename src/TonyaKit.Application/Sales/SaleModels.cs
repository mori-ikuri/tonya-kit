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
