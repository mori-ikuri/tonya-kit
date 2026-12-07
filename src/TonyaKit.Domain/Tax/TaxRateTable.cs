using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Tax;

/// <summary>
/// 税率の表。日付と税率の区分を渡すと、その日に使う税率を返す
/// (開始日がその日より前か同じ行のうち、いちばん新しいもの)。
/// </summary>
public sealed class TaxRateTable
{
    private readonly List<TaxRate> _rates;

    /// <summary>
    /// 表を作る。同じ区分・同じ開始日の行が2つあると、どちらを使うか決められないので、受け付けない
    /// (DBでも同じ組み合わせを断っているので、ここに来るのは、思いがけない失敗だけ)。
    /// </summary>
    public TaxRateTable(IEnumerable<TaxRate> rates)
    {
        ArgumentNullException.ThrowIfNull(rates);

        _rates = rates.OrderBy(rate => rate.TaxCategory).ThenBy(rate => rate.EffectiveFrom).ToList();

        var duplicate = _rates
            .GroupBy(rate => (rate.TaxCategory, rate.EffectiveFrom))
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException(
                $"同じ区分({duplicate.Key.TaxCategory})・同じ開始日({duplicate.Key.EffectiveFrom:yyyy-MM-dd})の税率が、2つあります。",
                nameof(rates));
        }
    }

    /// <summary>表の行。区分の順、開始日の古い順。</summary>
    public IReadOnlyList<TaxRate> Rates => _rates;

    /// <summary>その日に使う税率。表に無ければ(開始日より前の日など)、失敗を返す。</summary>
    public Result<TaxRate> RateOn(TaxCategory taxCategory, DateOnly date)
    {
        var rate = _rates.LastOrDefault(rate => rate.TaxCategory == taxCategory && rate.EffectiveFrom <= date);
        if (rate is null)
        {
            return TaxErrors.RateNotFound;
        }

        return rate;
    }
}
