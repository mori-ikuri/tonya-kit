namespace TonyaKit.Domain.Tax;

/// <summary>税(税率の表)の決まりに反したときの失敗。</summary>
public static class TaxErrors
{
    public static readonly Error InvalidTaxCategory =
        new("tax.invalid_tax_category", "税率の区分を選んでください。");

    public static readonly Error InvalidPercent =
        new("tax.invalid_percent", "税率は0以上100以下で、小数は2桁までです。");

    public static readonly Error RateNotFound =
        new("tax.rate_not_found", "その日に使える税率が、税率の表にありません。");
}
