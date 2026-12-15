using TonyaKit.Domain.Billing;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Infrastructure.Persistence;

/// <summary>
/// 売掛の数のもとを読む形(入金の読み出しと、入金の登録の作業のまとまりで、同じ形を使う)。
/// どちらも、1つの文になる形で組み立てる(得意先ごと・請求書ごとの合計は、文の中の小さな問い合わせで出す)。
/// 数の出し方(式)は <see cref="ReceivableRule"/>。
/// </summary>
internal static class ReceivableQueries
{
    /// <summary>
    /// 得意先ごとの、売掛の数のもと:発行済みの請求書の合計(税込)・その消込・取り消した請求書への消込・
    /// 繰り越しの額・繰り越しを使った額・最後の入金の連番。
    /// </summary>
    public static IQueryable<ReceivableTotals> TotalsOf(TonyaKitDbContext db, IQueryable<Customer> customers) =>
        customers.Select(customer => new ReceivableTotals
        {
            CustomerId = customer.Id,
            CustomerCode = customer.Code,
            CustomerName = customer.Name,
            IssuedTotal = db.Invoices
                .Where(invoice => invoice.CustomerId == customer.Id && invoice.Status == InvoiceStatus.Issued)
                .SelectMany(invoice => invoice.TaxSummaries)
                .Sum(summary => summary.TaxableAmount + summary.TaxAmount),
            AppliedToIssued = db.CustomerPayments
                .Where(payment => payment.CustomerId == customer.Id)
                .SelectMany(payment => payment.Applications)
                .Where(application => db.Invoices.Any(invoice =>
                    invoice.Id == application.InvoiceId && invoice.Status == InvoiceStatus.Issued))
                .Sum(application => application.Amount),
            AppliedToCancelled = db.CustomerPayments
                .Where(payment => payment.CustomerId == customer.Id)
                .SelectMany(payment => payment.Applications)
                .Where(application => db.Invoices.Any(invoice =>
                    invoice.Id == application.InvoiceId && invoice.Status == InvoiceStatus.Cancelled))
                .Sum(application => application.Amount),
            CarriedForward = db.CustomerPayments
                .Where(payment => payment.CustomerId == customer.Id
                    && payment.DifferenceKind == PaymentDifferenceKind.CarryForward)
                .Sum(payment => payment.DifferenceAmount),
            CarryForwardUsed = db.CustomerPayments
                .Where(payment => payment.CustomerId == customer.Id)
                .Sum(payment => payment.CarryForwardUsed),
            LastSequence = db.CustomerPayments
                .Where(payment => payment.CustomerId == customer.Id)
                .Max(payment => (int?)payment.CustomerSequence) ?? 0,
        });

    /// <summary>得意先の発行済みの請求書と、その請求の金額(税込)・消し込んだ額の合計。</summary>
    public static IQueryable<IssuedInvoiceTotals> IssuedInvoicesOf(TonyaKitDbContext db, Guid customerId) =>
        db.Invoices
            .Where(invoice => invoice.CustomerId == customerId && invoice.Status == InvoiceStatus.Issued)
            .Select(invoice => new IssuedInvoiceTotals
            {
                InvoiceId = invoice.Id,
                Number = invoice.Number,
                IssueDate = invoice.IssueDate,
                DueDate = invoice.DueDate,
                TotalAmount = invoice.TaxSummaries.Sum(summary => summary.TaxableAmount + summary.TaxAmount),
                AppliedAmount = db.CustomerPayments
                    .SelectMany(payment => payment.Applications)
                    .Where(application => application.InvoiceId == invoice.Id)
                    .Sum(application => application.Amount),
            });
}

/// <summary>得意先ごとの、売掛の数のもと(<see cref="ReceivableQueries.TotalsOf"/>)。</summary>
internal sealed class ReceivableTotals
{
    public Guid CustomerId { get; init; }

    public string CustomerCode { get; init; } = string.Empty;

    public string CustomerName { get; init; } = string.Empty;

    /// <summary>発行済みの請求書の合計(税込)。</summary>
    public decimal IssuedTotal { get; init; }

    /// <summary>発行済みの請求書への消込の合計。</summary>
    public decimal AppliedToIssued { get; init; }

    /// <summary>
    /// 取り消した請求書への消込の合計(繰り越しの残りに入れる)。いまは、取り消しと入金の登録が重なると「ぶつかった」になるので、
    /// 新しくは残らない。その守り(得意先の売掛の版)を入れる前に、重なって残ったものだけが入る。
    /// </summary>
    public decimal AppliedToCancelled { get; init; }

    /// <summary>繰り越し(差額の種類が繰り越し)の額の合計。</summary>
    public decimal CarriedForward { get; init; }

    /// <summary>繰り越しを使った額の合計。</summary>
    public decimal CarryForwardUsed { get; init; }

    /// <summary>最後の入金の連番(まだ無ければ 0)。</summary>
    public int LastSequence { get; init; }

    /// <summary>請求の残り(発行済みの請求書の残りの合計)。</summary>
    public decimal OpenInvoiceAmount => ReceivableRule.OpenAmount(IssuedTotal, AppliedToIssued);

    /// <summary>繰り越しの残り。</summary>
    public decimal CarryForwardBalance => ReceivableRule.CarryForwardBalance(CarriedForward, CarryForwardUsed, AppliedToCancelled);
}

/// <summary>発行済みの請求書の、請求の金額と消し込んだ額(<see cref="ReceivableQueries.IssuedInvoicesOf"/>)。</summary>
internal sealed class IssuedInvoiceTotals
{
    public Guid InvoiceId { get; init; }

    public string Number { get; init; } = string.Empty;

    public DateOnly IssueDate { get; init; }

    public DateOnly DueDate { get; init; }

    /// <summary>請求の金額(税込)。</summary>
    public decimal TotalAmount { get; init; }

    /// <summary>消し込んだ額の合計。</summary>
    public decimal AppliedAmount { get; init; }

    /// <summary>請求の残り。</summary>
    public decimal OpenAmount => ReceivableRule.OpenAmount(TotalAmount, AppliedAmount);
}
