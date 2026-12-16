namespace TonyaKit.Domain.Billing;

/// <summary>
/// 売掛の数の出し方(請求の残り・繰り越しの残り・売掛の残高)。読み出しと入金の登録は、どちらもここの式で出す。
/// 3つの式を合わせると、売掛の残高 = 発行済みの請求書の合計 − 受け取った入金額の合計 − 手数料と値引きの合計 になる
/// (消込の決まり <see cref="CustomerPayment"/> の式を足し合わせたもの)。
/// </summary>
public static class ReceivableRule
{
    /// <summary>請求の残り(請求書ごと)= 請求書の合計(税込)− その請求書への消込の合計。</summary>
    public static decimal OpenAmount(decimal invoiceTotal, decimal appliedAmount) => invoiceTotal - appliedAmount;

    /// <summary>
    /// 繰り越しの残り(得意先ごと)= 繰り越し(差額の種類が繰り越し)の額の合計 − 繰り越しを使った額の合計 + 取り消した請求書への消込の合計。
    /// 消込のある請求書は取り消せず、取り消し・出し直しと入金の登録が同じ時に重なっても、あとから保存したほうが「ぶつかった」に
    /// なるので(得意先の売掛の版。<see cref="ReceivableVersion"/>)、いまは、取り消した請求書に消込は残らない。
    /// 3つめの項は、その守りを入れる前に、重なって残った消込のためのもの。その額が、売掛から消えないように、
    /// 繰り越しの残りに入れる(次の入金で使える)。
    /// </summary>
    public static decimal CarryForwardBalance(decimal carriedForward, decimal carryForwardUsed, decimal appliedToCancelledInvoices) =>
        carriedForward - carryForwardUsed + appliedToCancelledInvoices;

    /// <summary>
    /// 売掛の残高(得意先ごと)= 発行済みの請求書の残りの合計 − 繰り越しの残り。
    /// 請求書をまだ出していない売上は入らない(消費税は、請求書で決まるため。仮決め)。取り消した請求書も入らない。
    /// </summary>
    public static decimal Balance(decimal openInvoiceAmount, decimal carryForwardBalance) => openInvoiceAmount - carryForwardBalance;
}
