using Microsoft.EntityFrameworkCore;
using TonyaKit.Application;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 分けて出荷(docs/phase-1.md 1-2 の手順4)と、出荷の確定の更新のぶつかり(05 の形)。
/// 出荷待ちは、引き当てた分から作る。在庫が足りない分は受注残になり、在庫を足すと引き当て直して、次の出荷で出す。
/// 見本の P0012(ミネラルウォーター 2L)は、在庫が4本だけ(S07 で使う)。
/// </summary>
public sealed class SplitShipmentTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "在庫が足りないと、ある分だけ出荷して一部出荷になる。在庫を足すと、残りを出荷して出荷済みになる(S07の出荷)")]
    public async Task Split_shipments_complete_the_order()
    {
        // 6本の注文に、在庫は4本。4本を出荷待ちにし、2本は受注残
        var id = await ConfirmNewAsync("C0003", ("P0012", 6));
        var first = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal([4], first.Lines.Select(line => line.Quantity));

        // 出荷は、見本の在庫を入れた時刻より後(受け払いの並びを、時刻で決めるため)
        _app.Clock.Advance(TimeSpan.FromHours(1));
        Assert.True((await _app.ConfirmShipmentAsync(first.Id)).IsSuccess);

        var partial = await _app.SalesOrders.FindAsync(id);
        Assert.Equal(SalesOrderStatus.PartiallyShipped, partial!.Status);
        Assert.Equal([(0, 4, 2)], partial.Lines.Select(Quantities));
        Assert.Equal(2, Assert.Single(await _app.SalesOrders.ListAsync()).BackorderQuantity);
        Assert.Empty(await _app.Shipments.ListPendingAsync());
        Assert.Equal(["P0012:0:0"], await LevelsAsync("P0012"));

        // 2日後に、入荷の代わりに5本足す。残りの2本を引き当て直し、2回めの出荷待ちができる
        _app.Clock.Advance(TimeSpan.FromDays(2));
        var added = await _app.Stock.AddStockAsync("P0012", 5);
        var second = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal("SH-2601-0002", second.Number);
        Assert.Equal([2], second.Lines.Select(line => line.Quantity));
        Assert.Equivalent(
            new[] { new ReallocatedOrder(partial.Number, 2, second.Number) }, added.Value.Reallocated, strict: true);

        _app.Clock.Advance(TimeSpan.FromHours(1));
        Assert.True((await _app.ConfirmShipmentAsync(second.Id)).IsSuccess);

        var shipped = await _app.SalesOrders.FindAsync(id);
        Assert.Equal(SalesOrderStatus.Shipped, shipped!.Status);
        Assert.Equal([(0, 6, 0)], shipped.Lines.Select(Quantities));
        Assert.False(Assert.Single(await _app.SalesOrders.ListAsync()).HasBackorder);
        Assert.Equal(["P0012:3:0"], await LevelsAsync("P0012"));

        // 出荷は2つ。出荷日は、それぞれ確定した日(日本時間)
        Assert.Equal(
            ["SH-2601-0001:Shipped:2026-01-05:4", "SH-2601-0002:Shipped:2026-01-07:2"],
            await _app.QueryStringsAsync(
                """
                SELECT s.number || ':' || s.status || ':' || s.shipped_on || ':' || l.quantity
                FROM shipments s JOIN shipment_lines l ON l.shipment_id = s.id
                ORDER BY s.number
                """));

        // 在庫の受け払い:初めの在庫(調整)→ 出荷 → 調整(add-stock)→ 出荷。出荷には、出荷の番号を残す
        Assert.Equal(
            ["Adjustment:4:", "Shipment:-4:出荷 SH-2601-0001", "Adjustment:5:", "Shipment:-2:出荷 SH-2601-0002"],
            await _app.QueryStringsAsync(
                """
                SELECT m.type || ':' || m.quantity || ':' || CASE WHEN m.type = 'Shipment' THEN m.note ELSE '' END
                FROM stock_movements m
                JOIN stock_levels s ON s.id = m.stock_level_id
                JOIN products p ON p.id = s.product_id
                WHERE p.code = 'P0012'
                ORDER BY m.occurred_at, m.id
                """));
        Assert.Empty(await _app.StockMismatchesAsync());
        Assert.Empty(await _app.AllocationMismatchesAsync());
    }

    [Fact(DisplayName = "出荷待ちは、受注1件に1つ。引き当て直しで引当が増えたら、同じ出荷待ちに足す")]
    public async Task Reallocation_adds_to_the_same_pending_shipment()
    {
        await ConfirmNewAsync("C0003", ("P0012", 6), ("P0001", 24));
        var before = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal([("P0012", 4), ("P0001", 24)], before.Lines.Select(line => (line.ProductCode, line.Quantity)));

        await _app.Stock.AddStockAsync("P0012", 1);

        var after = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal(before.Number, after.Number);
        Assert.Equal([("P0012", 5), ("P0001", 24)], after.Lines.Select(line => (line.ProductCode, line.Quantity)));
    }

    [Fact(DisplayName = "確かめの画面を開いたあとに、引き当て直しで明細が増えたら、その画面からの確定は「ぶつかった」になり、何も動かない")]
    public async Task Confirming_from_a_stale_screen_after_reallocation_conflicts()
    {
        var id = await ConfirmNewAsync("C0003", ("P0012", 6));
        var shipmentId = Assert.Single(await _app.Shipments.ListPendingAsync()).Id;
        var opened = await _app.Shipments.FindAsync(shipmentId);
        Assert.Equal([4], opened!.Lines.Select(line => line.Quantity));

        // 倉庫の人が画面を見ている間に、在庫が足され、出荷待ちが6本になる
        await _app.Stock.AddStockAsync("P0012", 2);

        var confirmed = await _app.Shipments.ConfirmAsync(shipmentId, opened.Version, TestApp.WarehouseWorker);

        Assert.Equal(ApplicationErrors.Conflict, confirmed.Error);
        Assert.Equal(SalesOrderStatus.Confirmed, (await _app.SalesOrders.FindAsync(id))!.Status);
        Assert.Equal(ShipmentStatus.Pending, (await _app.Shipments.FindAsync(shipmentId))!.Status);
        Assert.Equal(["P0012:6:6"], await LevelsAsync("P0012"));

        // 開き直すと、6本で確定できる
        var reopened = await _app.Shipments.FindAsync(shipmentId);
        Assert.Equal([6], reopened!.Lines.Select(line => line.Quantity));
        Assert.True((await _app.Shipments.ConfirmAsync(shipmentId, reopened.Version, TestApp.WarehouseWorker)).IsSuccess);
        Assert.Equal(SalesOrderStatus.Shipped, (await _app.SalesOrders.FindAsync(id))!.Status);
        Assert.Equal(["P0012:0:0"], await LevelsAsync("P0012"));
    }

    [Fact(DisplayName = "確かめの画面を開いたあとに、受注が取り消されたら、その画面からの確定は「ぶつかった」になる。開き直しても確定できない")]
    public async Task Confirming_after_the_order_was_cancelled_fails()
    {
        var id = await ConfirmNewAsync("C0001", ("P0001", 24));
        var shipmentId = Assert.Single(await _app.Shipments.ListPendingAsync()).Id;
        var opened = await _app.Shipments.FindAsync(shipmentId);
        var order = await _app.SalesOrders.FindAsync(id);
        Assert.True((await _app.SalesOrders.CancelAsync(id, order!.Version, TestApp.OfficeClerk)).IsSuccess);

        var stale = await _app.Shipments.ConfirmAsync(shipmentId, opened!.Version, TestApp.WarehouseWorker);
        var reopened = await _app.Shipments.FindAsync(shipmentId);
        var fresh = await _app.Shipments.ConfirmAsync(shipmentId, reopened!.Version, TestApp.WarehouseWorker);

        Assert.Equal(ApplicationErrors.Conflict, stale.Error);
        Assert.Equal(ShipmentStatus.Cancelled, reopened.Status);
        Assert.Equal(SalesErrors.ShipmentCancelled, fresh.Error);
        Assert.Equal(["P0001:240:0"], await LevelsAsync("P0001"));
        Assert.Empty(await _app.AllocationMismatchesAsync());
    }

    [Fact(DisplayName = "2人が同じ出荷の確かめの画面を開き、1人目が確定したら、2人目の確定は「ぶつかった」になる(在庫は1回分だけ減る)")]
    public async Task Second_confirmation_from_the_same_screen_conflicts()
    {
        await ConfirmNewAsync("C0001", ("P0001", 24));
        var shipmentId = Assert.Single(await _app.Shipments.ListPendingAsync()).Id;
        var first = await _app.Shipments.FindAsync(shipmentId);
        var second = await _app.Shipments.FindAsync(shipmentId);

        var confirmedFirst = await _app.Shipments.ConfirmAsync(shipmentId, first!.Version, TestApp.WarehouseWorker);
        var confirmedSecond = await _app.Shipments.ConfirmAsync(shipmentId, second!.Version, TestApp.WarehouseWorker);

        Assert.True(confirmedFirst.IsSuccess, confirmedFirst.Error?.Message);
        Assert.Equal(ApplicationErrors.Conflict, confirmedSecond.Error);
        Assert.Equal(["P0001:216:0"], await LevelsAsync("P0001"));
        Assert.Equal(
            ["1"],
            await _app.QueryStringsAsync("SELECT count(*)::text FROM stock_movements WHERE type = 'Shipment'"));
    }

    [Fact(DisplayName = "出荷の確定は、監査の記録に、明細つきで残る")]
    public async Task Confirmation_is_recorded_with_lines()
    {
        await ConfirmNewAsync("C0003", ("P0012", 6));
        var shipmentId = Assert.Single(await _app.Shipments.ListPendingAsync()).Id;

        Assert.True((await _app.ConfirmShipmentAsync(shipmentId)).IsSuccess);

        await using var db = _app.CreateDbContext();
        var log = await db.AuditLogs.AsNoTracking()
            .SingleAsync(candidate => candidate.TargetId == shipmentId);
        Assert.Contains("\"Quantity\": 4", log.After);
        Assert.Contains("\"Quantity\": 4", log.Before);
    }

    private static (int Allocated, int Shipped, int Backorder) Quantities(SalesOrderDetailLine line) =>
        (line.AllocatedQuantity, line.ShippedQuantity, line.BackorderQuantity);

    /// <summary>新しい受注を作って確定し、その Id を返す。</summary>
    private async Task<Guid> ConfirmNewAsync(string customerCode, params (string ProductCode, int Quantity)[] lines)
    {
        var id = await _app.SaveDraftAsync(customerCode, lines);
        var confirmed = await _app.ConfirmAsync(id);
        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        return id;
    }

    /// <summary>在庫を「商品:在庫:引当」で返す(棚が複数あれば、合計)。</summary>
    private Task<List<string>> LevelsAsync(string productCode) => _app.QueryStringsAsync(
        $"""
        SELECT p.code || ':' || sum(s.quantity) || ':' || sum(s.allocated_quantity)
        FROM stock_levels s JOIN products p ON p.id = s.product_id
        WHERE p.code = '{productCode}'
        GROUP BY p.code
        """);
}
