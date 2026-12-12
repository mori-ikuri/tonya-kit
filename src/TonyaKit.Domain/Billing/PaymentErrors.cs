namespace TonyaKit.Domain.Billing;

/// <summary>入金と消込の決まりに反したときの失敗。</summary>
public static class PaymentErrors
{
    public static readonly Error ReceivedOnRequired =
        new("customer_payment.received_on_required", "入金日を入れてください。");

    public static readonly Error ReceivedOnInFuture =
        new("customer_payment.received_on_in_future", "入金日は、今日より後にはできません。");

    public static readonly Error InvalidAmount =
        new("customer_payment.invalid_amount", "金額は、0以上の円の整数で入れてください(12桁まで)。");

    public static readonly Error NothingReceived =
        new("customer_payment.nothing_received", "入金額か、繰り越しを使う額を入れてください。");

    public static readonly Error InvalidDifferenceKind =
        new("customer_payment.invalid_difference_kind", "差額の種類は、手数料・値引き・繰り越しから選んでください。");

    public static readonly Error DifferenceAmountRequired =
        new("customer_payment.difference_amount_required", "差額の種類を選んだときは、差額を1円以上で入れてください。");

    public static readonly Error DifferenceKindRequired =
        new("customer_payment.difference_kind_required", "差額があるときは、差額の種類(手数料・値引き・繰り越し)を選んでください。");

    public static readonly Error NoApplications =
        new("customer_payment.no_applications", "消し込む請求書を、1つ以上選んでください。");

    public static readonly Error DuplicateInvoice =
        new("customer_payment.duplicate_invoice", "同じ請求書を、2回選んでいます。1つの請求書は、1つの入金で1回だけ消し込めます。");

    public static readonly Error InvalidApplicationAmount =
        new("customer_payment.invalid_application_amount", "消し込む額は、1円以上の円の整数で入れてください(12桁まで)。");

    public static readonly Error InvoiceNotOpen =
        new("customer_payment.invoice_not_open", "消し込めるのは、この得意先の、発行済みの請求書だけです。画面を読み込み直してください。");

    public static readonly Error ApplicationExceedsOpenAmount =
        new("customer_payment.application_exceeds_open_amount", "消し込む額が、請求書の残りを超えています。");

    public static readonly Error CarryForwardUsedExceedsBalance =
        new("customer_payment.carry_forward_used_exceeds_balance", "繰り越しを使う額が、繰り越しの残りを超えています。");

    public static readonly Error DifferenceMismatch =
        new(
            "customer_payment.difference_mismatch",
            "消し込む額の合計が、入金額・繰り越しを使う額・差額と合いません"
            + "(消し込む額の合計 = 入金額 + 繰り越しを使う額 + 手数料か値引き − 繰り越し)。");
}
