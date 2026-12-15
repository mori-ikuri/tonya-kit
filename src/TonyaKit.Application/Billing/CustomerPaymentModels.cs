using TonyaKit.Domain.Billing;

namespace TonyaKit.Application.Billing;

/// <summary>
/// 得意先ごとの売掛(一覧の1行)。金額は税込。
/// OpenInvoiceAmount は、発行済みの請求書の残りの合計(請求書をまだ出していない売上と、取り消した請求書は入らない)。
/// CarryForwardBalance は、繰り越しの残り(次の入金で使える額)。
/// </summary>
public sealed record CustomerReceivable(
    Guid CustomerId,
    string CustomerCode,
    string CustomerName,
    decimal OpenInvoiceAmount,
    decimal CarryForwardBalance)
{
    /// <summary>売掛の残高(請求の残り − 繰り越しの残り。多く入っていれば、マイナス)。</summary>
    public decimal ReceivableBalance => ReceivableRule.Balance(OpenInvoiceAmount, CarryForwardBalance);
}

/// <summary>
/// 入金を登録する画面に出すもの。LastSequence は、開いたときの得意先の最後の入金の連番(まだ無ければ 0)で、
/// 登録のときに、そのまま送る(<see cref="CustomerPaymentRequest.ExpectedLastSequence"/>。ぶつかりを見つけるため)。
/// OpenInvoices は、残りのある発行済みの請求書(消し込める請求書。発行日・番号の順)。
/// NegativeInvoices は、残りがマイナスの発行済みの請求書(返品や赤の請求書。発行日・番号の順)。
/// いまの決まりでは、消し込む額は1円以上なので、マイナスの請求書には消し込めない。売掛の残高には入るので、
/// 得意先がその分を差し引いて払ったときに、差額を手数料や値引きにしないよう、画面で知らせるために返す(決まりを足すまでの間)。
/// </summary>
public sealed record PaymentTarget(
    Guid CustomerId,
    string CustomerCode,
    string CustomerName,
    int LastSequence,
    decimal CarryForwardBalance,
    IReadOnlyList<OpenInvoice> OpenInvoices,
    IReadOnlyList<OpenInvoice> NegativeInvoices);

/// <summary>
/// 残り(請求の金額 − 消し込んだ額)が0でない発行済みの請求書。TotalAmount は請求の金額(税込)、AppliedAmount は消し込んだ額の合計。
/// 返品や赤の請求書は、請求の金額も残りもマイナス。
/// </summary>
public sealed record OpenInvoice(
    Guid InvoiceId,
    string Number,
    DateOnly IssueDate,
    DateOnly DueDate,
    decimal TotalAmount,
    decimal AppliedAmount)
{
    /// <summary>請求の残り(当てられる額の上限。画面の「当てる額」の既定)。マイナスの請求書では、マイナス。</summary>
    public decimal OpenAmount => ReceivableRule.OpenAmount(TotalAmount, AppliedAmount);
}

/// <summary>入金の一覧の1行。</summary>
public sealed record CustomerPaymentSummary(
    Guid Id,
    string Number,
    DateOnly ReceivedOn,
    Guid CustomerId,
    string CustomerName,
    decimal ReceivedAmount,
    decimal CarryForwardUsed,
    PaymentDifferenceKind? DifferenceKind,
    decimal DifferenceAmount,
    DateTimeOffset RecordedAt);

/// <summary>入金の詳しく。Applications は、消込の行(請求書の発行日・番号の順)。</summary>
public sealed record CustomerPaymentDetail(
    Guid Id,
    string Number,
    Guid CustomerId,
    string CustomerCode,
    string CustomerName,
    DateOnly ReceivedOn,
    decimal ReceivedAmount,
    decimal CarryForwardUsed,
    PaymentDifferenceKind? DifferenceKind,
    decimal DifferenceAmount,
    DateTimeOffset RecordedAt,
    string RecordedByName,
    IReadOnlyList<PaymentApplicationLine> Applications)
{
    /// <summary>消し込んだ額の合計。</summary>
    public decimal AppliedAmount => Applications.Sum(application => application.Amount);
}

/// <summary>消込の1行(当てた請求書と額)。InvoiceStatus は、いまの請求書の状態。</summary>
public sealed record PaymentApplicationLine(
    Guid InvoiceId,
    string InvoiceNumber,
    DateOnly InvoiceIssueDate,
    InvoiceStatus InvoiceStatus,
    decimal Amount);

/// <summary>
/// 請求書の消込と残り(請求書の画面の、入金の欄)。Payments は、この請求書に当てた入金(登録した順)。
/// 取り消した請求書は、売掛に入らない。取り消した請求書に消込が残っていたら(取り消しと入金の登録の重なりを
/// 防ぐ前に、重なって残ったもの。いまは、重なると「ぶつかった」になるので、新しくは残らない)、その額は、繰り越しの残りに入る。
/// </summary>
public sealed record InvoicePayments(
    Guid InvoiceId,
    string InvoiceNumber,
    InvoiceStatus Status,
    decimal TotalAmount,
    IReadOnlyList<InvoicePaymentLine> Payments)
{
    /// <summary>消し込んだ額の合計。</summary>
    public decimal AppliedAmount => Payments.Sum(payment => payment.Amount);

    /// <summary>請求の残り。</summary>
    public decimal OpenAmount => ReceivableRule.OpenAmount(TotalAmount, AppliedAmount);

    /// <summary>入金を消し込んであるか(あれば、取り消しも出し直しもできない)。</summary>
    public bool HasPayments => Payments.Count > 0;
}

/// <summary>請求書に当てた入金の1行。</summary>
public sealed record InvoicePaymentLine(Guid PaymentId, string PaymentNumber, DateOnly ReceivedOn, decimal Amount);

/// <summary>
/// 入金を登録する。ExpectedLastSequence は、画面を開いたときの得意先の最後の入金の連番(<see cref="PaymentTarget.LastSequence"/>)。
/// いまの最後の連番と違えば(その間に、ほかの人が同じ得意先の入金を登録した)、何も登録せずに「ぶつかった」を返す。
/// DifferenceKind と DifferenceAmount は、差額の種類と額(差額が無ければ null と 0)。
/// </summary>
public sealed record CustomerPaymentRequest(
    Guid CustomerId,
    int ExpectedLastSequence,
    DateOnly ReceivedOn,
    decimal ReceivedAmount,
    decimal CarryForwardUsed,
    PaymentDifferenceKind? DifferenceKind,
    decimal DifferenceAmount,
    IReadOnlyList<PaymentApplicationInput> Applications);

/// <summary>登録した入金。</summary>
public sealed record CustomerPaymentRegistered(Guid Id, string Number);
