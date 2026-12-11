using TonyaKit.Domain;
using TonyaKit.Domain.Billing;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Billing;

/// <summary>
/// まだ請求していない売上(取り消していない請求書に入っていない売上)の1行。金額は税抜。
/// 出し直しで入る売上(<see cref="IInvoiceQueries.ListReissueSalesAsync"/>)も、この形で返す
/// (前の請求書の売上は、取り消すと、まだ請求していない売上に戻るため)。
/// </summary>
public sealed record UninvoicedSale(
    Guid SaleId,
    string Number,
    SaleKind Kind,
    DateOnly SalesDate,
    Guid CustomerId,
    string CustomerName,
    decimal TotalAmount);

/// <summary>請求書を指すときの、Id と番号。</summary>
public sealed record InvoiceReference(Guid Id, string Number);

/// <summary>
/// 締め請求の得意先の、締めの見込み。いちばん新しく来た締めの日と期間・その日までの、まだ請求していない売上・
/// その締めの日の、発行済みの請求書(無ければ null)。
/// </summary>
public sealed record ClosingTarget(
    Guid CustomerId,
    string CustomerCode,
    string CustomerName,
    DayOfMonth ClosingDay,
    DateOnly PeriodStart,
    DateOnly ClosingDate,
    IReadOnlyList<UninvoicedSale> Sales,
    InvoiceReference? Issued)
{
    /// <summary>まだ請求していない売上の、税抜の合計。</summary>
    public decimal TotalAmount => Sales.Sum(sale => sale.TotalAmount);

    /// <summary>この締めの日の請求書を、出せるか(まだ出していなくて、請求する売上がある)。</summary>
    public bool CanIssue => Issued is null && Sales.Count > 0;
}

/// <summary>請求書の一覧の1行。金額は税込。</summary>
public sealed record InvoiceSummary(
    Guid Id,
    string Number,
    InvoiceStatus Status,
    BillingMethod BillingMethod,
    DateOnly IssueDate,
    DateOnly? ClosingDate,
    string CustomerName,
    decimal TotalAmount);

/// <summary>
/// 請求書の中身。Version は、取り消しと出し直しのときに、そのまま渡す(ぶつかりを見つけるため)。
/// ReplacesInvoiceNumber は、出し直した請求書なら、取り消した前の請求書の番号(発行した時に写したもの。写しに載せた1行を、画面にも出す)。
/// CopyDocumentId は、書類の保存に入れた写し(どの請求書にもある)。
/// RoundingMode は、消費税額の端数処理(発行した時の会社の設定を写したもの)。
/// </summary>
public sealed record InvoiceDetail(
    Guid Id,
    string Number,
    InvoiceStatus Status,
    RowVersion Version,
    BillingMethod BillingMethod,
    DateOnly IssueDate,
    DateOnly? PeriodStart,
    DateOnly? ClosingDate,
    DateOnly DueDate,
    InvoiceIssuer Issuer,
    string CustomerName,
    string? BillingAddress,
    DateTimeOffset IssuedAt,
    DateTimeOffset? CancelledAt,
    string? ReplacesInvoiceNumber,
    Guid CopyDocumentId,
    RoundingMode RoundingMode,
    IReadOnlyList<InvoiceDetailLine> Lines,
    IReadOnlyList<InvoiceDetailTax> TaxSummaries,
    IReadOnlyList<InvoiceHistoryEntry> History)
{
    /// <summary>税抜の合計(税率ごとの差し引きの額の合計)。</summary>
    public decimal TaxableAmount => TaxSummaries.Sum(summary => summary.TaxableAmount);

    /// <summary>消費税額の合計。</summary>
    public decimal TaxAmount => TaxSummaries.Sum(summary => summary.TaxAmount);

    /// <summary>請求の金額(税込)。</summary>
    public decimal TotalAmount => TaxableAmount + TaxAmount;

    /// <summary>取り消せるか(取り消して出し直せるか)。発行済みのときだけ。</summary>
    public bool CanCancel => Status == InvoiceStatus.Issued;
}

/// <summary>請求書の行(発行した時の写し)。返品と赤はマイナス。</summary>
public sealed record InvoiceDetailLine(
    int LineNumber,
    Guid SaleId,
    string SaleNumber,
    SaleKind SaleKind,
    DateOnly SalesDate,
    string? OriginalSaleNumber,
    DateOnly? OriginalSalesDate,
    string ProductCode,
    string ProductName,
    int Quantity,
    decimal UnitPrice,
    decimal Amount,
    TaxCategory TaxCategory,
    decimal TaxPercent)
{
    /// <summary>軽減税率の対象か(印を付ける)。</summary>
    public bool IsReducedRate => TaxCategory == TaxCategory.Reduced;
}

/// <summary>税率ごとの合計(税抜の差し引きの額)と消費税額。</summary>
public sealed record InvoiceDetailTax(TaxCategory TaxCategory, decimal TaxPercent, decimal TaxableAmount, decimal TaxAmount);

/// <summary>
/// 出し直しの履歴の1行(同じ締めの日の請求書、都度請求なら同じ売上の請求書。発行した順)。
/// ReplacesNumber は、取り消して出し直したときの、前の請求書の番号。
/// </summary>
public sealed record InvoiceHistoryEntry(
    Guid Id,
    string Number,
    InvoiceStatus Status,
    DateTimeOffset IssuedAt,
    DateTimeOffset? CancelledAt,
    string? ReplacesNumber,
    decimal TotalAmount);

/// <summary>
/// 締めの請求書を出す。ExpectedSaleIds は、画面で見ていた、まだ請求していない売上。
/// いまの売上と違えば(その間に、ほかの人が売上を立てたか、請求書を出した)、何も出さずに「ぶつかった」を返す。
/// </summary>
public sealed record ClosingInvoiceRequest(Guid CustomerId, DateOnly ClosingDate, IReadOnlyCollection<Guid> ExpectedSaleIds);

/// <summary>都度請求の請求書を出す(売上1件につき1枚)。</summary>
public sealed record PerSaleInvoiceRequest(Guid SaleId);

/// <summary>請求書を取り消す。Version は、画面で請求書を読み出したときの版。</summary>
public sealed record InvoiceCancelRequest(Guid InvoiceId, RowVersion Version);

/// <summary>
/// 請求書を取り消して出し直す。Version は、画面で請求書を読み出したときの版。
/// 出し直した請求書には、締め請求なら同じ締めの日までの、都度請求なら同じ売上の、いまの中身が入る。
/// ExpectedSaleIds は、確かめの欄で見ていた、出し直した請求書に入る売上(<see cref="IInvoiceQueries.ListReissueSalesAsync"/>)。
/// いまの売上と違えば(確かめを開いたあとに、その期間の売上が立った)、何も変えずに「ぶつかった」を返す
/// (請求書の版は、売上が立っても進まないので、版だけでは見つからない)。
/// </summary>
public sealed record InvoiceReissueRequest(Guid InvoiceId, RowVersion Version, IReadOnlyCollection<Guid> ExpectedSaleIds);

/// <summary>発行した請求書。</summary>
public sealed record InvoiceIssued(Guid Id, string Number);

/// <summary>取り消した請求書。</summary>
public sealed record InvoiceCancelled(Guid Id, string Number);

/// <summary>取り消した前の請求書と、出し直した請求書。</summary>
public sealed record InvoiceReissued(InvoiceCancelled Cancelled, InvoiceIssued Issued);
