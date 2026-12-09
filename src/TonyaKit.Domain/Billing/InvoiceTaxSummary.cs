using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Billing;

/// <summary>請求書の、税率ごとの合計(税抜の差し引きの額)と消費税額。発行した時の計算の結果を持つ(<see cref="InvoiceTaxRule"/>)。</summary>
public sealed class InvoiceTaxSummary
{
    // 保存の仕組みが読み出すときに使う
    private InvoiceTaxSummary()
    {
    }

    internal InvoiceTaxSummary(Guid id, TaxCategory taxCategory, decimal taxPercent, decimal taxableAmount, decimal taxAmount)
    {
        Id = id;
        TaxCategory = taxCategory;
        TaxPercent = taxPercent;
        TaxableAmount = taxableAmount;
        TaxAmount = taxAmount;
    }

    public Guid Id { get; private set; }

    public TaxCategory TaxCategory { get; private set; }

    /// <summary>税率(百分率。10% なら 10)。</summary>
    public decimal TaxPercent { get; private set; }

    /// <summary>この税率の、税抜の差し引きの額(返品と赤を引いた額)。</summary>
    public decimal TaxableAmount { get; private set; }

    /// <summary>この税率の消費税額(差し引きの額に、1回だけ税率をかけて丸めた額)。</summary>
    public decimal TaxAmount { get; private set; }
}
