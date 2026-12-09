using System.Text.Json;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 赤黒(docs/phase-1.md 1-3)。確定した売上を、取り消しの伝票(赤)と正しい伝票(黒)で直す。
/// 元・赤・黒がつながり、監査の記録に残る。テストの時計の初めは、日本時間の 2026/01/05。
/// </summary>
public sealed class SaleReversalTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "赤黒で直すと、赤と黒(SA)が元の売上の日で立ち、元・赤・黒がつながり、監査の記録に元の前と赤黒の後が残る")]
    public async Task Reversal_records_red_and_black_sales()
    {
        // 1/5 の売上の、洗剤(P0008)の単価を、1/18 に 178円から 168円へ直す
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24), ("P0008", 6));
        var stockBefore = await StockAsync();
        _app.Clock.Advance(TimeSpan.FromDays(13));

        var reversed = await _app.ReverseAsync(saleId, ("P0008", 168m));

        Assert.True(reversed.IsSuccess, reversed.Error?.Message);
        Assert.Equal(("SA-2601-0002", "SA-2601-0003"), (reversed.Value.ReversalNumber, reversed.Value.CorrectionNumber));

        // 元の売上からは、赤と黒が見える。もう返品も赤黒もできない(直すときは黒から)
        var original = await _app.Sales.FindAsync(saleId);
        Assert.NotNull(original);
        Assert.Equal(
            [("SA-2601-0002", SaleKind.Reversal, -3216m), ("SA-2601-0003", SaleKind.Correction, 3156m)],
            original.RelatedSales.Select(sale => (sale.Number, sale.Kind, sale.TotalAmount)));
        Assert.True(original.IsReversed);
        Assert.False(original.CanReturn);
        Assert.False(original.CanReverse);

        // 赤と黒の日付は、元の売上の日(1/5)。どちらも元の売上を指す
        var red = await _app.Sales.FindAsync(reversed.Value.ReversalId);
        var black = await _app.Sales.FindAsync(reversed.Value.CorrectionId);
        Assert.NotNull(red);
        Assert.NotNull(black);
        Assert.Equal((SaleKind.Reversal, new DateOnly(2026, 1, 5), "SA-2601-0001"), (red.Kind, red.SalesDate, red.Original?.Number));
        Assert.Equal((SaleKind.Correction, new DateOnly(2026, 1, 5), "SA-2601-0001"), (black.Kind, black.SalesDate, black.Original?.Number));
        Assert.Equal(
            [("P0001", -24, 89.50m, -2148m), ("P0008", -6, 178m, -1068m)],
            red.Lines.Select(line => (line.ProductCode, line.Quantity, line.UnitPrice, line.Amount)));
        Assert.Equal(
            [("P0001", 24, 89.50m, 2148m), ("P0008", 6, 168m, 1008m)],
            black.Lines.Select(line => (line.ProductCode, line.Quantity, line.UnitPrice, line.Amount)));
        Assert.False(red.CanReturn || red.CanReverse);
        Assert.True(black.CanReturn && black.CanReverse);

        // 在庫は動かない
        Assert.Equal(stockBefore, await StockAsync());

        // 監査の記録:元の売上を対象に、操作「赤黒」。前は元の売上、後は赤と黒
        var log = Assert.Single(await _app.QueryStringsAsync(
            "SELECT target_type || '|' || target_number || '|' || before::text || '|' || after::text FROM audit_logs WHERE action = 'Reverse'"));
        var parts = log.Split('|');
        Assert.Equal(["Sale", "SA-2601-0001"], parts[..2]);
        using var before = JsonDocument.Parse(parts[2]);
        using var after = JsonDocument.Parse(parts[3]);
        Assert.Equal("Shipment", before.RootElement.GetProperty("Kind").GetString());
        Assert.Equal("SA-2601-0002", after.RootElement.GetProperty("Reversal").GetProperty("Number").GetString());
        Assert.Equal("SA-2601-0003", after.RootElement.GetProperty("Correction").GetProperty("Number").GetString());
    }

    [Fact(DisplayName = "黒は、もう一度赤黒で直せ、返品もできる")]
    public async Task Correction_can_be_corrected_and_returned()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0008", 6));
        var first = await _app.ReverseAsync(saleId, ("P0008", 168m));
        Assert.True(first.IsSuccess, first.Error?.Message);

        var second = await _app.ReverseAsync(first.Value.CorrectionId, ("P0008", 160m));
        var returned = await _app.ReturnAsync(second.Value.CorrectionId, ("P0008", 1));

        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.True(returned.IsSuccess, returned.Error?.Message);
        Assert.Equal(
            [("P0008", -1, 160m, -160m)],
            (await _app.Sales.FindAsync(returned.Value.SaleId))!.Lines.Select(line => (line.ProductCode, line.Quantity, line.UnitPrice, line.Amount)));
    }

    [Fact(DisplayName = "赤と黒は同じ時刻に立てても、主キーの順(一覧と元の売上の画面の並び)が、立てた順(赤 → 黒)になる")]
    public async Task Red_and_black_keep_the_order_they_were_recorded_in()
    {
        // 赤黒を8回続ける(黒を、次の赤黒で直す)。赤と黒の主キーの順がでたらめなら、8組がそろう見込みは 1/256
        var target = await _app.ShipNewAsync("C0001", ("P0008", 6));
        for (var round = 0; round < 8; round++)
        {
            _app.Clock.Advance(TimeSpan.FromMinutes(1));
            var reversed = await _app.ReverseAsync(target, ("P0008", 170m - round));
            Assert.True(reversed.IsSuccess, reversed.Error?.Message);
            target = reversed.Value.CorrectionId;
        }

        // 番号は立てた順に採るので、主キーの順と番号の順が同じになる
        var byKey = await _app.QueryStringsAsync("SELECT number FROM sales ORDER BY id");
        Assert.Equal(17, byKey.Count);
        Assert.Equal(byKey.Order(StringComparer.Ordinal), byKey);
    }

    [Fact(DisplayName = "返品のある売上は、赤黒で直せない。単価が変わっていなければ直さない。どちらも番号は進まない")]
    public async Task Invalid_reversals_change_nothing()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0008", 6));
        var unchanged = await _app.ReverseAsync(saleId, ("P0008", 178m));
        Assert.True((await _app.ReturnAsync(saleId, ("P0008", 1))).IsSuccess);
        var before = await _app.RecordsAsync();

        var afterReturn = await _app.ReverseAsync(saleId, ("P0008", 168m));

        Assert.Equal(SalesErrors.NothingToCorrect, unchanged.Error);
        Assert.Equal(SalesErrors.CorrectionAfterReturn, afterReturn.Error);
        Assert.Equal(before, await _app.RecordsAsync());
        Assert.Equal(["SA-2601-0001", "SA-2601-0002"], (await _app.Sales.ListAsync()).Select(sale => sale.Number).Order());
    }

    [Fact(DisplayName = "画面を開いたあとに、ほかの人が同じ売上を赤黒で直していたら、「ぶつかった」になり、何も変わらない")]
    public async Task Reversing_with_a_stale_screen_conflicts()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0008", 6));
        var screen = await _app.Sales.FindAsync(saleId);
        Assert.True((await _app.ReverseAsync(saleId, ("P0008", 168m))).IsSuccess);
        var before = await _app.RecordsAsync();

        var stale = await _app.Sales.ReverseAsync(
            new(saleId, screen!.SalesOrderVersion, [new(screen.Lines[0].Id, 160m)]), TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, stale.Error);
        Assert.Equal(before, await _app.RecordsAsync());
    }

    [Fact(DisplayName = "返品の途中で、ほかの人が同じ売上を赤黒で直すと、返品は「ぶつかった」になり、赤黒のあとから何も変わらない")]
    public async Task Return_conflicts_with_a_simultaneous_reversal()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0008", 6));
        var screen = await _app.Sales.FindAsync(saleId);

        // 返品を押し、売上と在庫を読んだところで、ほかの人が同じ売上を赤黒で直す
        List<string>? afterReversal = null;
        _app.Interruptions.BeforeNextAllocatableStockRead(async () =>
        {
            var reversed = await _app.Sales.ReverseAsync(
                new(saleId, screen!.SalesOrderVersion, [new(screen.Lines[0].Id, 168m)]), TestApp.OfficeClerk);
            Assert.True(reversed.IsSuccess, reversed.Error?.Message);
            afterReversal = await _app.RecordsAsync();
        });

        var returned = await _app.Sales.ReturnAsync(
            new(saleId, screen!.SalesOrderVersion, [new(screen.Lines[0].Id, 1)]), TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, returned.Error);
        Assert.NotNull(afterReversal);
        Assert.Equal(afterReversal, await _app.RecordsAsync());
    }

    [Fact(DisplayName = "DBに直接つないでも、同じ売上の赤を2つ足せない(1つの売上は、1回だけ赤黒で直せる)")]
    public async Task A_sale_cannot_have_two_reversals_in_the_database()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0008", 6));
        Assert.True((await _app.ReverseAsync(saleId, ("P0008", 168m))).IsSuccess);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(
            """
            INSERT INTO sales (id, number, kind, shipment_id, original_sale_id, sales_order_id, customer_id, sales_date)
            SELECT gen_random_uuid(), 'SA-2601-9999', 'Reversal', NULL, original_sale_id, sales_order_id, customer_id, sales_date
            FROM sales WHERE kind = 'Reversal'
            """));

        Assert.Equal(SaleConfiguration.ReversalIndexName, exception.ConstraintName);
    }

    /// <summary>在庫の数と引当の数(商品と棚ごと)。</summary>
    private Task<List<string>> StockAsync() => _app.QueryStringsAsync(
        "SELECT product_id || ':' || location_id || ':' || quantity || ':' || allocated_quantity FROM stock_levels ORDER BY 1");
}
