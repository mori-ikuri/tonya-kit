namespace TonyaKit.Domain.MasterData;

/// <summary>単価の決まり。税抜で、0以上、小数は2桁まで。</summary>
public static class UnitPriceRule
{
    public static bool IsValid(decimal unitPrice) =>
        unitPrice >= 0m && decimal.Round(unitPrice, 2) == unitPrice;
}
