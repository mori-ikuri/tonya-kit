using TonyaKit.Domain.Documents;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.Tests.Sales;

/// <summary>受注の状態の移り変わり(下書き → 確定 → 一部出荷 → 出荷済み、確定 → 取消)と、できる操作・できない操作。</summary>
public class SalesOrderTests
{
    [Fact(DisplayName = "受注は、明細のない下書きとして作られる")]
    public void CreateDraft_StartsAsDraftWithoutLines()
    {
        var id = Guid.CreateVersion7();

        var result = SalesOrder.CreateDraft(id, "SO-2701-0001", SalesTestData.CustomerId, SalesTestData.OrderDate);

        Assert.True(result.IsSuccess);
        var order = result.Value;
        Assert.Equal(id, order.Id);
        Assert.Equal("SO-2701-0001", order.Number);
        Assert.Equal(SalesTestData.CustomerId, order.CustomerId);
        Assert.Equal(SalesTestData.OrderDate, order.OrderDate);
        Assert.Equal(SalesOrderStatus.Draft, order.Status);
        Assert.Empty(order.Lines);
    }

    [Fact(DisplayName = "得意先のない受注は作れない")]
    public void CreateDraft_WithoutCustomer_Fails()
    {
        var result = SalesOrder.CreateDraft(Guid.CreateVersion7(), "SO-2701-0001", Guid.Empty, SalesTestData.OrderDate);

        Assert.True(result.IsFailure);
        Assert.Equal(SalesErrors.CustomerRequired, result.Error);
    }

    [Fact(DisplayName = "下書きには、明細を入れられる(行の番号は1から)")]
    public void ReplaceLines_OnDraft_SetsLinesInOrder()
    {
        var order = SalesTestData.Draft();
        var tea = Guid.CreateVersion7();
        var soap = Guid.CreateVersion7();

        var result = order.ReplaceLines(
        [
            new SalesOrderLineInput(tea, 24, 89.5m),
            new SalesOrderLineInput(soap, 6, 178m),
        ]);

        Assert.True(result.IsSuccess);
        Assert.Collection(
            order.Lines,
            line =>
            {
                Assert.Equal(1, line.LineNumber);
                Assert.Equal(tea, line.ProductId);
                Assert.Equal(24, line.Quantity);
                Assert.Equal(89.5m, line.UnitPrice);
            },
            line =>
            {
                Assert.Equal(2, line.LineNumber);
                Assert.Equal(soap, line.ProductId);
                Assert.Equal(6, line.Quantity);
                Assert.Equal(178m, line.UnitPrice);
            });
        Assert.Equal(2, order.Lines.Select(line => line.Id).Distinct().Count());
    }

    [Fact(DisplayName = "下書きの明細は、何度でも入れ替えられる")]
    public void ReplaceLines_OnDraft_ReplacesPreviousLines()
    {
        var order = SalesTestData.DraftWithLine();
        var other = Guid.CreateVersion7();

        var result = order.ReplaceLines([new SalesOrderLineInput(other, 3, 100m)]);

        Assert.True(result.IsSuccess);
        var line = Assert.Single(order.Lines);
        Assert.Equal(other, line.ProductId);
        Assert.Equal(1, line.LineNumber);
    }

    [Theory(DisplayName = "数量が1より小さい明細は入れられない")]
    [InlineData(0)]
    [InlineData(-1)]
    public void ReplaceLines_WithInvalidQuantity_FailsAndKeepsLines(int quantity)
    {
        var order = SalesTestData.DraftWithLine();
        var before = order.Lines.ToList();

        var result = order.ReplaceLines(
        [
            new SalesOrderLineInput(SalesTestData.ProductId, 5, 100m),
            new SalesOrderLineInput(SalesTestData.ProductId, quantity, 100m),
        ]);

        Assert.Equal(SalesErrors.InvalidQuantity, result.Error);
        Assert.Equal(before, order.Lines);
    }

