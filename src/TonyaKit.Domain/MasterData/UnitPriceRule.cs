namespace TonyaKit.Domain.MasterData;

/// <summary>単価の決まり。税抜で、0以上、小数は2桁まで。</summary>
public static class UnitPriceRule
{
    public static bool IsValid(decimal unitPrice) =>
        unitPrice >= 0m && decimal.Round(unitPrice, 2) == unitPrice;

    /// <summary>
    /// 受注に入れる単価を選ぶ。得意先ごとの単価があればそれ、なければ商品の標準の単価。
    /// (選んだ単価は、受注の画面で直せる)
    /// </summary>
    public static decimal Choose(decimal standardUnitPrice, decimal? customerUnitPrice) =>
        customerUnitPrice ?? standardUnitPrice;
}
