using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.Tests.Sales;

/// <summary>数量の入力(バラかケース)を、持つ形(バラの整数)に直す。</summary>
public class QuantityConversionTests
{
    [Theory(DisplayName = "バラはそのまま、ケースは入数を掛けたバラの数になる")]
    [InlineData(5, QuantityUnit.Piece, 24, 5)]
    [InlineData(2, QuantityUnit.Case, 6, 12)]
    [InlineData(1, QuantityUnit.Case, 1, 1)]
    [InlineData(3, QuantityUnit.Case, 24, 72)]
    public void Converts_to_pieces(int quantity, QuantityUnit unit, int unitsPerCase, int expected)
    {
        var result = QuantityConversion.ToPieces(quantity, unit, unitsPerCase);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(expected, result.Value);
    }

    [Theory(DisplayName = "数量が1より小さければ、バラでもケースでも入れられない")]
    [InlineData(0, QuantityUnit.Piece)]
    [InlineData(-1, QuantityUnit.Case)]
    public void Quantity_below_one_fails(int quantity, QuantityUnit unit)
    {
        Assert.Equal(SalesErrors.InvalidQuantity, QuantityConversion.ToPieces(quantity, unit, 6).Error);
    }

    [Fact(DisplayName = "知らない単位は、入れられない")]
    public void Unknown_unit_fails()
    {
        Assert.Equal(SalesErrors.InvalidQuantityUnit, QuantityConversion.ToPieces(1, (QuantityUnit)99, 6).Error);
    }

    [Fact(DisplayName = "バラに直すと、扱える大きさを超える数は、入れられない")]
    public void Too_many_pieces_fails()
    {
        Assert.Equal(SalesErrors.QuantityTooLarge, QuantityConversion.ToPieces(int.MaxValue, QuantityUnit.Case, 2).Error);
        Assert.Equal(int.MaxValue, QuantityConversion.ToPieces(int.MaxValue, QuantityUnit.Case, 1).Value);
    }
}