    [Theory(DisplayName = "単価が負か、小数3桁より細かい明細は入れられない")]
    [InlineData("-1")]
    [InlineData("10.005")]
    public void ReplaceLines_WithInvalidUnitPrice_Fails(string unitPrice)
    {
        var order = SalesTestData.Draft();

        var result = order.ReplaceLines(
            [new SalesOrderLineInput(SalesTestData.ProductId, 1, decimal.Parse(unitPrice, System.Globalization.CultureInfo.InvariantCulture))]);

        Assert.Equal(SalesErrors.InvalidUnitPrice, result.Error);
        Assert.Empty(order.Lines);
    }

    [Fact(DisplayName = "商品のない明細は入れられない")]
    public void ReplaceLines_WithoutProduct_Fails()
    {
        var order = SalesTestData.Draft();

        var result = order.ReplaceLines([new SalesOrderLineInput(Guid.Empty, 1, 100m)]);

        Assert.Equal(SalesErrors.ProductRequired, result.Error);
    }

    [Fact(DisplayName = "明細の金額(数量 × 単価)は、上限(12桁。999,999,999,999円)ちょうどまで。1円でも超えると断る")]
    public void Line_amount_is_allowed_up_to_the_limit()
    {
        // 999,999 × 1,000,001円 = 999,999,999,999円(上限ちょうど)
        var atLimit = SalesOrder.ValidateAmounts([Line(999_999, 1_000_001m)], RoundingMode.Floor);

        // 1,000,000 × 1,000,000円 = 1,000,000,000,000円(上限を1円超える)
        var over = SalesOrder.ValidateAmounts([Line(1_000_000, 1_000_000m)], RoundingMode.Floor);

        Assert.True(atLimit.IsSuccess, atLimit.Error?.Message);
        Assert.Equal(SalesErrors.AmountTooLarge, over.Error);
    }

    [Fact(DisplayName = "明細の金額の合計も、上限ちょうどまで。どの行も上限の内でも、合計が1円でも超えると断る(行の順によらない)")]
    public void Total_amount_is_allowed_up_to_the_limit()
    {
        // 999,999 × 1,000,000円 + 999,999 × 1円 = 999,999,999,999円(上限ちょうど)
        var atLimit = SalesOrder.ValidateAmounts([Line(999_999, 1_000_000m), Line(999_999, 1m)], RoundingMode.Floor);

        // 999,999 × 1,000,001円(上限ちょうど)+ 1 × 1円 = 1,000,000,000,000円(上限を1円超える)
        var overByOne = SalesOrder.ValidateAmounts([Line(999_999, 1_000_001m), Line(1, 1m)], RoundingMode.Floor);
        var overByOneReversed = SalesOrder.ValidateAmounts([Line(1, 1m), Line(999_999, 1_000_001m)], RoundingMode.Floor);

        // 500,000 × 1,000,000円 を2行 = 1,000,000,000,000円(どちらの行も、上限の半分ほど)
        var twoHalves = SalesOrder.ValidateAmounts(
            [Line(500_000, 1_000_000m), Line(500_000, 1_000_000m)], RoundingMode.Floor);

        Assert.True(atLimit.IsSuccess, atLimit.Error?.Message);
        Assert.Equal(SalesErrors.AmountTooLarge, overByOne.Error);
        Assert.Equal(SalesErrors.AmountTooLarge, overByOneReversed.Error);
        Assert.Equal(SalesErrors.AmountTooLarge, twoHalves.Error);
    }

