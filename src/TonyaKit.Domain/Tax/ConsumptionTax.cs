namespace TonyaKit.Domain.Tax;

/// <summary>
/// 消費税額の計算の部品。
/// 請求書1枚につき、税率ごとに税抜の金額を合計し、消費税額を1回だけ計算して端数処理する。
/// 行ごとに計算して足し上げない(docs/03 の「消費税の計算」)。請求書での使い方は <c>InvoiceTaxRule</c>(期1-3)。
/// </summary>
public static class ConsumptionTax
{
    /// <summary>
    /// 同じ税率の、税抜の金額(円の整数)を合計してから、消費税額を1回だけ計算して丸める。
    /// 例:8%の明細が 333円・333円・334円 なら、合計1,000円に1回かけて 80円(行ごとなら 78円になる)。
    /// </summary>
    public static decimal OnTotal(IEnumerable<decimal> taxableAmounts, TaxRate rate, RoundingMode rounding)
    {
        ArgumentNullException.ThrowIfNull(rate);
        return OnTotal(taxableAmounts, rate.Percent, rounding);
    }

    /// <summary>
    /// 税率を百分率(10% なら 10)で渡す形。請求書は、行ごとに、発行した時の税率の値を写して持つので、この形で計算する。
    /// 差し引きの合計がマイナス(返品が多い)なら、消費税額もマイナス(絶対値を丸めてから符号を戻す)。
    /// </summary>
    public static decimal OnTotal(IEnumerable<decimal> taxableAmounts, decimal percent, RoundingMode rounding)
    {
        ArgumentNullException.ThrowIfNull(taxableAmounts);

        var total = 0m;
        foreach (var amount in taxableAmounts)
        {
            // 行の金額は、先に円の整数に丸めてある(docs/05「お金・数量・日付」)
            if (amount != decimal.Truncate(amount))
            {
                throw new ArgumentException("税抜の金額は、円の整数で渡してください。", nameof(taxableAmounts));
            }

            total += amount;
        }

        return YenRounding.Round(total * percent / 100m, rounding);
    }
}
