using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Tax;

namespace TonyaKit.Domain.Billing;

/// <summary>
/// 請求書の、税率ごとの合計と消費税額の出し方(docs/phase-1.md 1-3 の「始める前に決めること」の2つめの決定)。この出し方は、ここだけにまとめる。
/// ・税率(区分と率の組)ごとに、行の金額(返品と赤はマイナス)を足し合わせた、差し引きの額を出す。
/// ・消費税額は、その差し引きの額に、1回だけ税率をかけて、会社の設定の端数処理で丸める(行ごとに計算して足し上げない)。
/// 売上と返品を分けて書く形に変えるときは、ここだけを直す(請求書の行・保存・画面は変えない)。
/// </summary>
public static class InvoiceTaxRule
{
    /// <summary>税率ごとの合計と消費税額。標準(10%)、軽減(8%)の順(同じ区分で率が違えば、率の高い順)。</summary>
    public static IReadOnlyList<InvoiceTaxTotal> Summarize(IEnumerable<InvoiceTaxableLine> lines, RoundingMode roundingMode)
    {
        ArgumentNullException.ThrowIfNull(lines);

        return lines
            .GroupBy(line => (line.TaxCategory, line.TaxPercent))
            .OrderBy(group => group.Key.TaxCategory)
            .ThenByDescending(group => group.Key.TaxPercent)
            .Select(group => new InvoiceTaxTotal(
                group.Key.TaxCategory,
                group.Key.TaxPercent,
                group.Sum(line => line.Amount),
                ConsumptionTax.OnTotal(group.Select(line => line.Amount), group.Key.TaxPercent, roundingMode)))
            .ToList();
    }
}

/// <summary>税の計算に使う、請求書の行の中身(税率の区分・税率・金額)。金額は、返品と赤ならマイナス。</summary>
public readonly record struct InvoiceTaxableLine(TaxCategory TaxCategory, decimal TaxPercent, decimal Amount);

/// <summary>税率ごとの合計(税抜の差し引きの額)と、消費税額。</summary>
public sealed record InvoiceTaxTotal(TaxCategory TaxCategory, decimal TaxPercent, decimal TaxableAmount, decimal TaxAmount);
