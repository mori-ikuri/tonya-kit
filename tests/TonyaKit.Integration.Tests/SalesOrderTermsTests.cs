using TonyaKit.Application;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 受注の足し(docs/phase-1.md 1-2 の手順2):納品先・希望の納期・単価の選び方・ケースの入力。
/// </summary>
public sealed class SalesOrderTermsTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "納品先と希望の納期を保存して、読み出せる。希望の納期は空でもよい")]
    public async Task Ship_to_and_requested_delivery_date_round_trip()
    {
        var customerId = await _app.CustomerIdAsync("C0005");
        var shipTos = await _app.MasterData.ListShipTosAsync(customerId);
        Assert.Equal(["本店", "駅前店"], shipTos.Select(shipTo => shipTo.Name));
        var station = shipTos.Single(shipTo => shipTo.Name == "駅前店");

        var saved = await _app.SalesOrders.SaveDraftAsync(new SalesOrderDraft(
            null, null, customerId, station.Id, new DateOnly(2026, 1, 9), [await _app.LineAsync("P0023", 24)]));
        Assert.True(saved.IsSuccess, saved.Error?.Message);

        var order = await _app.SalesOrders.FindAsync(saved.Value.Id);
        Assert.NotNull(order);
        Assert.Equal(station.Id, order.ShipToId);
        Assert.Equal("駅前店", order.ShipToName);
        Assert.Equal(new DateOnly(2026, 1, 9), order.RequestedDeliveryDate);

        // 希望の納期を消して、保存し直す
        var opened = await _app.OpenAsync(order.Id);
        var cleared = await _app.SalesOrders.SaveDraftAsync(opened with { RequestedDeliveryDate = null });
        Assert.True(cleared.IsSuccess, cleared.Error?.Message);
        Assert.Null((await _app.SalesOrders.FindAsync(order.Id))!.RequestedDeliveryDate);
    }

    [Fact(DisplayName = "単価は、得意先ごとの単価があればそれ、なければ商品の標準の単価が入る")]
    public async Task Unit_price_prefers_the_customer_price()
    {
        // 得意先A(C0001)には、麦茶 2L(P0002)の得意先ごとの単価 150 がある(標準は 158)。緑茶(P0001)には無い
        var id = await _app.SaveDraftAsync("C0001", ("P0002", 6), ("P0001", 24));

        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal([150m, 89.50m], order.Lines.Select(line => line.UnitPrice));

        // 同じ商品でも、得意先ごとの単価の無い得意先(C0003)には、標準の単価が入る
        var other = await _app.SalesOrders.FindAsync(await _app.SaveDraftAsync("C0003", ("P0002", 6)));
        Assert.Equal([158m], other!.Lines.Select(line => line.UnitPrice));

        // 画面に出す、はじめに入れる単価も同じ
        var defaults = await _app.MasterData.GetDefaultUnitPricesAsync(await _app.CustomerIdAsync("C0001"));
        Assert.Equal(150m, defaults[(await _app.ProductAsync("P0002")).Id]);
        Assert.Equal(89.50m, defaults[(await _app.ProductAsync("P0001")).Id]);
    }

    [Fact(DisplayName = "画面で直した単価は、そのまま残る(得意先ごとの単価や標準の単価に戻らない)")]
    public async Task Edited_unit_price_is_kept()
    {
        var customerId = await _app.CustomerIdAsync("C0001");
        var barleyTea = (await _app.ProductAsync("P0002")).Id;

        var saved = await _app.SalesOrders.SaveDraftAsync(await _app.DraftAsync(
            null, null, customerId, [new SalesOrderDraftLine(barleyTea, 6, QuantityUnit.Piece, 145.50m)]));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal([145.50m], (await _app.SalesOrders.FindAsync(saved.Value.Id))!.Lines.Select(line => line.UnitPrice));

        // 開き直して、そのまま確定しても、直した単価のまま
        var confirmed = await _app.ConfirmAsync(saved.Value.Id);
        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        Assert.Equal([145.50m], (await _app.SalesOrders.FindAsync(saved.Value.Id))!.Lines.Select(line => line.UnitPrice));

        // 決まりに合わない単価(小数3桁・負)は、保存しない
        var tooFine = await _app.SalesOrders.SaveDraftAsync(await _app.DraftAsync(
            null, null, customerId, [new SalesOrderDraftLine(barleyTea, 6, QuantityUnit.Piece, 145.555m)]));
        var negative = await _app.SalesOrders.SaveDraftAsync(await _app.DraftAsync(
            null, null, customerId, [new SalesOrderDraftLine(barleyTea, 6, QuantityUnit.Piece, -1m)]));
        Assert.Equal(SalesErrors.InvalidUnitPrice, tooFine.Error);
        Assert.Equal(SalesErrors.InvalidUnitPrice, negative.Error);
    }

    [Fact(DisplayName = "数量は、ケースで入れると、入数を掛けたバラの数で持つ")]
    public async Task Case_quantity_is_stored_as_pieces()
    {
        var customerId = await _app.CustomerIdAsync("C0001");
        var barleyTea = await _app.ProductAsync("P0002");
        var greenTea = await _app.ProductAsync("P0001");
        Assert.Equal(6, barleyTea.UnitsPerCase);

        var saved = await _app.SalesOrders.SaveDraftAsync(await _app.DraftAsync(
            null,
            null,
            customerId,
            [
                new SalesOrderDraftLine(barleyTea.Id, 2, QuantityUnit.Case),
                new SalesOrderDraftLine(greenTea.Id, 5, QuantityUnit.Piece),
            ]));
        Assert.True(saved.IsSuccess, saved.Error?.Message);

        var order = await _app.SalesOrders.FindAsync(saved.Value.Id);
        Assert.NotNull(order);
        Assert.Equal([12, 5], order.Lines.Select(line => line.Quantity));
        Assert.Equal([6, 24], order.Lines.Select(line => line.UnitsPerCase));
    }

    [Fact(DisplayName = "ほかの得意先の納品先や、無い納品先は選べない。確定には納品先が要る。どれも番号を進めない")]
    public async Task Ship_to_must_belong_to_the_customer_and_is_required_to_confirm()
    {
        var customerA = await _app.CustomerIdAsync("C0001");
        var shipToOfB = await _app.ShipToIdAsync(await _app.CustomerIdAsync("C0002"));
        var lines = new[] { await _app.LineAsync("P0001", 24) };

        var otherCustomers = await _app.SalesOrders.SaveDraftAsync(new SalesOrderDraft(null, null, customerA, shipToOfB, null, lines));
        var missing = await _app.SalesOrders.SaveDraftAsync(
            new SalesOrderDraft(null, null, customerA, Guid.CreateVersion7(), null, lines));
        var confirmWithout = await _app.SalesOrders.ConfirmAsync(
            new SalesOrderDraft(null, null, customerA, null, null, lines), TestApp.OfficeClerk);

        Assert.Equal(SalesErrors.ShipToNotOfCustomer, otherCustomers.Error);
        Assert.Equal(ApplicationErrors.ShipToNotFound, missing.Error);
        Assert.Equal(SalesErrors.ShipToRequired, confirmWithout.Error);
        Assert.Empty(await _app.SalesOrders.ListAsync());

        // 納品先の無い下書きは、保存できる。確定しようとすると、下書きのまま止まる
        var draft = await _app.SalesOrders.SaveDraftAsync(new SalesOrderDraft(null, null, customerA, null, null, lines));
        Assert.True(draft.IsSuccess, draft.Error?.Message);
        var confirmed = await _app.ConfirmAsync(draft.Value.Id);
        Assert.Equal(SalesErrors.ShipToRequired, confirmed.Error);
        var order = await _app.SalesOrders.FindAsync(draft.Value.Id);
        Assert.Equal(SalesOrderStatus.Draft, order!.Status);
        Assert.Equal("SO-2601-0001", order.Number);
    }

    [Fact(DisplayName = "希望の納期が受注日より前なら、保存しない(番号も進めない)")]
    public async Task Requested_delivery_date_before_the_order_date_is_rejected()
    {
        // テストの時計では、今日(受注日)は 2026/01/05(日本時間)
        var customerId = await _app.CustomerIdAsync("C0001");
        var shipToId = await _app.ShipToIdAsync(customerId);
        var lines = new[] { await _app.LineAsync("P0001", 24) };

        var yesterday = await _app.SalesOrders.SaveDraftAsync(
            new SalesOrderDraft(null, null, customerId, shipToId, new DateOnly(2026, 1, 4), lines));
        Assert.Equal(SalesErrors.RequestedDeliveryDateBeforeOrderDate, yesterday.Error);
        Assert.Empty(await _app.SalesOrders.ListAsync());

        var today = await _app.SalesOrders.SaveDraftAsync(
            new SalesOrderDraft(null, null, customerId, shipToId, new DateOnly(2026, 1, 5), lines));
        Assert.True(today.IsSuccess, today.Error?.Message);
        Assert.Equal("SO-2601-0001", (await _app.SalesOrders.FindAsync(today.Value.Id))!.Number);
    }
}
