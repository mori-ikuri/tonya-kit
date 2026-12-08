using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TonyaKit.Application;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Integration.Tests;

public sealed class ShipmentFlowTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "受注を確定すると、出荷待ちの出荷ができる")]
    public async Task Confirming_an_order_creates_a_pending_shipment()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24), ("P0008", 6));
        Assert.Empty(await _app.Shipments.ListPendingAsync());

        var confirmed = await _app.ConfirmAsync(id);

        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        Assert.Equal(SalesOrderStatus.Confirmed, (await _app.SalesOrders.FindAsync(id))!.Status);

        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal("SH-2601-0001", pending.Number);
        Assert.Equal("SO-2601-0001", pending.SalesOrderNumber);
        Assert.Equal("みなも東町ストア", pending.CustomerName);
        Assert.Equal(["緑茶 500ml", "食器用洗剤 詰替"], pending.Lines.Select(line => line.ProductName));
        Assert.Equal([24, 6], pending.Lines.Select(line => line.Quantity));
    }

    [Fact(DisplayName = "出荷を確定すると、出荷も受注も出荷済みになり、在庫と引当が減って、出荷待ちから消える(S02)")]
    public async Task Confirming_a_shipment_ships_the_order()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        await _app.ConfirmAsync(id);
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());

        // 出荷は、日付が変わってから(日本時間の 1/6)
        _app.Clock.Advance(TimeSpan.FromDays(1));
        var shipped = await _app.ConfirmShipmentAsync(pending.Id);

        Assert.True(shipped.IsSuccess, shipped.Error?.Message);
        Assert.Empty(await _app.Shipments.ListPendingAsync());
        var order = await _app.SalesOrders.FindAsync(id);
        Assert.Equal(SalesOrderStatus.Shipped, order!.Status);
        Assert.Equal([(0, 24, 0)], order.Lines.Select(line => (line.AllocatedQuantity, line.ShippedQuantity, line.BackorderQuantity)));

        await using var db = _app.CreateDbContext();
        var shipment = await db.Shipments.SingleAsync(s => s.Id == pending.Id);
        Assert.Equal(ShipmentStatus.Shipped, shipment.Status);
        Assert.Equal(new DateOnly(2026, 1, 6), shipment.ShippedOn);
        Assert.Equal([24], shipment.Lines.Select(line => line.Quantity));

        // 在庫は240から24減り、引当は0に戻る。受け払いに、出荷の番号つきの「出荷」が1行足される
        Assert.Equal(
            ["216:0"],
            await _app.QueryStringsAsync(
                """
                SELECT s.quantity || ':' || s.allocated_quantity
                FROM stock_levels s JOIN products p ON p.id = s.product_id
                WHERE p.code = 'P0001'
                """));
        var movement = await db.StockMovements.SingleAsync(candidate => candidate.Type == StockMovementType.Shipment);
        Assert.Equal(-24, movement.Quantity);
        Assert.Equal("出荷 SH-2601-0001", movement.Note);
        Assert.Equal(TestApp.StartTime.AddDays(1), movement.OccurredAt);
        Assert.Empty(await _app.StockMismatchesAsync());
        Assert.Empty(await _app.AllocationMismatchesAsync());
    }

    [Fact(DisplayName = "確定した受注は、もう書き換えられず、二度は確定できない")]
    public async Task Confirmed_order_cannot_be_edited_or_confirmed_again()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        await _app.ConfirmAsync(id);

        // 確定したあとの画面(新しい版)から送っても、通らない
        var opened = await _app.OpenAsync(id);
        var edited = await _app.SalesOrders.SaveDraftAsync(opened with
        {
            CustomerId = await _app.CustomerIdAsync("C0002"),
            Lines = [await _app.LineAsync("P0002", 1)],
        });
        var confirmedAgain = await _app.SalesOrders.ConfirmAsync(opened, TestApp.OfficeClerk);

        // 確定は、画面の中身の保存と1つのまとまりなので、二度めの確定も「書き換えられない」で止まる
        Assert.Equal(SalesErrors.NotEditable, edited.Error);
        Assert.Equal(SalesErrors.NotEditable, confirmedAgain.Error);

        // 中身は、確定したときのまま
        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal("みなも東町ストア", order.CustomerName);
        Assert.Equal(["P0001"], order.Lines.Select(line => line.ProductCode));
        Assert.Single(await _app.Shipments.ListPendingAsync());

        // 通らなかった確定で、出荷の番号を使っていないので、次の出荷が2番になる
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var next = await _app.SaveDraftAsync("C0002", ("P0002", 2));
        await _app.ConfirmAsync(next);
        Assert.Equal(
            ["SH-2601-0001", "SH-2601-0002"],
            (await _app.Shipments.ListPendingAsync()).Select(shipment => shipment.Number));
    }

    [Fact(DisplayName = "明細のない受注は確定できず、出荷もできない")]
    public async Task Order_without_lines_cannot_be_confirmed()
    {
        var id = await _app.SaveDraftAsync("C0001");

        var confirmed = await _app.ConfirmAsync(id);

        Assert.Equal(SalesErrors.NoLines, confirmed.Error);
        Assert.Equal(SalesOrderStatus.Draft, (await _app.SalesOrders.FindAsync(id))!.Status);
        Assert.Empty(await _app.Shipments.ListPendingAsync());
    }

    [Fact(DisplayName = "同じ出荷を、二度は確定できない")]
    public async Task Shipment_cannot_be_confirmed_twice()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        await _app.ConfirmAsync(id);
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        await _app.ConfirmShipmentAsync(pending.Id);

        var again = await _app.ConfirmShipmentAsync(pending.Id);
        var missing = await _app.ConfirmShipmentAsync(Guid.CreateVersion7());

        Assert.Equal(SalesErrors.AlreadyShipped, again.Error);
        Assert.Equal(ApplicationErrors.ShipmentNotFound, missing.Error);
    }

    [Fact(DisplayName = "前の区切り(1-1)のDBに当てると、出荷に明細が入る。引き当てられなかった受注の出荷待ちは、取消になる")]
    public async Task Migration_adds_lines_to_existing_shipments()
    {
        // 1-1 のDB(引当のマイグレーションの1つ前まで)を作る。見本データは入れない。在庫は5本
        await using var app = new TestApp(environmentName: "Production");
        await using (var db = app.CreateDbContext())
        {
            var migrations = db.Database.GetMigrations().ToList();
            var previous = migrations[migrations.FindIndex(name => name.EndsWith("_AddAllocation", StringComparison.Ordinal)) - 1];
            await db.GetService<IMigrator>().MigrateAsync(previous);
        }

        // 1-1 では、受注を確定すると、在庫を見ずに出荷待ちができ、出荷は受注の全部を1回で出していた
        await app.ExecuteAsync(
            """
            INSERT INTO customers (id, code, name, closing_day) VALUES ('0193d4c0-0000-7000-8000-000000000001', 'C9001', '1-1の店', 31);
            INSERT INTO products (id, code, name, tax_category, unit_price)
                VALUES ('0193d4c0-0000-7000-8000-000000000002', 'P9001', '1-1の品', 'Reduced', 100);
            INSERT INTO warehouses (id, code, name) VALUES ('0193d4c0-0000-7000-8000-000000000003', 'W01', '1-1の倉庫');
            INSERT INTO locations (id, warehouse_id, code)
                VALUES ('0193d4c0-0000-7000-8000-000000000004', '0193d4c0-0000-7000-8000-000000000003', 'A-01');
            INSERT INTO stock_levels (id, product_id, warehouse_id, location_id, quantity, allocated_quantity)
                VALUES ('0193d4c0-0000-7000-8000-000000000005', '0193d4c0-0000-7000-8000-000000000002',
                        '0193d4c0-0000-7000-8000-000000000003', '0193d4c0-0000-7000-8000-000000000004', 5, 0);
            INSERT INTO sales_orders (id, number, customer_id, order_date, status) VALUES
                ('0193d4c0-0000-7000-8000-000000000011', 'SO-2612-0001', '0193d4c0-0000-7000-8000-000000000001', DATE '2026-12-01', 'Shipped'),
                ('0193d4c0-0000-7000-8000-000000000012', 'SO-2612-0002', '0193d4c0-0000-7000-8000-000000000001', DATE '2026-12-02', 'Confirmed'),
                ('0193d4c0-0000-7000-8000-000000000013', 'SO-2612-0003', '0193d4c0-0000-7000-8000-000000000001', DATE '2026-12-03', 'Confirmed'),
                ('0193d4c0-0000-7000-8000-000000000014', 'SO-2612-0004', '0193d4c0-0000-7000-8000-000000000001', DATE '2026-12-04', 'Confirmed');
            INSERT INTO sales_order_lines (id, sales_order_id, line_number, product_id, quantity, unit_price) VALUES
                ('0193d4c0-0000-7000-8000-000000000021', '0193d4c0-0000-7000-8000-000000000011', 1, '0193d4c0-0000-7000-8000-000000000002', 3, 100),
                ('0193d4c0-0000-7000-8000-000000000022', '0193d4c0-0000-7000-8000-000000000012', 1, '0193d4c0-0000-7000-8000-000000000002', 4, 100),
                ('0193d4c0-0000-7000-8000-000000000023', '0193d4c0-0000-7000-8000-000000000013', 1, '0193d4c0-0000-7000-8000-000000000002', 4, 100),
                ('0193d4c0-0000-7000-8000-000000000024', '0193d4c0-0000-7000-8000-000000000014', 1, '0193d4c0-0000-7000-8000-000000000002', 2, 100);
            INSERT INTO shipments (id, number, sales_order_id, status, shipped_on) VALUES
                ('0193d4c0-0000-7000-8000-000000000031', 'SH-2612-0001', '0193d4c0-0000-7000-8000-000000000011', 'Shipped', DATE '2026-12-01'),
                ('0193d4c0-0000-7000-8000-000000000032', 'SH-2612-0002', '0193d4c0-0000-7000-8000-000000000012', 'Pending', NULL),
                ('0193d4c0-0000-7000-8000-000000000033', 'SH-2612-0003', '0193d4c0-0000-7000-8000-000000000013', 'Pending', NULL),
                ('0193d4c0-0000-7000-8000-000000000034', 'SH-2612-0004', '0193d4c0-0000-7000-8000-000000000014', 'Pending', NULL);
            """);

        // 残りのマイグレーションを当てる
        await app.PrepareDatabaseAsync();

        // 出荷済みは、受注の数量の全部。出荷待ちは、引き当てた分(12/2 の受注に4本、12/3 の受注に残りの1本)。
        // 12/4 の受注は、1本も引き当てられないので、出荷待ちは取消になる(受注は確定のまま、受注残で待つ)
        Assert.Equal(
            ["SH-2612-0001:Shipped:3", "SH-2612-0002:Pending:4", "SH-2612-0003:Pending:1", "SH-2612-0004:Cancelled:"],
            await app.QueryStringsAsync(
                """
                SELECT s.number || ':' || s.status || ':' || coalesce(l.quantity::text, '')
                FROM shipments s LEFT JOIN shipment_lines l ON l.shipment_id = s.id
                ORDER BY s.number
                """));

        // 明細の主キーは、版7のUUID
        Assert.All(
            await app.QueryStringsAsync("SELECT id::text FROM shipment_lines"),
            id => Assert.Equal('7', id[14]));

        // そのまま、アプリで出荷できる(12/3 の受注の1本を出すと、一部出荷になる)
        var pending = await app.Shipments.ListPendingAsync();
        Assert.Equal(["SH-2612-0002", "SH-2612-0003"], pending.Select(shipment => shipment.Number));
        Assert.True((await app.ConfirmShipmentAsync(pending[1].Id)).IsSuccess);
        Assert.Equal(
            ["SO-2612-0003:PartiallyShipped"],
            await app.QueryStringsAsync("SELECT number || ':' || status FROM sales_orders WHERE number = 'SO-2612-0003'"));
        Assert.Empty(await app.AllocationMismatchesAsync());
    }

    [Fact(DisplayName = "出荷待ちは、古い順に並ぶ")]
    public async Task Pending_shipments_are_oldest_first()
    {
        var first = await _app.SaveDraftAsync("C0001", ("P0001", 1));
        await _app.ConfirmAsync(first);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await _app.SaveDraftAsync("C0002", ("P0002", 2));
        await _app.ConfirmAsync(second);

        var pending = await _app.Shipments.ListPendingAsync();

        Assert.Equal(["SH-2601-0001", "SH-2601-0002"], pending.Select(shipment => shipment.Number));
        Assert.Equal(["SO-2601-0001", "SO-2601-0002"], pending.Select(shipment => shipment.SalesOrderNumber));
    }
}
