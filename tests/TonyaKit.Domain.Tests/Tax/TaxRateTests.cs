using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Tax;

namespace TonyaKit.Domain.Tests.Tax;

/// <summary>税率の表。区分ごとに、適用の開始日つきの税率を持ち、日付を渡すと、その日の税率を返す。</summary>
public class TaxRateTests
{
    private static readonly DateOnly October2019 = new(2019, 10, 1);

    [Theory(DisplayName = "その日の税率を返す(標準10%・軽減8%。開始日は 2019-10-01)")]
    [InlineData(TaxCategory.Standard, "2019-10-01", 10)]
    [InlineData(TaxCategory.Reduced, "2019-10-01", 8)]
    [InlineData(TaxCategory.Standard, "2027-01-04", 10)]
    [InlineData(TaxCategory.Reduced, "2027-01-04", 8)]
    public void Returns_the_rate_of_the_day(TaxCategory category, string date, int expectedPercent)
    {
        var table = new TaxRateTable([Rate(TaxCategory.Standard, October2019, 10m), Rate(TaxCategory.Reduced, October2019, 8m)]);

        var rate = table.RateOn(category, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture));

        Assert.True(rate.IsSuccess);
        Assert.Equal(expectedPercent, rate.Value.Percent);
        Assert.Equal(category, rate.Value.TaxCategory);
    }

    [Fact(DisplayName = "開始日より前の日は、表に税率が無いので失敗を返す")]
    public void Day_before_the_first_effective_date_has_no_rate()
    {
        var table = new TaxRateTable([Rate(TaxCategory.Standard, October2019, 10m)]);

        var rate = table.RateOn(TaxCategory.Standard, new DateOnly(2019, 9, 30));

        Assert.Equal(TaxErrors.RateNotFound, rate.Error);
    }

    [Fact(DisplayName = "区分の行が無ければ、失敗を返す")]
    public void Category_without_rows_has_no_rate()
    {
        var table = new TaxRateTable([Rate(TaxCategory.Standard, October2019, 10m)]);

        Assert.Equal(TaxErrors.RateNotFound, table.RateOn(TaxCategory.Reduced, new DateOnly(2027, 1, 4)).Error);
    }

    [Fact(DisplayName = "税率が変わったら、新しい開始日の行を足す。開始日の前の日までは、前の税率")]
    public void New_row_takes_effect_from_its_start_date()
    {
        // 表の作りを確かめるための、架空の税率の変更
        var table = new TaxRateTable(
        [
            Rate(TaxCategory.Reduced, new DateOnly(2031, 4, 1), 5m),
            Rate(TaxCategory.Reduced, October2019, 8m),
        ]);

        Assert.Equal(8m, table.RateOn(TaxCategory.Reduced, new DateOnly(2031, 3, 31)).Value.Percent);
        Assert.Equal(5m, table.RateOn(TaxCategory.Reduced, new DateOnly(2031, 4, 1)).Value.Percent);
        Assert.Equal([October2019, new DateOnly(2031, 4, 1)], table.Rates.Select(rate => rate.EffectiveFrom));
    }

    [Fact(DisplayName = "同じ区分・同じ開始日の行が2つある表は、作れない")]
    public void Duplicate_rows_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new TaxRateTable(
        [
            Rate(TaxCategory.Standard, October2019, 10m),
            Rate(TaxCategory.Standard, October2019, 8m),
        ]));
    }

    [Theory(DisplayName = "税率は0以上100以下で、小数は2桁まで")]
    [InlineData("0", true)]
    [InlineData("8", true)]
    [InlineData("6.24", true)]
    [InlineData("100", true)]
    [InlineData("-1", false)]
    [InlineData("100.01", false)]
    [InlineData("8.125", false)]
    public void Percent_must_be_valid(string percent, bool expected)
    {
        var value = decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture);

        var created = TaxRate.Create(Guid.CreateVersion7(), TaxCategory.Standard, October2019, value);

        Assert.Equal(expected, created.IsSuccess);
        if (!expected)
        {
            Assert.Equal(TaxErrors.InvalidPercent, created.Error);
        }
    }

    [Fact(DisplayName = "知らない税率の区分では、税率を作れない")]
    public void Unknown_category_is_rejected()
    {
        var created = TaxRate.Create(Guid.CreateVersion7(), (TaxCategory)99, October2019, 10m);

        Assert.Equal(TaxErrors.InvalidTaxCategory, created.Error);
    }

    internal static TaxRate Rate(TaxCategory category, DateOnly effectiveFrom, decimal percent) =>
        TaxRate.Create(Guid.CreateVersion7(), category, effectiveFrom, percent).Value;
}