    // 104 × 9,615,384,615.38円 = 999,999,999,999.52円(切り捨てだけ、上限ちょうど)
    // 102 × 9,803,921,568.62円 = 999,999,999,999.24円(切り捨てと四捨五入が、上限ちょうど)
    [Theory(DisplayName = "明細の金額は、端数処理で円に丸めてから、上限と比べる(同じ明細が、切り捨てなら通り、切り上げなら断る)")]
    [InlineData(104, "9615384615.38", RoundingMode.Floor, true)]
    [InlineData(104, "9615384615.38", RoundingMode.HalfUp, false)]
    [InlineData(104, "9615384615.38", RoundingMode.Ceiling, false)]
    [InlineData(102, "9803921568.62", RoundingMode.Floor, true)]
    [InlineData(102, "9803921568.62", RoundingMode.HalfUp, true)]
    [InlineData(102, "9803921568.62", RoundingMode.Ceiling, false)]
    public void Amounts_are_compared_after_rounding(int quantity, string unitPrice, RoundingMode roundingMode, bool allowed)
    {
        var price = decimal.Parse(unitPrice, System.Globalization.CultureInfo.InvariantCulture);

        var result = SalesOrder.ValidateAmounts([Line(quantity, price)], roundingMode);

        Assert.Equal(allowed, result.IsSuccess);
        if (!allowed)
        {
            Assert.Equal(SalesErrors.AmountTooLarge, result.Error);
        }
    }

    [Fact(DisplayName = "合計は、明細ごとに丸めた額を足して比べる(足してから丸めない。売上の明細の金額と同じ式)")]
    public void Total_is_the_sum_of_rounded_line_amounts()
    {
        // 切り捨て:999,999,999,999.50円 → 999,999,999,999円、0.50円 → 0円。合計は上限ちょうど(足してから丸めると、1円超える)
        var floor = SalesOrder.ValidateAmounts([Line(1, 999_999_999_999.50m), Line(1, 0.50m)], RoundingMode.Floor);

        // 切り上げ:999,999,999,998.50円 → 999,999,999,999円、0.50円 → 1円。合計は上限を1円超える(足してから丸めると、上限ちょうど)
        var ceiling = SalesOrder.ValidateAmounts([Line(1, 999_999_999_998.50m), Line(1, 0.50m)], RoundingMode.Ceiling);

        Assert.True(floor.IsSuccess, floor.Error?.Message);
        Assert.Equal(SalesErrors.AmountTooLarge, ceiling.Error);
    }

    [Fact(DisplayName = "けた外れの単価や数量でも、例外(decimal のあふれ)にならずに断る。単価だけで上限を超える明細は、数量を掛ける前に断る")]
    public void Huge_unit_price_is_rejected_without_overflow()
    {
        (int Quantity, decimal UnitPrice)[] huge =
        [
            (1, 1_000_000_000_000m),
            (int.MaxValue, 999_999_999_999.99m),
            (int.MaxValue, 1_000_000_000_000m),
            (int.MaxValue, decimal.MaxValue),
        ];

        foreach (var (quantity, unitPrice) in huge)
        {
            foreach (var roundingMode in Enum.GetValues<RoundingMode>())
            {
                var result = SalesOrder.ValidateAmounts([Line(quantity, unitPrice)], roundingMode);

                Assert.Equal(SalesErrors.AmountTooLarge, result.Error);
            }
        }
    }

    [Fact(DisplayName = "数量を掛ける前の守りは、断りすぎない(単価 999,999,999,999.99円 × 1 は、切り捨てなら上限ちょうどで通る。切り上げなら断る)")]
    public void Unit_price_guard_does_not_reject_amounts_that_round_down_to_the_limit()
    {
        var floor = SalesOrder.ValidateAmounts([Line(1, 999_999_999_999.99m)], RoundingMode.Floor);
        var ceiling = SalesOrder.ValidateAmounts([Line(1, 999_999_999_999.99m)], RoundingMode.Ceiling);

        Assert.True(floor.IsSuccess, floor.Error?.Message);
        Assert.Equal(SalesErrors.AmountTooLarge, ceiling.Error);
    }

    [Fact(DisplayName = "明細が無ければ、金額の確かめは通る(明細の無い下書きを保存できる)")]
    public void No_lines_pass_the_amount_check()
    {
        var result = SalesOrder.ValidateAmounts([], RoundingMode.Floor);

        Assert.True(result.IsSuccess, result.Error?.Message);
    }

    [Fact(DisplayName = "受注の金額の上限は、保存した書類の金額の上限と同じ(注文書の取り込みの確定で、原本を保存した書類にするときに、書類の決まりで断られないように)")]
    public void Amount_limit_equals_the_stored_document_limit()
    {
        Assert.Equal(999_999_999_999m, SalesOrder.MaxAmount);
        Assert.Equal(StoredDocumentVersion.MaxAmount, SalesOrder.MaxAmount);
    }

