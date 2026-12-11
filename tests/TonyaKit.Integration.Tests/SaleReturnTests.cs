using System.Text.Json;
using TonyaKit.Application;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 返品(docs/phase-1.md 1-3)。元の売上を指すマイナスの売上を立て、在庫を戻し(受け払い:返品)、
/// 戻した在庫で受注残を引き当て直す。テストの時計の初めは、日本時間の 2026/01/05。
/// </summary>
public sealed class SaleReturnTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "返品すると、元の売上を指すマイナスの売上(SA)が今日の日付で立ち、在庫が戻り、監査の記録に残る")]
    public async Task Return_records_a_negative_sale_and_restocks()
    {
        // 洗剤(P0008)は、B-02 に 120個ある。24個を売ってから、10日後に6個を返す
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24), ("P0008", 24));
        _app.Clock.Advance(TimeSpan.FromDays(10));

        var returned = await _app.ReturnAsync(saleId, ("P0008", 6));

        Assert.True(returned.IsSuccess, returned.Error?.Message);
        Assert.Equal("SA-2601-0002", returned.Value.Number);
        var sale = await _app.Sales.FindAsync(returned.Value.SaleId);
        Assert.NotNull(sale);
        Assert.Equal((SaleKind.Return, new DateOnly(2026, 1, 15)), (sale.Kind, sale.SalesDate));
        Assert.Equal(("SA-2601-0001", SaleKind.Shipment), (sale.Original?.Number, sale.Original?.Kind));
        Assert.Equal(("SO-2601-0001", null), (sale.SalesOrderNumber, sale.ShipmentNumber));
        Assert.Equal(
            [("P0008", -6, 178m, -1068m)],
            sale.Lines.Select(line => (line.ProductCode, line.Quantity, line.UnitPrice, line.Amount)));

        // 在庫が6個戻る(受け払い:返品。メモに返品の番号)
        Assert.Equal(["P0008:B-02:102:0"], await LevelsAsync("P0008"));
        Assert.Equal(
            ["Return:6:返品 SA-2601-0002"],
            await _app.QueryStringsAsync(
                """
                SELECT m.type || ':' || m.quantity || ':' || m.note
                FROM stock_movements m JOIN stock_levels s ON s.id = m.stock_level_id JOIN products p ON p.id = s.product_id
                WHERE p.code = 'P0008' AND m.type = 'Return'
                """));
        Assert.Empty(await _app.StockMismatchesAsync());

        // 監査の記録:返品の売上の番号と、後(返品の中身)。前は無い
        var log = Assert.Single(await _app.QueryStringsAsync(
            "SELECT target_type || '|' || action || '|' || target_number || '|' || after::text || '|' || coalesce(before::text, '') FROM audit_logs WHERE action = 'Return'"));
        var parts = log.Split('|');
        Assert.Equal(["Sale", "Return", "SA-2601-0002"], parts[..3]);
        Assert.Equal(string.Empty, parts[4]);
        using var after = JsonDocument.Parse(parts[3]);
        Assert.Equal("Return", after.RootElement.GetProperty("Kind").GetString());
        Assert.Equal(saleId, after.RootElement.GetProperty("OriginalSaleId").GetGuid());
    }

    [Fact(DisplayName = "元の売上の詳細に、返品済みの数・まだ返せる数と、この売上を指す返品が出る")]
    public async Task Original_sale_shows_returned_quantities()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24), ("P0008", 24));

        Assert.True((await _app.ReturnAsync(saleId, ("P0008", 6))).IsSuccess);

        // (立てた順は、主キー(時刻順のUUID)の順。テストの時計は止まっているので、少し進めてから2つめを立てる)
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await _app.ReturnAsync(saleId, ("P0008", 4), ("P0001", 1))).IsSuccess);

        var sale = await _app.Sales.FindAsync(saleId);
        Assert.NotNull(sale);
        Assert.Equal(
            [("P0001", 24, 1, 23), ("P0008", 24, 10, 14)],
            sale.Lines.Select(line => (line.ProductCode, line.Quantity, line.ReturnedQuantity, line.ReturnableQuantity)));
        Assert.Equal(
            [("SA-2601-0002", SaleKind.Return, -1068m), ("SA-2601-0003", SaleKind.Return, -801m)],
            sale.RelatedSales.Select(related => (related.Number, related.Kind, related.TotalAmount)));
        Assert.True(sale.HasReturns);
        Assert.True(sale.CanReturn);
        Assert.False(sale.CanReverse);
    }

    [Fact(DisplayName = "返す数は、ケースでも入れられる(入数を掛けたバラの数になる)")]
    public async Task Return_quantity_can_be_entered_in_cases()
    {
        // 洗剤(P0008)の入数は24
        var saleId = await _app.ShipNewAsync("C0001", ("P0008", 48));
        var sale = await _app.Sales.FindAsync(saleId);

        var returned = await _app.Sales.ReturnAsync(
            new SaleReturnRequest(saleId, sale!.SalesOrderVersion, [new SaleReturnRequestLine(sale.Lines[0].Id, 1, QuantityUnit.Case)]),
            TestApp.OfficeClerk);

        Assert.True(returned.IsSuccess, returned.Error?.Message);
        Assert.Equal([-24], (await _app.Sales.FindAsync(returned.Value.SaleId))!.Lines.Select(line => line.Quantity));
    }

    [Fact(DisplayName = "戻った在庫で、その商品の受注残を、古い受注から引き当て直す")]
    public async Task Returned_stock_is_reallocated_to_backorders()
    {
        // 水(P0012)は4個だけ。得意先Aが4個を買ったあと、得意先Cの6個は受注残になる
        var saleId = await _app.ShipNewAsync("C0001", ("P0012", 4));
        var backorderId = await _app.SaveDraftAsync("C0003", ("P0012", 6));
        Assert.True((await _app.ConfirmAsync(backorderId)).IsSuccess);

        var returned = await _app.ReturnAsync(saleId, ("P0012", 3));

        Assert.True(returned.IsSuccess, returned.Error?.Message);
        var reallocated = Assert.Single(returned.Value.Reallocated);
        Assert.Equal(("SO-2601-0002", 3), (reallocated.SalesOrderNumber, reallocated.Quantity));
        Assert.Equal(["P0012:A-01:3:3"], await LevelsAsync("P0012"));
        Assert.Empty(await _app.AllocationMismatchesAsync());
        Assert.Empty(await _app.StockMismatchesAsync());
    }

    [Fact(DisplayName = "売った数より多く返そうとすると、返品は立たず、在庫も番号も変わらない")]
    public async Task Returning_too_many_changes_nothing()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0008", 6));
        var before = await _app.RecordsAsync();

        var returned = await _app.ReturnAsync(saleId, ("P0008", 7));

        Assert.Equal(SalesErrors.ReturnQuantityTooLarge, returned.Error);
        Assert.Equal(before, await _app.RecordsAsync());

        // 番号は進んでいない(次の返品は SA-2601-0002)
        var next = await _app.ReturnAsync(saleId, ("P0008", 6));
        Assert.Equal("SA-2601-0002", next.Value.Number);
    }

    [Fact(DisplayName = "返す数が1つも無いと、返品は立たない")]
    public async Task Return_needs_a_quantity()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0008", 6));

        var returned = await _app.ReturnAsync(saleId, ("P0008", 0));

        Assert.Equal(SalesErrors.NoReturnLines, returned.Error);
    }

    [Fact(DisplayName = "無い売上には、返品できない")]
    public async Task Return_needs_an_existing_sale()
    {
        var returned = await _app.Sales.ReturnAsync(
            new SaleReturnRequest(Guid.CreateVersion7(), default, [new SaleReturnRequestLine(Guid.CreateVersion7(), 1)]),
            TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.SaleNotFound, returned.Error);
    }

    [Fact(DisplayName = "画面を開いたあとに、ほかの人が同じ売上の返品を登録していたら、「ぶつかった」になり、何も変わらない")]
    public async Task Returning_with_a_stale_screen_conflicts()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0008", 24));
        var screen = await _app.Sales.FindAsync(saleId);
        Assert.True((await _app.ReturnAsync(saleId, ("P0008", 20))).IsSuccess);
        var before = await _app.RecordsAsync();

        var stale = await _app.Sales.ReturnAsync(
            new SaleReturnRequest(saleId, screen!.SalesOrderVersion, [new SaleReturnRequestLine(screen.Lines[0].Id, 4)]),
            TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, stale.Error);
        Assert.Equal(before, await _app.RecordsAsync());
    }

    [Fact(DisplayName = "2人が同じ売上に同時に返品すると、あとから保存した人は「ぶつかった」になり、返しすぎない")]
    public async Task Simultaneous_returns_of_the_same_sale_conflict()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0008", 24));
        var screen = await _app.Sales.FindAsync(saleId);
        var request = new SaleReturnRequest(saleId, screen!.SalesOrderVersion, [new SaleReturnRequestLine(screen.Lines[0].Id, 20)]);

        // 1人目が返品を押し、売上と在庫を読んだところで、2人目が同じ画面から返品を登録する
        List<string>? afterSecond = null;
        _app.Interruptions.BeforeNextAllocatableStockRead(async () =>
        {
            var second = await _app.Sales.ReturnAsync(request, TestApp.OfficeClerk);
            Assert.True(second.IsSuccess, second.Error?.Message);
            afterSecond = await _app.RecordsAsync();
        });

        var first = await _app.Sales.ReturnAsync(request, TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, first.Error);
        Assert.NotNull(afterSecond);
        Assert.Equal(afterSecond, await _app.RecordsAsync());
        Assert.Equal(
            [("P0008", 24, 20, 4)],
            (await _app.Sales.FindAsync(saleId))!.Lines.Select(line => (line.ProductCode, line.Quantity, line.ReturnedQuantity, line.ReturnableQuantity)));
        Assert.Empty(await _app.StockMismatchesAsync());
    }

    /// <summary>商品の在庫を「商品:棚:数:引当の数」で返す(棚のコードの順)。</summary>
    private Task<List<string>> LevelsAsync(string productCode) => _app.QueryStringsAsync(
        $"""
        SELECT p.code || ':' || l.code || ':' || s.quantity || ':' || s.allocated_quantity
        FROM stock_levels s JOIN products p ON p.id = s.product_id JOIN locations l ON l.id = s.location_id
        WHERE p.code = '{productCode}'
        ORDER BY l.code
        """);
}
