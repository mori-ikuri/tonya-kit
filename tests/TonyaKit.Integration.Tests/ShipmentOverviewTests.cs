using TonyaKit.Application.Sales;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 事務の「出荷の状況」に出すもの(docs/phase-1.md 1-2 の手順6):出荷待ち・一部出荷・受注残。
/// 出荷待ちは出荷の一覧、一部出荷と受注残は、出荷を待っている受注(確定・一部出荷)の一覧から出す。
/// 見本の P0012(ミネラルウォーター 2L)は、在庫が4本だけ。
/// </summary>
public sealed class ShipmentOverviewTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "出荷を待っている受注(確定・一部出荷)だけを、古い順に、明細ごとの引当・出荷済み・受注残つきで返す")]
    public async Task Open_orders_are_listed_oldest_first_with_quantities()
    {
        // 1件め:6本の注文に在庫4本。4本を出荷して、一部出荷(受注残2本)
        var partial = await ConfirmNewAsync("C0003", ("P0012", 6));
        var first = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.True((await _app.ConfirmShipmentAsync(first.Id)).IsSuccess);

        // 2件め:P0012 は在庫が0なので受注残。P0001 は引き当てて、出荷待ち
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var confirmed = await ConfirmNewAsync("C0001", ("P0012", 3), ("P0001", 24));

        // 出荷を待っていない受注は、出さない(下書き・出荷済み・取消)
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        await _app.SaveDraftAsync("C0002", ("P0002", 12));
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var shipped = await ConfirmNewAsync("C0001", ("P0008", 6));
        var shipmentOfShipped = (await _app.Shipments.ListPendingAsync()).Single(s => s.SalesOrderNumber == "SO-2601-0004");
        Assert.True((await _app.ConfirmShipmentAsync(shipmentOfShipped.Id)).IsSuccess);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var cancelled = await ConfirmNewAsync("C0001", ("P0003", 2));
        var opened = await _app.SalesOrders.FindAsync(cancelled);
        Assert.True((await _app.SalesOrders.CancelAsync(cancelled, opened!.Version, TestApp.OfficeClerk)).IsSuccess);

        var open = await _app.SalesOrders.ListOpenAsync();

        Assert.Equal([partial, confirmed], open.Select(order => order.Id));
        Assert.Equal(
            [
                ("SO-2601-0001", "みなも西口商店", SalesOrderStatus.PartiallyShipped),
                ("SO-2601-0002", "みなも東町ストア", SalesOrderStatus.Confirmed),
            ],
            open.Select(order => (order.Number, order.CustomerName, order.Status)));
        Assert.Equivalent(
            new[] { new OpenSalesOrderLine("P0012", "ミネラルウォーター 2L", 6, 0, 4, 2) }, open[0].Lines, strict: true);
        Assert.Equivalent(
            new[]
            {
                new OpenSalesOrderLine("P0012", "ミネラルウォーター 2L", 3, 0, 0, 3),
                new OpenSalesOrderLine("P0001", "緑茶 500ml", 24, 24, 0, 0),
            },
            open[1].Lines,
            strict: true);
        Assert.DoesNotContain(shipped, open.Select(order => order.Id));
    }

    [Fact(DisplayName = "出荷を待っている受注が無いときは、空の一覧を返す")]
    public async Task No_open_orders_gives_an_empty_list()
    {
        await _app.SaveDraftAsync("C0001", ("P0001", 24));

        Assert.Empty(await _app.SalesOrders.ListOpenAsync());
    }

    /// <summary>新しい受注を作って確定し、その Id を返す。</summary>
    private async Task<Guid> ConfirmNewAsync(string customerCode, params (string ProductCode, int Quantity)[] lines)
    {
        var id = await _app.SaveDraftAsync(customerCode, lines);
        var confirmed = await _app.ConfirmAsync(id);
        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        return id;
    }
}
