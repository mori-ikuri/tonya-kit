using TonyaKit.Application;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 操作が同じ時に重なったとき(ある操作が、いくつもの表を読んでいる途中に、ほかの人が先に保存した)は、
/// エラーではなく「ぶつかった」を返し、後の操作は何も変えない。
/// 重なった時は、テストのしかけ(<see cref="InterruptingUnitOfWorkFactory"/>)で、
/// 引当に使う在庫を読む直前に、ほかの操作を割り込ませて作る。
/// </summary>
public sealed class OverlappingOperationTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "出荷の確定が、出荷と受注を読んだあと・在庫を読む前に、ほかの人が受注を取り消すと、確定は「ぶつかった」になり、取り消しのあとから何も変わらない")]
    public async Task Confirming_a_shipment_conflicts_when_the_order_is_cancelled_midway()
    {
        var orderId = await ConfirmNewAsync("C0001", ("P0001", 24));
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());

        // 倉庫は、出荷の確かめの画面を開いている。事務は、受注の画面を開いている
        var shipmentScreen = await _app.Shipments.FindAsync(pending.Id);
        var orderScreen = await _app.SalesOrders.FindAsync(orderId);
        Assert.NotNull(shipmentScreen);
        Assert.NotNull(orderScreen);

        // 倉庫が「確定する」を押し、出荷と受注を読んだところで、事務が受注を取り消す
        List<string>? afterCancel = null;
        _app.Interruptions.BeforeNextAllocatableStockRead(async () =>
        {
            var cancelled = await _app.SalesOrders.CancelAsync(orderId, orderScreen.Version, TestApp.OfficeClerk);
            Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
            afterCancel = await _app.RecordsAsync();
        });

        var confirmed = await _app.Shipments.ConfirmAsync(pending.Id, shipmentScreen.Version, TestApp.WarehouseWorker);

        Assert.Equal(ApplicationErrors.Conflict, confirmed.Error);

        // 在庫・引当・受注・出荷・売上・監査の記録は、取り消しのあとのまま(出荷の確定は、何も残していない)
        Assert.NotNull(afterCancel);
        Assert.Equal(afterCancel, await _app.RecordsAsync());
        Assert.Equal(SalesOrderStatus.Cancelled, (await _app.SalesOrders.FindAsync(orderId))!.Status);
        Assert.Equal(ShipmentStatus.Cancelled, (await _app.Shipments.FindAsync(pending.Id))!.Status);
        Assert.Equal(["P0001:240:0"], await LevelsAsync("P0001"));
        Assert.Empty(await _app.Sales.ListAsync());
        Assert.Equal(["SalesOrder:Cancel", "SalesOrder:Confirm"], await AuditActionsAsync());
        Assert.Empty(await _app.AllocationMismatchesAsync());
        Assert.Empty(await _app.StockMismatchesAsync());
    }

    [Fact(DisplayName = "受注の取り消しが、受注を読んだあと・在庫を読む前に、倉庫が出荷を確定すると、取り消しは「ぶつかった」になり、出荷の確定のあとから何も変わらない")]
    public async Task Cancelling_an_order_conflicts_when_its_shipment_is_confirmed_midway()
    {
        var orderId = await ConfirmNewAsync("C0001", ("P0001", 24));
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());

        // 事務は、受注の画面を開いている
        var orderScreen = await _app.SalesOrders.FindAsync(orderId);
        Assert.NotNull(orderScreen);

        // 事務が「取り消す」を押し、受注を読んだところで、倉庫が出荷を確定する
        List<string>? afterShipment = null;
        _app.Interruptions.BeforeNextAllocatableStockRead(async () =>
        {
            var shipped = await _app.ConfirmShipmentAsync(pending.Id);
            Assert.True(shipped.IsSuccess, shipped.Error?.Message);
            afterShipment = await _app.RecordsAsync();
        });

        var cancelled = await _app.SalesOrders.CancelAsync(orderId, orderScreen.Version, TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, cancelled.Error);

        // 在庫・引当・受注・出荷・売上・監査の記録は、出荷の確定のあとのまま(取り消しは、何も残していない)
        Assert.NotNull(afterShipment);
        Assert.Equal(afterShipment, await _app.RecordsAsync());
        Assert.Equal(SalesOrderStatus.Shipped, (await _app.SalesOrders.FindAsync(orderId))!.Status);
        Assert.Equal(ShipmentStatus.Shipped, (await _app.Shipments.FindAsync(pending.Id))!.Status);
        Assert.Equal(["P0001:216:0"], await LevelsAsync("P0001"));
        Assert.Single(await _app.Sales.ListAsync());
        Assert.Equal(["Sale:Create", "SalesOrder:Confirm", "Shipment:Confirm"], await AuditActionsAsync());
        Assert.Empty(await _app.AllocationMismatchesAsync());
        Assert.Empty(await _app.StockMismatchesAsync());
    }

    [Fact(DisplayName = "在庫を足す口が、在庫を読んだあと・引き当て直しの在庫を読む前に、倉庫が出荷を確定すると、「ぶつかった」になり、何も変わらない。足し直せば通る")]
    public async Task Adding_stock_conflicts_when_a_shipment_is_confirmed_midway()
    {
        // 6本の注文に、在庫は4本。4本を出荷待ちにし、2本は受注残
        var orderId = await ConfirmNewAsync("C0003", ("P0012", 6));
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());

        // 在庫を足す口が、足す先の在庫を読んだところで、倉庫が4本を出荷する
        List<string>? afterShipment = null;
        _app.Interruptions.BeforeNextAllocatableStockRead(async () =>
        {
            var shipped = await _app.ConfirmShipmentAsync(pending.Id);
            Assert.True(shipped.IsSuccess, shipped.Error?.Message);
            afterShipment = await _app.RecordsAsync();
        });

        var added = await _app.Stock.AddStockAsync("P0012", 5);

        Assert.Equal(ApplicationErrors.Conflict, added.Error);

        // 在庫・引当・受注・出荷・売上・監査の記録は、出荷の確定のあとのまま(在庫は足されず、引き当て直しも無い)
        Assert.NotNull(afterShipment);
        Assert.Equal(afterShipment, await _app.RecordsAsync());
        Assert.Equal(["P0012:0:0"], await LevelsAsync("P0012"));
        Assert.Empty(await _app.Shipments.ListPendingAsync());
        Assert.Empty(await _app.AllocationMismatchesAsync());
        Assert.Empty(await _app.StockMismatchesAsync());

        // 足し直すと通り、受注残の2本を引き当て直して、出荷待ちを作る
        var addedAgain = await _app.Stock.AddStockAsync("P0012", 5);
        Assert.True(addedAgain.IsSuccess, addedAgain.Error?.Message);
        Assert.Equal(["P0012:5:2"], await LevelsAsync("P0012"));
        var second = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal([2], second.Lines.Select(line => line.Quantity));
        var order = await _app.SalesOrders.FindAsync(orderId);
        Assert.Equal(SalesOrderStatus.PartiallyShipped, order!.Status);
        Assert.Equal([(2, 4, 0)], order.Lines.Select(line => (line.AllocatedQuantity, line.ShippedQuantity, line.BackorderQuantity)));
        Assert.Empty(await _app.AllocationMismatchesAsync());
        Assert.Empty(await _app.StockMismatchesAsync());
    }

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

    /// <summary>監査の記録を「対象の種類:操作」で返す(同じ時刻の記録もあるので、文字の順に並べる)。</summary>
    private Task<List<string>> AuditActionsAsync() => _app.QueryStringsAsync(
        "SELECT target_type || ':' || action FROM audit_logs ORDER BY 1");
}
