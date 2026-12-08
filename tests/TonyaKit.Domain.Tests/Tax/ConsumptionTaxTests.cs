using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Tax;

namespace TonyaKit.Domain.Tests.Tax;

/// <summary>消費税額の計算の部品。税率ごとに、税抜の金額を合計してから、1回だけ計算して丸める。</summary>
public class ConsumptionTaxTests
{
    private static readonly TaxRate Reduced = TaxRateTests.Rate(TaxCategory.Reduced, new DateOnly(2019, 10, 1), 8m);
    private static readonly TaxRate Standard = TaxRateTests.Rate(TaxCategory.Standard, new DateOnly(2019, 10, 1), 10m);

    [Fact(DisplayName = "03 の例:8%の明細が 333円・333円・334円 なら、合計1,000円に1回かけて 80円(78円ではない)")]
    public void Tax_is_calculated_once_on_the_total()
    {
        decimal[] lines = [333m, 333m, 334m];

        var tax = ConsumptionTax.OnTotal(lines, Reduced, RoundingMode.Floor);

        Assert.Equal(80m, tax);

        // 行ごとに切り捨ててから足すと 26円+26円+26円=78円 になる(この形にはしない)
        var perLine = lines.Sum(line => ConsumptionTax.OnTotal([line], Reduced, RoundingMode.Floor));
        Assert.Equal(78m, perLine);
    }

    [Theory(DisplayName = "合計にかけた税額を、会社の設定の端数処理で丸める")]
    [InlineData(RoundingMode.Floor, 26)]
    [InlineData(RoundingMode.HalfUp, 27)]
    [InlineData(RoundingMode.Ceiling, 27)]
    public void Tax_on_the_total_follows_the_rounding_mode(RoundingMode mode, int expected)
    {
        // 333円の8% = 26.64円
        Assert.Equal(expected, ConsumptionTax.OnTotal([333m], Reduced, mode));
    }

    [Fact(DisplayName = "10%の明細でも、合計に1回かける")]
    public void Standard_rate_is_calculated_on_the_total()
    {
        // 1,995円の10% = 199.5円
        Assert.Equal(199m, ConsumptionTax.OnTotal([1_980m, 15m], Standard, RoundingMode.Floor));
        Assert.Equal(200m, ConsumptionTax.OnTotal([1_980m, 15m], Standard, RoundingMode.HalfUp));
    }

    [Fact(DisplayName = "明細が無ければ、税額は0円")]
    public void No_lines_means_no_tax()
    {
        Assert.Equal(0m, ConsumptionTax.OnTotal([], Reduced, RoundingMode.Ceiling));
    }

    [Fact(DisplayName = "マイナスの合計(赤伝)の税額は、黒伝の税額とちょうど打ち消し合う")]
    public void Negative_total_mirrors_the_positive_total()
    {
        var black = ConsumptionTax.OnTotal([333m, 333m, 334m], Reduced, RoundingMode.Floor);
        var red = ConsumptionTax.OnTotal([-333m, -333m, -334m], Reduced, RoundingMode.Floor);

        Assert.Equal(-80m, red);
        Assert.Equal(0m, black + red);
    }

    [Fact(DisplayName = "税抜の金額に円未満があるのは、呼ぶ側のまちがい(例外)")]
    public void Amounts_with_fractions_of_yen_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => ConsumptionTax.OnTotal([333.5m], Reduced, RoundingMode.Floor));
    }
}
