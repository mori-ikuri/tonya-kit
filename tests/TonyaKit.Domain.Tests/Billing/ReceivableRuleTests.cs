using TonyaKit.Domain.Billing;

namespace TonyaKit.Domain.Tests.Billing;

/// <summary>
/// 売掛の数の出し方(請求の残り・繰り越しの残り・売掛の残高)。
/// 3つの式を合わせると、売掛の残高 = 発行済みの請求書の合計 − 受け取った入金額の合計 − 手数料と値引きの合計 になる。
/// </summary>
public class ReceivableRuleTests
{
    [Fact(DisplayName = "請求の残りは、請求書の合計から、消し込んだ額を引いたもの")]
    public void Open_amount_is_total_minus_applied()
    {
        Assert.Equal(10_000m, ReceivableRule.OpenAmount(10_000m, 0m));
        Assert.Equal(6_000m, ReceivableRule.OpenAmount(10_000m, 4_000m));
        Assert.Equal(0m, ReceivableRule.OpenAmount(10_000m, 10_000m));
    }

    [Fact(DisplayName = "繰り越しの残りは、繰り越した額から使った額を引き、取り消した請求書への消込を足したもの")]
    public void Carry_forward_balance_adds_applications_to_cancelled_invoices()
    {
        Assert.Equal(2_000m, ReceivableRule.CarryForwardBalance(2_000m, 0m, 0m));
        Assert.Equal(500m, ReceivableRule.CarryForwardBalance(2_000m, 1_500m, 0m));
        Assert.Equal(10_500m, ReceivableRule.CarryForwardBalance(2_000m, 1_500m, 10_000m));
    }

    [Fact(DisplayName = "売掛の残高は、請求の残りの合計から、繰り越しの残りを引いたもの(多く入っていれば、マイナスになる)")]
    public void Balance_is_open_amount_minus_carry_forward()
    {
        Assert.Equal(5_500m, ReceivableRule.Balance(5_500m, 0m));
        Assert.Equal(3_500m, ReceivableRule.Balance(5_500m, 2_000m));
        Assert.Equal(-2_000m, ReceivableRule.Balance(0m, 2_000m));
    }

    [Fact(DisplayName = "入金を順に登録すると、売掛の残高は、請求の合計 − 受け取った額 − 手数料と値引き と同じになる")]
    public void Balance_matches_money_received_and_fees()
    {
        // 請求書 A 10,000円・B 5,500円。1回め:A に 12,000円入り、2,000円を繰り越す。
        // 2回め:B に、3,000円の入金と、繰り越しの 2,000円を当て、手数料 500円を差し引く。
        var invoices = 10_000m + 5_500m;
        var applied = 10_000m + 5_500m;
        var carriedForward = 2_000m;
        var carryForwardUsed = 2_000m;
        var received = 12_000m + 3_000m;
        var fees = 500m;

        var balance = ReceivableRule.Balance(
            ReceivableRule.OpenAmount(invoices, applied),
            ReceivableRule.CarryForwardBalance(carriedForward, carryForwardUsed, 0m));

        Assert.Equal(0m, balance);
        Assert.Equal(invoices - received - fees, balance);
    }
}
