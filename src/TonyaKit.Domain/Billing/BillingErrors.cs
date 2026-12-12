namespace TonyaKit.Domain.Billing;

/// <summary>請求の決まりに反したときの失敗。</summary>
public static class BillingErrors
{
    public static readonly Error RegistrationNumberRequired =
        new("billing.registration_number_required", "請求書を出すには、会社の設定に登録番号を入れてください。");

    public static readonly Error NoSalesToInvoice =
        new("billing.no_sales_to_invoice", "請求する売上がありません。");

    public static readonly Error NotClosingCustomer =
        new("billing.not_closing_customer", "この得意先は、締め請求ではありません。");

    public static readonly Error NotPerSaleCustomer =
        new("billing.not_per_sale_customer", "この得意先は、都度請求ではありません。売上は、締めの請求書に入ります。");

    public static readonly Error InvalidClosingDate =
        new("billing.invalid_closing_date", "締めの日が、得意先の締日と合いません。");

    public static readonly Error ClosingDateNotReached =
        new("billing.closing_date_not_reached", "締めの日が来るまでは、その締めの請求書を出せません。");

    public static readonly Error ClosingAlreadyIssued =
        new("billing.closing_already_issued", "この締めの日の請求書は、もう出ています。直すときは、その請求書を取り消して出し直してください。");

    public static readonly Error SaleAlreadyInvoiced =
        new("billing.sale_already_invoiced", "この売上の請求書は、もう出ています。");

    public static readonly Error AlreadyCancelled =
        new("billing.already_cancelled", "この請求書は、もう取り消してあります。");

    /// <summary>消込のある請求書は、取り消しも、取り消して出し直すこともできない(仮決め。入金は取り消さないので、当てた先を消さない)。</summary>
    public static readonly Error InvoiceHasPayments =
        new("billing.invoice_has_payments", "入金を消し込んだ請求書は、取り消せません。");
}
