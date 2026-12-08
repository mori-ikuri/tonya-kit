namespace TonyaKit.Domain.Sales;

/// <summary>数量の単位。入力のときに選ぶだけで、持つのはバラ(最小の単位)の数。</summary>
public enum QuantityUnit
{
    /// <summary>バラ(最小の単位)。</summary>
    Piece = 1,

    /// <summary>ケース。1ケースに、入数のバラが入る。</summary>
    Case = 2,
}

/// <summary>入力した数量を、バラの数に直す(ケースは、入数を掛ける)。</summary>
public static class QuantityConversion
{
    public static Result<int> ToPieces(int quantity, QuantityUnit unit, int unitsPerCase)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(unitsPerCase, 1);

        if (!Enum.IsDefined(unit))
        {
            return SalesErrors.InvalidQuantityUnit;
        }

        if (quantity < 1)
        {
            return SalesErrors.InvalidQuantity;
        }

        if (unit == QuantityUnit.Piece)
        {
            return quantity;
        }

        var pieces = (long)quantity * unitsPerCase;
        if (pieces > int.MaxValue)
        {
            return SalesErrors.QuantityTooLarge;
        }

        return (int)pieces;
    }
}
