using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Tax;

/// <summary>
/// 税率。税率の区分ごとに、適用の開始日つきで持つ(例:軽減は 2019-10-01 から 8%)。
/// 税率が変わるときは、行を書き換えずに、新しい開始日の行を足す。
/// </summary>
public sealed class TaxRate
{
    // 保存の仕組みが読み出すときに使う
    private TaxRate()
    {
    }

    private TaxRate(Guid id, TaxCategory taxCategory, DateOnly effectiveFrom, decimal percent)
    {
        Id = id;
        TaxCategory = taxCategory;
        EffectiveFrom = effectiveFrom;
        Percent = percent;
    }

    public Guid Id { get; private set; }

    public TaxCategory TaxCategory { get; private set; }

    /// <summary>適用の開始日。この日から、次の開始日の前の日まで使う。</summary>
    public DateOnly EffectiveFrom { get; private set; }

    /// <summary>税率を百分率で持つ(10% なら 10)。</summary>
    public decimal Percent { get; private set; }

    public static Result<TaxRate> Create(Guid id, TaxCategory taxCategory, DateOnly effectiveFrom, decimal percent)
    {
        if (!Enum.IsDefined(taxCategory))
        {
            return TaxErrors.InvalidTaxCategory;
        }

        if (percent < 0m || percent > 100m || decimal.Round(percent, 2) != percent)
        {
            return TaxErrors.InvalidPercent;
        }

        return new TaxRate(id, taxCategory, effectiveFrom, percent);
    }
}