    [Fact(DisplayName = "下書きの得意先は変えられる")]
    public void ChangeCustomer_OnDraft_Succeeds()
    {
        var order = SalesTestData.Draft();
        var other = Guid.CreateVersion7();

        var result = order.ChangeCustomer(other);

        Assert.True(result.IsSuccess);
        Assert.Equal(other, order.CustomerId);
    }

    [Fact(DisplayName = "下書きは確定できる(下書き → 確定)")]
    public void Confirm_OnDraftWithLines_BecomesConfirmed()
    {
        var order = SalesTestData.DraftWithLine();

        var result = order.Confirm();

        Assert.True(result.IsSuccess);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
    }

    [Fact(DisplayName = "明細のない下書きは確定できない")]
    public void Confirm_WithoutLines_FailsAndStaysDraft()
    {
        var order = SalesTestData.Draft();

        var result = order.Confirm();

        Assert.Equal(SalesErrors.NoLines, result.Error);
        Assert.Equal(SalesOrderStatus.Draft, order.Status);
    }

    [Fact(DisplayName = "確定した受注は、もう一度は確定できない")]
    public void Confirm_OnConfirmed_Fails()
    {
        var order = SalesTestData.Confirmed();

        var result = order.Confirm();

        Assert.Equal(SalesErrors.AlreadyConfirmed, result.Error);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
    }

    [Fact(DisplayName = "確定した受注は、明細も得意先も書き換えられない")]
    public void Edit_OnConfirmed_FailsAndKeepsContents()
    {
        var order = SalesTestData.Confirmed();
        var linesBefore = order.Lines.ToList();

        var replaced = order.ReplaceLines([new SalesOrderLineInput(Guid.CreateVersion7(), 1, 100m)]);
        var changed = order.ChangeCustomer(Guid.CreateVersion7());

        Assert.Equal(SalesErrors.NotEditable, replaced.Error);
        Assert.Equal(SalesErrors.NotEditable, changed.Error);
        Assert.Equal(linesBefore, order.Lines);
        Assert.Equal(SalesTestData.CustomerId, order.CustomerId);
    }

    [Fact(DisplayName = "出荷済みの受注は、確定も書き換えもできない")]
    public void AnyChange_OnShipped_Fails()
    {
        var order = SalesTestData.Shipped();

        Assert.Equal(SalesErrors.AlreadyConfirmed, order.Confirm().Error);
        Assert.Equal(SalesErrors.NotEditable, order.ReplaceLines([]).Error);
        Assert.Equal(SalesErrors.NotEditable, order.ChangeCustomer(Guid.CreateVersion7()).Error);
        Assert.Equal(SalesOrderStatus.Shipped, order.Status);
    }

    [Fact(DisplayName = "下書きには、納品先と希望の納期を入れられ、何度でも変えられる(空にもできる)")]
    public void Draft_ship_to_and_requested_delivery_date_can_be_changed()
    {
        var order = SalesTestData.Draft();
        var shipToId = Guid.CreateVersion7();

        Assert.Null(order.ShipToId);
        Assert.Null(order.RequestedDeliveryDate);

        Assert.True(order.ChangeShipTo(shipToId).IsSuccess);
        Assert.True(order.ChangeRequestedDeliveryDate(SalesTestData.OrderDate.AddDays(3)).IsSuccess);
        Assert.Equal(shipToId, order.ShipToId);
        Assert.Equal(SalesTestData.OrderDate.AddDays(3), order.RequestedDeliveryDate);

        Assert.True(order.ChangeShipTo(null).IsSuccess);
        Assert.True(order.ChangeRequestedDeliveryDate(null).IsSuccess);
        Assert.Null(order.ShipToId);
        Assert.Null(order.RequestedDeliveryDate);
    }

