namespace TonyaKit.Domain.Billing;

/// <summary>
/// 入金の差額の種類。消し込む額の合計と、入金額(と繰り越しを使った額)の差を、どれとして記録するか。1件の入金に1つまで。
/// 消し込む額の合計 = 入金額 + 繰り越しを使った額 + (手数料か値引きの額) − (繰り越しの額)。
/// </summary>
public enum PaymentDifferenceKind
{
    /// <summary>手数料(振込手数料が差し引かれて、入金が少ない分)。消し込む額より、入金が少ない。</summary>
    Fee = 1,

    /// <summary>値引き(少ない分を、値引きとして受ける)。消し込む額より、入金が少ない。</summary>
    Discount = 2,

    /// <summary>繰り越し(多く入った分を、次回に回す)。消し込む額より、入金が多い。</summary>
    CarryForward = 3,
}
