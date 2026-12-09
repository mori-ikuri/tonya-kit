using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;
using static TonyaKit.Domain.Tests.Sales.SalesTestData;

namespace TonyaKit.Domain.Tests.Sales;

/// <summary>返品(元の売上を指す、マイナスの売上)の決まり。</summary>
public class SaleReturnTests
{
    private static readonly DateOnly ReturnedOn = new(2027, 1, 15);

    [Fact(DisplayName = "返品は、元の売上を指すマイナスの売上になる。売上の日は返品の日、得意先・受注・単価・税率の区分は元の売上から")]
    public void Return_is_a_negative_sale_pointing_to_the_original()
    {
        var original = ShippedSale();
        var id = Guid.CreateVersion7();

        var sale = Sale.CreateReturn(
            original, [], [new SaleReturnLineInput(original.Lines[1].Id, 6)], ReturnedOn, id, "SA-2701-0005", RoundingMode.Floor).Value;

        Assert.Equal((id, "SA-2701-0005", SaleKind.Return), (sale.Id, sale.Number, sale.Kind));
        Assert.Equal((null, original.Id), (sale.ShipmentId, sale.OriginalSaleId));
        Assert.Equal((original.SalesOrderId, original.CustomerId), (sale.SalesOrderId, sale.CustomerId));
        Assert.Equal(ReturnedOn, sale.SalesDate);
        var line = Assert.Single(sale.Lines);
        Assert.Equal(
            (1, OtherProductId, -6, 178m, -1068m, TaxCategory.Standard, original.Lines[1].Id),
            (line.LineNumber, line.ProductId, line.Quantity, line.UnitPrice, line.Amount, line.TaxCategory, line.OriginalLineId));
        Assert.Equal(-1068m, sale.TotalAmount);
    }

    [Theory(DisplayName = "返品の金額は、返す数 × 元の単価を端数処理で丸めて、マイナスにする(元の売上と、ちょうど打ち消し合う)")]
    [InlineData(RoundingMode.Floor, -268)]
    [InlineData(RoundingMode.HalfUp, -269)]
    [InlineData(RoundingMode.Ceiling, -269)]
    public void Return_amount_is_rounded_like_the_original(RoundingMode roundingMode, int expected)
    {
        var original = ShippedSale();

        // 89.50 × 3 = 268.5
        var sale = Sale.CreateReturn(
            original, [], [new SaleReturnLineInput(original.Lines[0].Id, 3)], ReturnedOn, Guid.CreateVersion7(), "SA-2701-0005", roundingMode).Value;

        Assert.Equal(expected, Assert.Single(sale.Lines).Amount);
    }

    [Fact(DisplayName = "返せる数は、売った数から、これまでに返した数を引いた数まで(明細ごと)")]
    public void Returnable_quantity_is_limited_by_earlier_returns()
    {
        var original = ShippedSale();
        var first = Sale.CreateReturn(
            original, [], [new SaleReturnLineInput(original.Lines[0].Id, 10)], ReturnedOn, Guid.CreateVersion7(), "SA-2701-0005", RoundingMode.Floor).Value;

        // 24個のうち10個を返したので、あと14個まで
        var tooMany = Sale.CreateReturn(
            original, [first], [new SaleReturnLineInput(original.Lines[0].Id, 15)], ReturnedOn, Guid.CreateVersion7(), "SA-2701-0006", RoundingMode.Floor);
        var rest = Sale.CreateReturn(
            original, [first], [new SaleReturnLineInput(original.Lines[0].Id, 14), new SaleReturnLineInput(original.Lines[1].Id, 6)], ReturnedOn, Guid.CreateVersion7(), "SA-2701-0006", RoundingMode.Floor);

        Assert.Equal(SalesErrors.ReturnQuantityTooLarge, tooMany.Error);
        Assert.True(rest.IsSuccess, rest.Error?.Message);
        Assert.Equal([-14, -6], rest.Value.Lines.Select(line => line.Quantity));

        // 全部返したあとは、もう返せない
        var none = Sale.ValidateReturn(
            original, [first, rest.Value], [new SaleReturnLineInput(original.Lines[1].Id, 1)], ReturnedOn);
        Assert.Equal(SalesErrors.ReturnQuantityTooLarge, none.Error);
    }

    [Fact(DisplayName = "返品と赤からは、返品できない(出荷の売上か、黒から返す)")]
    public void Only_shipment_sales_and_corrections_can_be_returned()
    {
        var original = ShippedSale();
        var returned = Sale.CreateReturn(
            original, [], [new SaleReturnLineInput(original.Lines[0].Id, 1)], ReturnedOn, Guid.CreateVersion7(), "SA-2701-0005", RoundingMode.Floor).Value;

        var fromReturn = Sale.ValidateReturn(returned, [], [new SaleReturnLineInput(returned.Lines[0].Id, 1)], ReturnedOn);

        Assert.Equal(SalesErrors.NotReturnable, fromReturn.Error);
    }

    [Fact(DisplayName = "返品の日は、元の売上の日より前にできない(同じ日はできる)")]
    public void Return_date_cannot_be_before_the_sales_date()
    {
        var original = ShippedSale();
        SaleReturnLineInput[] lines = [new(original.Lines[0].Id, 1)];

        Assert.Equal(
            SalesErrors.ReturnDateBeforeSalesDate,
            Sale.ValidateReturn(original, [], lines, original.SalesDate.AddDays(-1)).Error);
        Assert.True(Sale.ValidateReturn(original, [], lines, original.SalesDate).IsSuccess);
    }

    [Fact(DisplayName = "返す明細が無い・数が0以下・元の売上に無い明細を指していると、返品を立てない")]
    public void Invalid_return_lines_are_rejected()
    {
        var original = ShippedSale();
        var otherSale = ShippedSale();

        Assert.Equal(SalesErrors.NoReturnLines, Sale.ValidateReturn(original, [], [], ReturnedOn).Error);
        Assert.Equal(
            SalesErrors.InvalidQuantity,
            Sale.ValidateReturn(original, [], [new SaleReturnLineInput(original.Lines[0].Id, 0)], ReturnedOn).Error);
        Assert.Equal(
            SalesErrors.InvalidQuantity,
            Sale.ValidateReturn(original, [], [new SaleReturnLineInput(original.Lines[0].Id, -1)], ReturnedOn).Error);
        Assert.Equal(
            SalesErrors.LineNotInOriginalSale,
            Sale.ValidateReturn(original, [], [new SaleReturnLineInput(otherSale.Lines[0].Id, 1)], ReturnedOn).Error);
    }

    [Fact(DisplayName = "元の売上を指していない売上を「これまでの返品」として渡すと、止める(呼ぶ側のまちがい)")]
    public void Unrelated_sales_are_a_programming_error()
    {
        var original = ShippedSale();
        var otherSale = ShippedSale();

        Assert.Throws<ArgumentException>(() => Sale.ValidateReturn(
            original, [otherSale], [new SaleReturnLineInput(original.Lines[0].Id, 1)], ReturnedOn));
    }
}