    [Fact(DisplayName = "希望の納期は、受注日と同じ日からで、受注日より前にはできない")]
    public void Requested_delivery_date_cannot_be_before_the_order_date()
    {
        var order = SalesTestData.Draft();

        Assert.True(order.ChangeRequestedDeliveryDate(SalesTestData.OrderDate).IsSuccess);
        var before = order.ChangeRequestedDeliveryDate(SalesTestData.OrderDate.AddDays(-1));

        Assert.Equal(SalesErrors.RequestedDeliveryDateBeforeOrderDate, before.Error);
        Assert.Equal(SalesTestData.OrderDate, order.RequestedDeliveryDate);
    }

    [Fact(DisplayName = "納品先のない下書きは確定できない")]
    public void Confirm_without_ship_to_fails()
    {
        var order = SalesTestData.DraftWithLine();
        Assert.True(order.ChangeShipTo(null).IsSuccess);

        var result = order.Confirm();

        Assert.Equal(SalesErrors.ShipToRequired, result.Error);
        Assert.Equal(SalesOrderStatus.Draft, order.Status);
    }

    [Fact(DisplayName = "確定した受注は、納品先も希望の納期も変えられない")]
    public void Confirmed_order_ship_to_and_date_cannot_be_changed()
    {
        var order = SalesTestData.Confirmed();

        Assert.Equal(SalesErrors.NotEditable, order.ChangeShipTo(Guid.CreateVersion7()).Error);
        Assert.Equal(SalesErrors.NotEditable, order.ChangeRequestedDeliveryDate(SalesTestData.OrderDate).Error);
        Assert.Equal(SalesTestData.ShipToId, order.ShipToId);
        Assert.Null(order.RequestedDeliveryDate);
    }

    [Fact(DisplayName = "確定した受注は、取り消せる(確定 → 取消)")]
    public void Confirmed_order_can_be_cancelled()
    {
        var order = SalesTestData.Confirmed();

        var result = StockAllocation.Cancel(order, []);

        Assert.True(result.IsSuccess);
        Assert.Equal(SalesOrderStatus.Cancelled, order.Status);
    }

    [Fact(DisplayName = "下書き・出荷済み・取り消した受注は、取り消せない")]
    public void Only_confirmed_orders_can_be_cancelled()
    {
        var draft = SalesTestData.DraftWithLine();
        var shipped = SalesTestData.Shipped();
        var cancelled = SalesTestData.Confirmed();
        Assert.True(StockAllocation.Cancel(cancelled, []).IsSuccess);

        Assert.Equal(SalesErrors.NotCancellable, StockAllocation.Cancel(draft, []).Error);
        Assert.Equal(SalesErrors.NotCancellable, StockAllocation.Cancel(shipped, []).Error);
        Assert.Equal(SalesErrors.NotCancellable, StockAllocation.Cancel(cancelled, []).Error);
        Assert.Equal(SalesOrderStatus.Draft, draft.Status);
        Assert.Equal(SalesOrderStatus.Shipped, shipped.Status);
        Assert.Equal(SalesOrderStatus.Cancelled, cancelled.Status);
    }

    [Fact(DisplayName = "取り消した受注は、確定も書き換えもできない")]
    public void Cancelled_order_cannot_be_confirmed_or_edited()
    {
        var order = SalesTestData.Confirmed();
        Assert.True(StockAllocation.Cancel(order, []).IsSuccess);

        Assert.Equal(SalesErrors.AlreadyConfirmed, order.Confirm().Error);
        Assert.Equal(SalesErrors.NotEditable, order.ReplaceLines([]).Error);
        Assert.Equal(SalesErrors.NotEditable, order.ChangeCustomer(Guid.CreateVersion7()).Error);
        Assert.Equal(SalesOrderStatus.Cancelled, order.Status);
        Assert.Single(order.Lines);
    }

    /// <summary>金額の確かめに渡す明細(商品は、見本のもの)。</summary>
    private static SalesOrderLineInput Line(int quantity, decimal unitPrice) =>
        new(SalesTestData.ProductId, quantity, unitPrice);
}
