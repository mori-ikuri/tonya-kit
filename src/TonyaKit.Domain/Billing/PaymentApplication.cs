namespace TonyaKit.Domain.Billing;

/// <summary>
/// 消込の1行(入金を、請求書1枚に当てた額)。入金の一部として、入金といっしょに足すだけで、書き換えない。
/// 1つの入金の中で、同じ請求書は1回まで。
/// </summary>
public sealed class PaymentApplication
{
    // 保存の仕組みが読み出すときに使う
    private PaymentApplication()
    {
    }

    internal PaymentApplication(Guid invoiceId, decimal amount)
    {
        InvoiceId = invoiceId;
        Amount = amount;
    }

    /// <summary>当てた請求書(その得意先の、発行済みの請求書)。</summary>
    public Guid InvoiceId { get; private set; }

    /// <summary>当てた額(円の整数。1以上で、当てた時の請求書の残り以下)。</summary>
    public decimal Amount { get; private set; }
}
