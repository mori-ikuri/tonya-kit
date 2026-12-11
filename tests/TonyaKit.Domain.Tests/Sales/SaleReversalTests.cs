using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;
using static TonyaKit.Domain.Tests.Sales.SalesTestData;

namespace TonyaKit.Domain.Tests.Sales;

/// <summary>赤黒(取り消しの伝票と正しい伝票で直す)の決まり。</summary>
public class SaleReversalTests
{
    private static readonly (Guid, string) RedNumber = (Guid.CreateVersion7(), "SA-2701-0010");
    private static readonly (Guid, string) BlackNumber = (Guid.CreateVersion7(), "SA-2701-0011");

    [Fact(DisplayName = "赤黒で直すと、赤は元の明細を全部マイナスにし、黒は単価を直した明細になる。日付はどちらも元の売上の日")]
    public void Reversal_makes_a_red_and_a_black_sale()
    {
        var original = ShippedSale();

        var (red, black) = Sale.Reverse(
            original, [], [new SaleCorrectionLineInput(original.Lines[1].Id, 168m)], RedNumber, BlackNumber, RoundingMode.Floor).Value;

        Assert.Equal((RedNumber.Item1, "SA-2701-0010", SaleKind.Reversal), (red.Id, red.Number, red.Kind));
        Assert.Equal((BlackNumber.Item1, "SA-2701-0011", SaleKind.Correction), (black.Id, black.Number, black.Kind));
        foreach (var sale in new[] { red, black })
        {
            Assert.Equal((original.Id, (Guid?)null), (sale.OriginalSaleId!.Value, sale.ShipmentId));
            Assert.Equal((original.SalesOrderId, original.CustomerId), (sale.SalesOrderId, sale.CustomerId));
            Assert.Equal(original.SalesDate, sale.SalesDate);
            Assert.Equal(original.Lines.Select(line => (Guid?)line.Id), sale.Lines.Select(line => line.OriginalLineId));
            Assert.Equal(original.Lines.Select(line => line.TaxCategory), sale.Lines.Select(line => line.TaxCategory));
        }

        // 赤は、元の売上と、ちょうど打ち消し合う
        Assert.Equal(
            [(1, -24, 89.50m, -2148m), (2, -6, 178m, -1068m)],
            red.Lines.Select(line => (line.LineNumber, line.Quantity, line.UnitPrice, line.Amount)));
        Assert.Equal(0m, original.TotalAmount + red.TotalAmount);

        // 黒は、直した単価で計算し直す(1行目は、渡さなかったので元の単価のまま)
        Assert.Equal(
            [(1, 24, 89.50m, 2148m), (2, 6, 168m, 1008m)],
            black.Lines.Select(line => (line.LineNumber, line.Quantity, line.UnitPrice, line.Amount)));
    }

    [Theory(DisplayName = "黒の金額は、数量 × 直した単価を、端数処理で丸める")]
    [InlineData(RoundingMode.Floor, 2136)]
    [InlineData(RoundingMode.HalfUp, 2137)]
    [InlineData(RoundingMode.Ceiling, 2137)]
    public void Correction_amount_is_rounded(RoundingMode roundingMode, int expected)
    {
        var original = ShippedSale();

        // 24 × 89.04 = 2136.96
        var (_, black) = Sale.Reverse(
            original, [], [new SaleCorrectionLineInput(original.Lines[0].Id, 89.04m)], RedNumber, BlackNumber, roundingMode).Value;

        Assert.Equal(expected, black.Lines[0].Amount);
    }

    [Fact(DisplayName = "1つの売上は1回だけ赤黒で直せる。もう一度直すときは、黒を直す")]
    public void A_sale_can_be_reversed_only_once()
    {
        var original = ShippedSale();
        var (red, black) = Sale.Reverse(
            original, [], [new SaleCorrectionLineInput(original.Lines[0].Id, 80m)], RedNumber, BlackNumber, RoundingMode.Floor).Value;

        var again = Sale.ValidateReversal(original, [red, black], [new SaleCorrectionLineInput(original.Lines[0].Id, 70m)]);
        var fromBlack = Sale.Reverse(
            black, [], [new SaleCorrectionLineInput(black.Lines[0].Id, 70m)], (Guid.CreateVersion7(), "SA-2701-0012"), (Guid.CreateVersion7(), "SA-2701-0013"), RoundingMode.Floor);

        Assert.Equal(SalesErrors.AlreadyReversed, again.Error);
        Assert.True(fromBlack.IsSuccess, fromBlack.Error?.Message);
        Assert.Equal(black.Id, fromBlack.Value.Reversal.OriginalSaleId);
        Assert.Equal(1680m, fromBlack.Value.Correction.Lines[0].Amount);
    }

