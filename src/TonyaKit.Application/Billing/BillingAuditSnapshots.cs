using TonyaKit.Domain.Billing;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Application.Billing;

/// <summary>
/// 監査の記録に残す、請求書の中身(発行・取り消しの前後)。行は、入れた売上で分かるので、売上の Id だけを残す。
/// 写しは、書類の Id を残す(写しの中身は、書類の保存の監査の記録に、ハッシュ値つきで残る)。
/// </summary>
internal sealed record InvoiceSnapshot(
    string Number,
    InvoiceStatus Status,
    BillingMethod BillingMethod,
    Guid CustomerId,
    string CustomerName,
    DateOnly IssueDate,
    DateOnly? PeriodStart,
    DateOnly? ClosingDate,
    DateOnly DueDate,
    string RegistrationNumber,
    decimal TaxableAmount,
    decimal TaxAmount,
    decimal TotalAmount,
    IReadOnlyList<InvoiceTaxSnapshot> TaxSummaries,
    IReadOnlyList<Guid> SaleIds,
    Guid? ReplacesInvoiceId,
    string? ReplacesInvoiceNumber,
    Guid CopyDocumentId,
    DateTimeOffset? CancelledAt)
{
    public static InvoiceSnapshot Of(Invoice invoice) => new(
        invoice.Number,
        invoice.Status,
        invoice.BillingMethod,
        invoice.CustomerId,
        invoice.CustomerName,
        invoice.IssueDate,
        invoice.PeriodStart,
        invoice.ClosingDate,
        invoice.DueDate,
        invoice.RegistrationNumber,
        invoice.TaxableAmount,
        invoice.TaxAmount,
        invoice.TotalAmount,
        invoice.TaxSummaries
            .Select(summary => new InvoiceTaxSnapshot(summary.TaxCategory, summary.TaxPercent, summary.TaxableAmount, summary.TaxAmount))
            .ToList(),
        invoice.Sales.Select(sale => sale.SaleId).ToList(),
        invoice.ReplacesInvoiceId,
        invoice.ReplacesInvoiceNumber,
        invoice.CopyDocumentId,
        invoice.CancelledAt);
}

/// <summary>監査の記録に残す、税率ごとの合計と消費税額。</summary>
internal sealed record InvoiceTaxSnapshot(TaxCategory TaxCategory, decimal TaxPercent, decimal TaxableAmount, decimal TaxAmount);

/// <summary>
/// 監査の記録に残す、入金の中身(登録した時)。得意先と消込の行の請求書は、Id で残す(請求書の行と同じ考え)。
/// 入金は書き換えないので、記録は登録の1件だけ(前の中身は無い)。
/// </summary>
internal sealed record CustomerPaymentSnapshot(
    string Number,
    Guid CustomerId,
    int CustomerSequence,
    DateOnly ReceivedOn,
    decimal ReceivedAmount,
    decimal CarryForwardUsed,
    PaymentDifferenceKind? DifferenceKind,
    decimal DifferenceAmount,
    IReadOnlyList<PaymentApplicationSnapshot> Applications)
{
    public static CustomerPaymentSnapshot Of(CustomerPayment payment) => new(
        payment.Number,
        payment.CustomerId,
        payment.CustomerSequence,
        payment.ReceivedOn,
        payment.ReceivedAmount,
        payment.CarryForwardUsed,
        payment.DifferenceKind,
        payment.DifferenceAmount,
        payment.Applications.Select(application => new PaymentApplicationSnapshot(application.InvoiceId, application.Amount)).ToList());
}

/// <summary>監査の記録に残す、消込の1行(請求書と額)。</summary>
internal sealed record PaymentApplicationSnapshot(Guid InvoiceId, decimal Amount);
