using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 引当と受注残(docs/phase-1.md 1-2 の手順3)を、DBの中身で確かめる。
/// 確定で引き当て、足りない分は受注残。在庫を足すと(add-stock の口)、古い受注から順に引き当て直す。取り消しで、引当が戻る。
/// どの場面のあとも、商品ごとに「在庫の引当の合計 = 出荷を待っている受注の、明細の引当の合計」が、DBで成り立つ。
/// 見本の P0012(ミネラルウォーター 2L)は、在庫が4本だけ(1ケース6本に足りない。S07 で使う)。
/// </summary>
public sealed class AllocationTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "確定すると、在庫を引き当てる。在庫の引当と、受注の明細の引当が、DBで一致する")]
    public async Task Confirming_allocates_stock()
    {
        var id = await ConfirmNewAsync("C0001", ("P0001", 24), ("P0008", 6));

        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal([(24, 0, 0), (6, 0, 0)], order.Lines.Select(Quantities));
        Assert.Equal(["P0001:240:24", "P0008:120:6"], await LevelsAsync("P0001", "P0008"));
        Assert.Empty(await AllocationMismatchesAsync());

        // 引き当てた受注は、出荷待ちに出る
        Assert.Equal([order.Number], (await _app.Shipments.ListPendingAsync()).Select(shipment => shipment.SalesOrderNumber));
        Assert.False(Assert.Single(await _app.SalesOrders.ListAsync()).HasBackorder);
    }

    [Fact(DisplayName = "在庫が足りない分は、受注残になる。ある分だけ引き当て、出荷待ちに出る(S07)")]
    public async Task Shortage_becomes_a_backorder()
    {
        var id = await ConfirmNewAsync("C0003", ("P0012", 6), ("P0013", 24));

        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal([(4, 0, 2), (24, 0, 0)], order.Lines.Select(Quantities));
        Assert.Equal(["P0012:4:4"], await LevelsAsync("P0012"));
        Assert.Empty(await AllocationMismatchesAsync());

        var summary = Assert.Single(await _app.SalesOrders.ListAsync());
        Assert.Equal(2, summary.BackorderQuantity);
        Assert.True(summary.HasBackorder);
        Assert.Single(await _app.Shipments.ListPendingAsync());
    }

    [Fact(DisplayName = "1つも引き当てられなかった受注は、全部が受注残になり、出荷待ちには出ない")]
    public async Task Order_without_any_stock_waits_as_a_backorder()
    {
        var first = await ConfirmNewAsync("C0003", ("P0012", 4));
        var second = await ConfirmNewAsync("C0001", ("P0012", 6));

        Assert.Equal([(4, 0, 0)], (await _app.SalesOrders.FindAsync(first))!.Lines.Select(Quantities));
        Assert.Equal([(0, 0, 6)], (await _app.SalesOrders.FindAsync(second))!.Lines.Select(Quantities));
        Assert.Equal(
            [(await _app.SalesOrders.FindAsync(first))!.Number],
            (await _app.Shipments.ListPendingAsync()).Select(shipment => shipment.SalesOrderNumber));
        Assert.Empty(await AllocationMismatchesAsync());
    }

    [Fact(DisplayName = "在庫を足すと(add-stock の口)、受注残を古い受注から順に引き当て直し、出荷待ちを用意する(S07)")]
    public async Task Adding_stock_reallocates_oldest_orders_first()
    {
        // 1/13 の受注は、4本だけ引き当てて、2本が受注残。1/14 の受注は、全部(6本)が受注残
        var older = await ConfirmNewAsync("C0003", ("P0012", 6));
        _app.Clock.Advance(TimeSpan.FromDays(1));
        var newer = await ConfirmNewAsync("C0001", ("P0012", 6));
        var olderPending = Assert.Single(await _app.Shipments.ListPendingAsync());

        // 入荷の代わりに、5本足す。古い受注の2本を先に引き当て、残りの3本を新しい受注に引き当てる
        var added = await _app.Stock.AddStockAsync("P0012", 5);

        Assert.True(added.IsSuccess, added.Error?.Message);
        var olderNumber = (await _app.SalesOrders.FindAsync(older))!.Number;
        var newerNumber = (await _app.SalesOrders.FindAsync(newer))!.Number;
        var pending = await _app.Shipments.ListPendingAsync();
        var newerPending = Assert.Single(pending, shipment => shipment.SalesOrderNumber == newerNumber);
        Assert.Equivalent(
            new[]
            {
                new ReallocatedOrder(olderNumber, 2, olderPending.Number),
                new ReallocatedOrder(newerNumber, 3, newerPending.Number),
            },
            added.Value.Reallocated,
            strict: true);
        Assert.Equal((9, 0), (added.Value.Quantity, added.Value.AvailableQuantity));

        // 古い受注の出荷待ちは、前のまま(新しく作らない)。新しい受注には、出荷待ちができる
        Assert.Equal(2, pending.Count);
        Assert.Equal([(6, 0, 0)], (await _app.SalesOrders.FindAsync(older))!.Lines.Select(Quantities));
        Assert.Equal([(3, 0, 3)], (await _app.SalesOrders.FindAsync(newer))!.Lines.Select(Quantities));
        Assert.Equal(["P0012:9:9"], await LevelsAsync("P0012"));
        Assert.Empty(await AllocationMismatchesAsync());
    }

    [Fact(DisplayName = "古い順は、確定した順ではなく、受注日の順")]
    public async Task Oldest_means_order_date_not_confirmation_order()
    {
        // 1/5 に下書きを作り、確定は 1/6 にする。1/6 の受注のほうを先に確定して、在庫の4本を使う
        var older = await _app.SaveDraftAsync("C0003", ("P0012", 6));
        _app.Clock.Advance(TimeSpan.FromDays(1));
        var newer = await ConfirmNewAsync("C0001", ("P0012", 6));
        await ConfirmAsync(older);

        var added = await _app.Stock.AddStockAsync("P0012", 6);

        // 足した6本は、受注日の古い(1/5)受注の、受注残の6本に引き当てる
        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.Equal(
            [(await _app.SalesOrders.FindAsync(older))!.Number],
            added.Value.Reallocated.Select(order => order.SalesOrderNumber));
        Assert.Equal([(6, 0, 0)], (await _app.SalesOrders.FindAsync(older))!.Lines.Select(Quantities));
        Assert.Equal([(4, 0, 2)], (await _app.SalesOrders.FindAsync(newer))!.Lines.Select(Quantities));
        Assert.Empty(await AllocationMismatchesAsync());
    }

    [Fact(DisplayName = "受注残が無ければ、在庫を足しても、何も引き当てない")]
    public async Task Adding_stock_without_backorders_allocates_nothing()
    {
        await ConfirmNewAsync("C0003", ("P0012", 4));

        var added = await _app.Stock.AddStockAsync("P0012", 6);

        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.Empty(added.Value.Reallocated);
        Assert.Equal((10, 6), (added.Value.Quantity, added.Value.AvailableQuantity));
        Assert.Single(await _app.Shipments.ListPendingAsync());
    }

    [Fact(DisplayName = "取り消すと、引当が戻る。戻った在庫は、受注残のある受注に、古い順に引き当て直す")]
    public async Task Cancelling_returns_the_allocation_to_other_orders()
    {
        var cancelled = await ConfirmNewAsync("C0003", ("P0012", 6));
        var waiting = await ConfirmNewAsync("C0001", ("P0012", 3));
        Assert.Equal([(0, 0, 3)], (await _app.SalesOrders.FindAsync(waiting))!.Lines.Select(Quantities));
        var opened = await _app.SalesOrders.FindAsync(cancelled);

        var result = await _app.SalesOrders.CancelAsync(cancelled, opened!.Version, TestApp.OfficeClerk);

        Assert.True(result.IsSuccess, result.Error?.Message);
        var cancelledOrder = await _app.SalesOrders.FindAsync(cancelled);
        Assert.Equal(SalesOrderStatus.Cancelled, cancelledOrder!.Status);
        Assert.Equal([(0, 0, 0)], cancelledOrder.Lines.Select(Quantities));
        Assert.Equal([(3, 0, 0)], (await _app.SalesOrders.FindAsync(waiting))!.Lines.Select(Quantities));
        Assert.Equal(["P0012:4:3"], await LevelsAsync("P0012"));
        Assert.Empty(await AllocationMismatchesAsync());

        // 取り消した受注の出荷待ちは消え、引き当て直した受注の出荷待ちが出る
        var waitingNumber = (await _app.SalesOrders.FindAsync(waiting))!.Number;
        Assert.Equal([waitingNumber], (await _app.Shipments.ListPendingAsync()).Select(shipment => shipment.SalesOrderNumber));

        // 取り消した受注は、受注残とは言わない(出荷を待っていない)
        var summaries = await _app.SalesOrders.ListAsync();
        Assert.Equal(0, Assert.Single(summaries, summary => summary.Id == cancelled).BackorderQuantity);
    }

    [Fact(DisplayName = "2つの受注を同じ時に確定しても、同じ在庫を二重に引き当てない(あとの方は、ぶつかって何も保存しない)")]
    public async Task Concurrent_allocations_do_not_share_the_same_stock()
    {
        var first = await _app.SaveDraftAsync("C0003", ("P0012", 4));
        var second = await _app.SaveDraftAsync("C0001", ("P0012", 4));
        var factory = _app.Get<IUnitOfWorkFactory>();

        // 2人とも、在庫の4本を読み出し、それぞれ自分の受注に4本引き当てようとする
        await using var firstWork = factory.Begin();
        await using var secondWork = factory.Begin();
        var firstOrder = await ConfirmInAsync(firstWork, first);
        var secondOrder = await ConfirmInAsync(secondWork, second);
        Assert.Equal(4, StockAllocation.AllocateBackorders(
            firstOrder, await firstWork.Stock.ListAllocatableStockAsync([firstOrder.Lines[0].ProductId])));
        Assert.Equal(4, StockAllocation.AllocateBackorders(
            secondOrder, await secondWork.Stock.ListAllocatableStockAsync([secondOrder.Lines[0].ProductId])));

        Assert.True((await firstWork.SaveChangesAsync()).IsSuccess);
        Assert.Equal(ApplicationErrors.Conflict, (await secondWork.SaveChangesAsync()).Error);

        Assert.Equal(["P0012:4:4"], await LevelsAsync("P0012"));
        Assert.Equal(SalesOrderStatus.Draft, (await _app.SalesOrders.FindAsync(second))!.Status);
        Assert.Empty(await AllocationMismatchesAsync());
    }

    [Theory(DisplayName = "DBの決まり:引当は0から在庫の数まで。明細の引当と出荷済みは、合わせて数量まで")]
    [InlineData("UPDATE stock_levels SET allocated_quantity = quantity + 1", StockLevelConfiguration.AllocatedQuantityCheckName)]
    [InlineData("UPDATE stock_levels SET allocated_quantity = -1", StockLevelConfiguration.AllocatedQuantityCheckName)]
    [InlineData("UPDATE sales_order_lines SET allocated_quantity = quantity + 1", SalesOrderConfiguration.LineQuantitiesCheckName)]
    [InlineData("UPDATE sales_order_lines SET shipped_quantity = quantity, allocated_quantity = 1", SalesOrderConfiguration.LineQuantitiesCheckName)]
    [InlineData("UPDATE sales_order_lines SET shipped_quantity = -1", SalesOrderConfiguration.LineQuantitiesCheckName)]
    public async Task Database_keeps_allocation_within_bounds(string sql, string constraint)
    {
        await ConfirmNewAsync("C0003", ("P0012", 6));

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(sql));

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
        Assert.Equal(constraint, exception.ConstraintName);
    }

    [Fact(DisplayName = "前の区切り(1-1)のDBに当てると、出荷済みの受注は全部出荷済みに、確定の受注は古い順に引き当てる")]
    public async Task Migration_allocates_existing_confirmed_orders()
    {
        // 1-1 のDB(引当のマイグレーションの1つ前まで)を作り、そのころの形の行を入れておく。見本データは入れない
        await using var app = new TestApp(environmentName: "Production");
        await using (var db = app.CreateDbContext())
        {
            var migrations = db.Database.GetMigrations().ToList();
            var previous = migrations[migrations.FindIndex(name => name.EndsWith("_AddAllocation", StringComparison.Ordinal)) - 1];
            await db.GetService<IMigrator>().MigrateAsync(previous);
        }

        // 在庫は、棚 A-02 に5本・A-01 に3本。受注は、出荷済み1つ・確定2つ(受注日の新しい方を先に入れる)・下書き1つ
        await app.ExecuteAsync(
            """
            INSERT INTO customers (id, code, name, closing_day) VALUES ('0193d4c0-0000-7000-8000-000000000001', 'C9001', '1-1の店', 31);
            INSERT INTO products (id, code, name, tax_category, unit_price)
                VALUES ('0193d4c0-0000-7000-8000-000000000002', 'P9001', '1-1の品', 'Reduced', 100);
            INSERT INTO warehouses (id, code, name) VALUES ('0193d4c0-0000-7000-8000-000000000003', 'W01', '1-1の倉庫');
            INSERT INTO locations (id, warehouse_id, code) VALUES
                ('0193d4c0-0000-7000-8000-000000000004', '0193d4c0-0000-7000-8000-000000000003', 'A-02'),
                ('0193d4c0-0000-7000-8000-000000000005', '0193d4c0-0000-7000-8000-000000000003', 'A-01');
            INSERT INTO stock_levels (id, product_id, warehouse_id, location_id, quantity, allocated_quantity) VALUES
                ('0193d4c0-0000-7000-8000-000000000006', '0193d4c0-0000-7000-8000-000000000002',
                 '0193d4c0-0000-7000-8000-000000000003', '0193d4c0-0000-7000-8000-000000000004', 5, 0),
                ('0193d4c0-0000-7000-8000-000000000007', '0193d4c0-0000-7000-8000-000000000002',
                 '0193d4c0-0000-7000-8000-000000000003', '0193d4c0-0000-7000-8000-000000000005', 3, 0);
            INSERT INTO sales_orders (id, number, customer_id, order_date, status) VALUES
                ('0193d4c0-0000-7000-8000-000000000011', 'SO-2612-0001', '0193d4c0-0000-7000-8000-000000000001', DATE '2026-12-01', 'Shipped'),
                ('0193d4c0-0000-7000-8000-000000000012', 'SO-2612-0003', '0193d4c0-0000-7000-8000-000000000001', DATE '2026-12-03', 'Confirmed'),
                ('0193d4c0-0000-7000-8000-000000000013', 'SO-2612-0002', '0193d4c0-0000-7000-8000-000000000001', DATE '2026-12-02', 'Confirmed'),
                ('0193d4c0-0000-7000-8000-000000000014', 'SO-2612-0004', '0193d4c0-0000-7000-8000-000000000001', DATE '2026-12-04', 'Draft');
            INSERT INTO sales_order_lines (id, sales_order_id, line_number, product_id, quantity, unit_price) VALUES
                ('0193d4c0-0000-7000-8000-000000000021', '0193d4c0-0000-7000-8000-000000000011', 1, '0193d4c0-0000-7000-8000-000000000002', 4, 100),
                ('0193d4c0-0000-7000-8000-000000000022', '0193d4c0-0000-7000-8000-000000000012', 1, '0193d4c0-0000-7000-8000-000000000002', 5, 100),
                ('0193d4c0-0000-7000-8000-000000000023', '0193d4c0-0000-7000-8000-000000000013', 1, '0193d4c0-0000-7000-8000-000000000002', 4, 100),
                ('0193d4c0-0000-7000-8000-000000000024', '0193d4c0-0000-7000-8000-000000000014', 1, '0193d4c0-0000-7000-8000-000000000002', 2, 100);
            """);

        // 残りのマイグレーションを当てる
        await app.PrepareDatabaseAsync();

        // 12/2 の受注に先に4本(A-01 の3本と、A-02 の1本)。12/3 の受注には、残りの4本で、1本が受注残
        var lines = await app.QueryStringsAsync(
            """
            SELECT o.number || ':' || l.allocated_quantity || ':' || l.shipped_quantity
            FROM sales_order_lines l JOIN sales_orders o ON o.id = l.sales_order_id
            ORDER BY o.number
            """);
        Assert.Equal(["SO-2612-0001:0:4", "SO-2612-0002:4:0", "SO-2612-0003:4:0", "SO-2612-0004:0:0"], lines);
        var levels = await app.QueryStringsAsync(
            """
            SELECT loc.code || ':' || s.quantity || ':' || s.allocated_quantity
            FROM stock_levels s JOIN locations loc ON loc.id = s.location_id
            ORDER BY loc.code
            """);
        Assert.Equal(["A-01:3:3", "A-02:5:5"], levels);
        Assert.Empty(await AllocationMismatchesAsync(app));
    }

    private static (int Allocated, int Shipped, int Backorder) Quantities(SalesOrderDetailLine line) =>
        (line.AllocatedQuantity, line.ShippedQuantity, line.BackorderQuantity);

    /// <summary>新しい受注を作って確定し、その Id を返す。</summary>
    private async Task<Guid> ConfirmNewAsync(string customerCode, params (string ProductCode, int Quantity)[] lines)
    {
        var id = await _app.SaveDraftAsync(customerCode, lines);
        await ConfirmAsync(id);
        return id;
    }

    private async Task ConfirmAsync(Guid id)
    {
        var confirmed = await _app.ConfirmAsync(id);
        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
    }

    /// <summary>作業のまとまりの中で、受注を読み出して確定する(引当は、呼ぶ側がする)。</summary>
    private static async Task<SalesOrder> ConfirmInAsync(IUnitOfWork unitOfWork, Guid id)
    {
        var order = await unitOfWork.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.True(order.Confirm().IsSuccess);
        return order;
    }

    /// <summary>在庫を「商品:在庫:引当」で、商品のコードの順に並べる(棚が複数あれば、合計)。</summary>
    private Task<List<string>> LevelsAsync(params string[] productCodes) => _app.QueryStringsAsync(
        $"""
        SELECT p.code || ':' || sum(s.quantity) || ':' || sum(s.allocated_quantity)
        FROM stock_levels s JOIN products p ON p.id = s.product_id
        WHERE p.code IN ({string.Join(", ", productCodes.Select(code => $"'{code}'"))})
        GROUP BY p.code
        ORDER BY p.code
        """);

    private Task<List<string>> AllocationMismatchesAsync() => AllocationMismatchesAsync(_app);

    /// <summary>
    /// 在庫の引当の合計と、出荷を待っている受注(確定・一部出荷)の明細の引当の合計が合わない商品(あってはならない)。
    /// </summary>
    private static Task<List<string>> AllocationMismatchesAsync(TestApp app) => app.QueryStringsAsync(
        """
        SELECT coalesce(s.product_id, o.product_id)::text
        FROM (SELECT product_id, sum(allocated_quantity) AS allocated FROM stock_levels GROUP BY product_id) s
        FULL JOIN (
            SELECT l.product_id, sum(l.allocated_quantity) AS allocated
            FROM sales_order_lines l JOIN sales_orders so ON so.id = l.sales_order_id
            WHERE so.status IN ('Confirmed', 'PartiallyShipped')
            GROUP BY l.product_id) o ON o.product_id = s.product_id
        WHERE coalesce(s.allocated, 0) <> coalesce(o.allocated, 0)
        """);
}