    [Fact(DisplayName = "返品のある売上と、返品・赤の売上は、赤黒で直せない")]
    public void Returns_and_reversals_cannot_be_corrected()
    {
        var original = ShippedSale();
        var returned = Sale.CreateReturn(
            original, [], [new SaleReturnLineInput(original.Lines[0].Id, 1)], new DateOnly(2027, 1, 15), Guid.CreateVersion7(), "SA-2701-0005", RoundingMode.Floor).Value;
        var other = ShippedSale();
        var (red, _) = Sale.Reverse(
            other, [], [new SaleCorrectionLineInput(other.Lines[0].Id, 80m)], RedNumber, BlackNumber, RoundingMode.Floor).Value;

        Assert.Equal(
            SalesErrors.CorrectionAfterReturn,
            Sale.ValidateReversal(original, [returned], [new SaleCorrectionLineInput(original.Lines[0].Id, 80m)]).Error);
        Assert.Equal(
            SalesErrors.NotCorrectable,
            Sale.ValidateReversal(returned, [], [new SaleCorrectionLineInput(returned.Lines[0].Id, 80m)]).Error);
        Assert.Equal(
            SalesErrors.NotCorrectable,
            Sale.ValidateReversal(red, [], [new SaleCorrectionLineInput(red.Lines[0].Id, 80m)]).Error);
    }

    [Fact(DisplayName = "単価が1つも変わっていない・決まりに合わない単価・元の売上に無い明細では、赤黒で直さない")]
    public void Invalid_corrections_are_rejected()
    {
        var original = ShippedSale();
        var other = ShippedSale();

        Assert.Equal(SalesErrors.NothingToCorrect, Sale.ValidateReversal(original, [], []).Error);
        Assert.Equal(
            SalesErrors.NothingToCorrect,
            Sale.ValidateReversal(original, [], [new SaleCorrectionLineInput(original.Lines[0].Id, 89.50m)]).Error);
        Assert.Equal(
            SalesErrors.InvalidUnitPrice,
            Sale.ValidateReversal(original, [], [new SaleCorrectionLineInput(original.Lines[0].Id, -1m)]).Error);
        Assert.Equal(
            SalesErrors.InvalidUnitPrice,
            Sale.ValidateReversal(original, [], [new SaleCorrectionLineInput(original.Lines[0].Id, 89.505m)]).Error);
        Assert.Equal(
            SalesErrors.LineNotInOriginalSale,
            Sale.ValidateReversal(original, [], [new SaleCorrectionLineInput(other.Lines[0].Id, 80m)]).Error);
    }

    [Fact(DisplayName = "黒からは返品できる。赤黒で取り消した元の売上からは、返品できない")]
    public void Returns_go_to_the_correction()
    {
        var original = ShippedSale();
        var (red, black) = Sale.Reverse(
            original, [], [new SaleCorrectionLineInput(original.Lines[0].Id, 80m)], RedNumber, BlackNumber, RoundingMode.Floor).Value;
        var returnedOn = new DateOnly(2027, 1, 20);

        var fromOriginal = Sale.ValidateReturn(original, [red, black], [new SaleReturnLineInput(original.Lines[0].Id, 1)], returnedOn);
        var fromBlack = Sale.CreateReturn(
            black, [], [new SaleReturnLineInput(black.Lines[0].Id, 1)], returnedOn, Guid.CreateVersion7(), "SA-2701-0012", RoundingMode.Floor);

        Assert.Equal(SalesErrors.ReturnAfterReversal, fromOriginal.Error);
        Assert.True(fromBlack.IsSuccess, fromBlack.Error?.Message);
        Assert.Equal((-1, 80m, -80m), (fromBlack.Value.Lines[0].Quantity, fromBlack.Value.Lines[0].UnitPrice, fromBlack.Value.Lines[0].Amount));
    }
}
