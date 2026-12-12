namespace TonyaKit.Application.Billing;

/// <summary>入金と売掛の画面に出すものを読み出す口。</summary>
public interface ICustomerPaymentQueries
{
    /// <summary>
    /// 得意先ごとの売掛(得意先のコードの順。入金や請求書の無い得意先も出す):請求の残り・繰り越しの残り・売掛の残高。
    /// </summary>
    Task<IReadOnlyList<CustomerReceivable>> ListReceivablesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 入金を登録する画面に出すもの:得意先・最後の入金の連番(画面は、登録のときにそのまま送る)・繰り越しの残り・
    /// 残りのある発行済みの請求書と、残りがマイナスの発行済みの請求書(どちらも発行日・番号の順)。得意先が無ければ null。
    /// </summary>
    Task<PaymentTarget?> FindTargetAsync(Guid customerId, CancellationToken cancellationToken = default);

    /// <summary>入金の一覧(新しい順)。</summary>
    Task<IReadOnlyList<CustomerPaymentSummary>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>入金の詳しく(消込の行つき)。無ければ null。</summary>
    Task<CustomerPaymentDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>請求書の消込と残り(請求書の画面の、入金の欄)。請求書が無ければ null。</summary>
    Task<InvoicePayments?> FindInvoicePaymentsAsync(Guid invoiceId, CancellationToken cancellationToken = default);
}
