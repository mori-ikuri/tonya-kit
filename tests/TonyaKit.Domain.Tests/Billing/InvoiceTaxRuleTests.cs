using TonyaKit.Domain.Billing;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Tests.Billing;

/// <summary>請求書の、税率ごとの合計と消費税額の出し方(docs/phase-1.md 1-3 の「始める前に決めること」の2つめの決定:差し引きの額に、1回だけ)。</summary>
public class InvoiceTaxRuleTests
{
    [Fact(DisplayName = "03 の例:8%の行が 333円・333円・334円 なら、税率ごとの合計1,000円に1回かけて 80円")]
    public void Tax_is_calculated_once_per_rate()
    {
        var totals = InvoiceTaxRule.Summarize(
            [Reduced(333m), Reduced(333m), Reduced(334m)], RoundingMode.Floor);

        var total = Assert.Single(totals);
        Assert.Equal((TaxCategory.Reduced, 8m, 1_000m, 80m), (total.TaxCategory, total.TaxPercent, total.TaxableAmount, total.TaxAmount));
    }

    [Fact(DisplayName = "返品と赤(マイナスの行)は、同じ税率の合計から引いてから、1回だけ税をかける")]
    public void Negative_lines_are_netted_before_the_tax()
    {
        // 10%:1,068円 − 178円(返品)= 890円 → 89円。8%:2,148円 + 211円 − 211円(赤)+ 205円(黒)= 2,353円 → 188.24 → 188円
        var totals = InvoiceTaxRule.Summarize(
            [Reduced(2_148m), Standard(1_068m), Reduced(211m), Standard(-178m), Reduced(-211m), Reduced(205m)],
            RoundingMode.Floor);

        Assert.Equal(
            [(TaxCategory.Standard, 10m, 890m, 89m), (TaxCategory.Reduced, 8m, 2_353m, 188m)],
            totals.Select(total => (total.TaxCategory, total.TaxPercent, total.TaxableAmount, total.TaxAmount)));
    }

    [Theory(DisplayName = "差し引きの額にかけた税額を、会社の設定の端数処理で丸める")]
    [InlineData(RoundingMode.Floor, 188)]
    [InlineData(RoundingMode.HalfUp, 188)]
    [InlineData(RoundingMode.Ceiling, 189)]
    public void Tax_follows_the_rounding_mode(RoundingMode mode, int expected)
    {
        // 2,353円の8% = 188.24円
        var total = Assert.Single(InvoiceTaxRule.Summarize([Reduced(2_558m), Reduced(-205m)], mode));

        Assert.Equal(expected, total.TaxAmount);
    }

    [Fact(DisplayName = "返品だけの請求書は、差し引きの額も税額もマイナス(絶対値を丸める)")]
    public void Returns_only_make_a_negative_tax()
    {
        // −333円の8% = −26.64円 → 切り捨てで −26円
        var total = Assert.Single(InvoiceTaxRule.Summarize([Reduced(-333m)], RoundingMode.Floor));

        Assert.Equal((-333m, -26m), (total.TaxableAmount, total.TaxAmount));
    }

    [Fact(DisplayName = "打ち消し合って0円になった税率も、0円として残す(その税率の取引があったことが分かる)")]
    public void Zero_net_rate_is_kept()
    {
        var totals = InvoiceTaxRule.Summarize([Standard(1_068m), Standard(-1_068m), Reduced(100m)], RoundingMode.Floor);

        Assert.Equal(
            [(TaxCategory.Standard, 0m, 0m), (TaxCategory.Reduced, 100m, 8m)],
            totals.Select(total => (total.TaxCategory, total.TaxableAmount, total.TaxAmount)));
    }

    [Fact(DisplayName = "同じ区分でも、税率が違えば分ける(税率が変わる前と後の取引)")]
    public void Different_percents_are_separated()
    {
        var totals = InvoiceTaxRule.Summarize(
            [Standard(1_000m), new InvoiceTaxableLine(TaxCategory.Standard, 12m, 1_000m)], RoundingMode.Floor);

        Assert.Equal([(12m, 120m), (10m, 100m)], totals.Select(total => (total.TaxPercent, total.TaxAmount)));
    }

    private static InvoiceTaxableLine Reduced(decimal amount) => new(TaxCategory.Reduced, 8m, amount);

    private static InvoiceTaxableLine Standard(decimal amount) => new(TaxCategory.Standard, 10m, amount);
}
