using Microsoft.EntityFrameworkCore;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.Inventory;
using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.MasterData;
using TonyaKit.Infrastructure.Persistence;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 在庫(docs/phase-1.md 1-1 の手順8)。倉庫と棚・在庫(商品 × 倉庫 × 棚)・受け払い。
/// 在庫の数は、受け払いの合計といつも一致する(Domain で守り、ここではDBの中身で確かめる)。
/// 在庫を足す口は、開発の道具の add-stock と同じ StockService を使う。
/// 受け払いは、足すだけの表(DBの側でも、書き換え・削除・表を空にすることを断る)。
/// 決まりを確かめやすいように、見本データの入らない環境(本番)のDBを使い、商品を2つだけ入れて、
/// テストごとに倉庫を入れる(見本の初めの在庫の受け払いは消せないので、見本のDBから消して始める形にはしない)。
/// 見本のままで足すことは、<see cref="Adds_to_the_sample_warehouse"/> で確かめる。
/// </summary>
public sealed class StockTests : IAsyncLifetime
{
    private readonly TestApp _app = new(environmentName: "Production");

    private StockService Stock => _app.Stock;

    public async Task InitializeAsync()
    {
        await _app.PrepareDatabaseAsync();

        // 商品は、見本と同じコードで、テストが使う2つだけを入れる
        await using var db = _app.CreateDbContext();
        db.Products.AddRange(
            Product.Create(Guid.CreateVersion7(), "P0001", "緑茶 500ml", TaxCategory.Reduced, 89.50m, 24).Value,
            Product.Create(Guid.CreateVersion7(), "P0002", "麦茶 2L", TaxCategory.Reduced, 158m, 6).Value);
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "見本のDBでは、見本の倉庫の、その商品の棚に足す(S07の入荷の代わりに使う形)")]
    public async Task Adds_to_the_sample_warehouse()
    {
        await using var sample = new TestApp();
        await sample.PrepareDatabaseAsync();

        var water = await sample.Stock.AddStockAsync("P0012", 12);
        var detergent = await sample.Stock.AddStockAsync("P0030", 12);

        // P0012 は A-01 に4本、P0030 は B-02 に36個あった(docs/02 の「見本データの一覧」)
        Assert.Equivalent(new StockAdded("P0012", "W01", "A-01", 16, 16, []), water.Value, strict: true);
        Assert.Equivalent(new StockAdded("P0030", "W01", "B-02", 48, 48, []), detergent.Value, strict: true);
    }

    [Fact(DisplayName = "在庫を足すと、調整の受け払いが1行でき、在庫の数がその分ふえる(引当は0)")]
    public async Task Adding_stock_records_an_adjustment()
    {
        await CreateWarehouseAsync("W01", "A-01", "A-02");

        var added = await Stock.AddStockAsync(" P0001 ", 24, "見本の入荷の代わり");

        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.Equivalent(new StockAdded("P0001", "W01", "A-01", 24, 24, []), added.Value, strict: true);

        await using var db = _app.CreateDbContext();
        var level = await db.StockLevels.SingleAsync();
        Assert.Equal((await _app.ProductAsync("P0001")).Id, level.ProductId);
        Assert.Equal(24, level.Quantity);
        Assert.Equal(0, level.AllocatedQuantity);

        var movement = await db.StockMovements.SingleAsync();
        Assert.Equal(level.Id, movement.StockLevelId);
        Assert.Equal(StockMovementType.Adjustment, movement.Type);
        Assert.Equal(24, movement.Quantity);
        Assert.Equal(TestApp.StartTime, movement.OccurredAt);
        Assert.Equal("見本の入荷の代わり", movement.Note);

        // 受け払いの種類は、名前で残す(番号が変わっても、読み違えない)
        Assert.Equal(["Adjustment"], await _app.QueryStringsAsync("SELECT type FROM stock_movements"));
    }

    [Fact(DisplayName = "同じ商品をもう一度足すと、同じ棚の在庫に足す(在庫の行はふえず、受け払いがふえる)")]
    public async Task Adding_again_adds_to_the_same_level()
    {
        await CreateWarehouseAsync("W01", "A-01", "A-02");
        await AddAsync("P0001", 24);
        _app.Clock.Advance(TimeSpan.FromHours(1));

        var added = await Stock.AddStockAsync("P0001", 6);

        Assert.Equivalent(new StockAdded("P0001", "W01", "A-01", 30, 30, []), added.Value, strict: true);
        await using var db = _app.CreateDbContext();
        Assert.Single(await db.StockLevels.ToListAsync());
        Assert.Equal(
            [(24, TestApp.StartTime), (6, TestApp.StartTime.AddHours(1))],
            (await db.StockMovements.OrderBy(movement => movement.OccurredAt).ToListAsync())
                .Select(movement => (movement.Quantity, movement.OccurredAt)));
    }

    [Fact(DisplayName = "その商品の在庫がある棚に足す。どこにも無ければ、棚のコードのいちばん小さい棚に置く")]
    public async Task Adds_to_the_location_that_already_holds_the_product()
    {
        var warehouse = await CreateWarehouseAsync("W01", "B-01", "A-01");

        // P0002 は、先に B-01 に置いてある(倉庫の人が、その棚に置いた)
        await OpenAsync("P0002", warehouse.Locations.Single(location => location.Code == "B-01"), 10);

        var second = await Stock.AddStockAsync("P0002", 5);
        var first = await Stock.AddStockAsync("P0001", 5);

        Assert.Equivalent(new StockAdded("P0002", "W01", "B-01", 15, 15, []), second.Value, strict: true);
        Assert.Equivalent(new StockAdded("P0001", "W01", "A-01", 5, 5, []), first.Value, strict: true);
        Assert.Equal(["P0001:A-01:5", "P0002:B-01:15"], await QuantitiesAsync());
    }

    [Fact(DisplayName = "倉庫が2つあるときは、コードのいちばん小さい倉庫に足す")]
    public async Task Adds_to_the_default_warehouse()
    {
        await CreateWarehouseAsync("W02", "A-01");
        await CreateWarehouseAsync("W01", "A-01");

        var added = await Stock.AddStockAsync("P0001", 5);

        Assert.Equal("W01", added.Value.WarehouseCode);
    }

    [Fact(DisplayName = "出荷・返品・調整を重ねても、DBの在庫の数は、いつも受け払いの合計と一致する")]
    public async Task Quantity_matches_the_sum_of_movements_in_the_database()
    {
        await CreateWarehouseAsync("W01", "A-01", "A-02");
        await AddAsync("P0001", 24);
        await AddAsync("P0002", 6);
        await AddAsync("P0001", 12);

        // 出荷と返品の業務の口は、1-2 と 1-3 で作る。ここでは、在庫を読み出して、Domain の操作をじかに使う
        await RecordAsync("P0001", StockMovementType.Shipment, -30);
        await RecordAsync("P0001", StockMovementType.Return, 2);
        await RecordAsync("P0002", StockMovementType.Shipment, -6);
        await RecordAsync("P0002", StockMovementType.Adjustment, 3);

        Assert.Empty(await MismatchesAsync());
        Assert.Equal(["P0001:A-01:8", "P0002:A-01:3"], await QuantitiesAsync());
        Assert.Equal(["7"], await _app.QueryStringsAsync("SELECT count(*)::text FROM stock_movements"));
    }

    [Fact(DisplayName = "在庫より多く減らす受け払いは、記録されず、DBも変わらない")]
    public async Task Too_large_decrease_is_not_saved()
    {
        await CreateWarehouseAsync("W01", "A-01");
        await AddAsync("P0001", 10);
        var productId = (await _app.ProductAsync("P0001")).Id;

        await using (var unitOfWork = _app.Get<IUnitOfWorkFactory>().Begin())
        {
            var level = await LevelAsync(unitOfWork, productId);
            var recorded = level.Record(Guid.CreateVersion7(), StockMovementType.Shipment, -11, _app.Clock.GetUtcNow());
            Assert.Equal(InventoryErrors.InsufficientStock, recorded.Error);

            // 失敗した記録のあとに保存しても、何も足されない
            Assert.True((await unitOfWork.SaveChangesAsync()).IsSuccess);
        }

        Assert.Equal(["P0001:A-01:10"], await QuantitiesAsync());
        Assert.Equal(["1"], await _app.QueryStringsAsync("SELECT count(*)::text FROM stock_movements"));
    }

    [Fact(DisplayName = "同じ在庫を2人が同じ時に動かすと、あとの人はぶつかり、何も保存されない(数と受け払いは、ずれない)")]
    public async Task Concurrent_changes_conflict_and_save_nothing()
    {
        await CreateWarehouseAsync("W01", "A-01");
        await AddAsync("P0001", 10);
        var productId = (await _app.ProductAsync("P0001")).Id;
        var factory = _app.Get<IUnitOfWorkFactory>();
        var now = _app.Clock.GetUtcNow();

        // 2人とも、在庫10を読み出し、それぞれ8を出荷しようとする(1人ずつなら通るが、2人分は在庫が足りない)
        await using var first = factory.Begin();
        await using var second = factory.Begin();
        var firstLevel = await LevelAsync(first, productId);
        var secondLevel = await LevelAsync(second, productId);
        Assert.True(firstLevel.Record(Guid.CreateVersion7(), StockMovementType.Shipment, -8, now).IsSuccess);
        Assert.True(secondLevel.Record(Guid.CreateVersion7(), StockMovementType.Shipment, -8, now).IsSuccess);

        Assert.True((await first.SaveChangesAsync()).IsSuccess);
        Assert.Equal(ApplicationErrors.Conflict, (await second.SaveChangesAsync()).Error);

        Assert.Equal(["P0001:A-01:2"], await QuantitiesAsync());
        Assert.Empty(await MismatchesAsync());
        Assert.Equal(["2"], await _app.QueryStringsAsync("SELECT count(*)::text FROM stock_movements"));
    }

    [Fact(DisplayName = "引当の数を持つ場所がある。使える在庫 = 在庫 − 引当")]
    public async Task Available_quantity_is_quantity_minus_allocated()
    {
        await CreateWarehouseAsync("W01", "A-01");
        await AddAsync("P0001", 24);

        // ここでは、DBの引当の数を、じかに入れる(受注で引き当てる動きは、AllocationTests で確かめる)
        await _app.ExecuteAsync("UPDATE stock_levels SET allocated_quantity = 10");

        var added = await Stock.AddStockAsync("P0001", 6);

        Assert.Equivalent(new StockAdded("P0001", "W01", "A-01", 30, 20, []), added.Value, strict: true);
        await using var db = _app.CreateDbContext();
        var level = await db.StockLevels.SingleAsync();
        Assert.Equal((30, 10, 20), (level.Quantity, level.AllocatedQuantity, level.AvailableQuantity));
    }

    [Theory(DisplayName = "足す数が1より小さい・商品が無いときは、足さず、何も変わらない")]
    [InlineData("P0001", 0, "inventory.quantity_to_add_must_be_positive")]
    [InlineData("P0001", -5, "inventory.quantity_to_add_must_be_positive")]
    [InlineData("P9999", 5, "product.not_found")]
    [InlineData("", 5, "product.not_found")]
    public async Task Invalid_requests_change_nothing(string productCode, int quantity, string expectedCode)
    {
        await CreateWarehouseAsync("W01", "A-01");

        var added = await Stock.AddStockAsync(productCode, quantity);

        Assert.Equal(expectedCode, added.Error?.Code);
        Assert.Empty(await QuantitiesAsync());
        Assert.Equal(["0"], await _app.QueryStringsAsync("SELECT count(*)::text FROM stock_movements"));
    }

    [Fact(DisplayName = "倉庫が無い・棚が無いときは、そう伝えて、何も変わらない")]
    public async Task Missing_warehouse_or_location_is_reported()
    {
        Assert.Equal(ApplicationErrors.WarehouseNotFound, (await Stock.AddStockAsync("P0001", 5)).Error);

        await CreateWarehouseAsync("W01");
        Assert.Equal(ApplicationErrors.LocationNotFound, (await Stock.AddStockAsync("P0001", 5)).Error);

        Assert.Empty(await QuantitiesAsync());
        Assert.Equal(["0"], await _app.QueryStringsAsync("SELECT count(*)::text FROM stock_movements"));
    }

    [Theory(DisplayName = "DBの決まり:倉庫のコード・同じ倉庫の棚のコード・商品 × 倉庫 × 棚の在庫は、重ならない")]
    [InlineData("INSERT INTO warehouses (id, code, name) VALUES (gen_random_uuid(), 'W01', '別の倉庫')")]
    [InlineData(
        "INSERT INTO locations (id, warehouse_id, code) SELECT gen_random_uuid(), warehouse_id, code FROM locations")]
    [InlineData(
        """
        INSERT INTO stock_levels (id, product_id, warehouse_id, location_id, quantity, allocated_quantity)
        SELECT gen_random_uuid(), product_id, warehouse_id, location_id, 0, 0 FROM stock_levels
        """)]
    public async Task Database_rejects_duplicates(string sql)
    {
        await CreateWarehouseAsync("W01", "A-01");
        await AddAsync("P0001", 5);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(sql));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, exception.SqlState);
    }

    [Fact(DisplayName = "DBの決まり:受け払いは、在庫の行が無いと置けない。商品・棚が使われていれば消せない")]
    public async Task Database_keeps_references()
    {
        await CreateWarehouseAsync("W01", "A-01");
        await AddAsync("P0001", 5);

        var orphan = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(
            """
            INSERT INTO stock_movements (id, stock_level_id, type, quantity, occurred_at)
            VALUES (gen_random_uuid(), gen_random_uuid(), 'Adjustment', 1, now())
            """));
        var location = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync("DELETE FROM locations"));
        var level = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync("DELETE FROM stock_levels"));

        Assert.All([orphan, location, level], exception => Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, exception.SqlState));
    }

    [Theory(DisplayName = "DBに直接つないでも、受け払いは書き換えられない・消せない・表を空にできない")]
    [InlineData("UPDATE stock_movements SET quantity = quantity + 1")]
    [InlineData("UPDATE stock_movements SET note = '書き換え'")]
    [InlineData("DELETE FROM stock_movements")]
    [InlineData("TRUNCATE stock_movements")]
    [InlineData("TRUNCATE stock_levels CASCADE")]
    public async Task Movements_cannot_be_changed_or_deleted_in_the_database(string sql)
    {
        await CreateWarehouseAsync("W01", "A-01");
        await AddAsync("P0001", 24, "見本の入荷の代わり");
        var before = await MovementsAsync();

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(sql));

        Assert.Contains("足すだけの表", exception.MessageText);
        Assert.Equal(before, await MovementsAsync());
        Assert.Equal(["P0001:A-01:24"], await QuantitiesAsync());
        Assert.Empty(await MismatchesAsync());
    }

    [Theory(DisplayName = "作業のまとまりの中で、受け払いを書き換え・消そうとしても、保存の前に止まる(トリガーの手前の守り)")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unit_of_work_refuses_to_change_movements(bool delete)
    {
        await CreateWarehouseAsync("W01", "A-01");
        await AddAsync("P0001", 24);
        var before = await MovementsAsync();

        // 在庫の口(IStockRepository)には、受け払いを直す・消す操作は無い。ここでは、中の DbContext をじかに使って、まちがいを作る
        // (作業のまとまりを作る前に読む。作ったあとは、トランザクションの外の読み出しを、見張りが止める)
        var db = _app.CreateDbContext();
        var movement = await db.StockMovements.SingleAsync();
        await using var unitOfWork = new EfUnitOfWork(db);
        if (delete)
        {
            db.StockMovements.Remove(movement);
        }
        else
        {
            db.Entry(movement).Property(entry => entry.Quantity).CurrentValue = 99;
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => unitOfWork.SaveChangesAsync());

        Assert.Contains("足すだけ", exception.Message);
        Assert.Equal(before, await MovementsAsync());
    }

    /// <summary>倉庫と棚を入れる(見本の倉庫は手順9で入れる。ここでは、テストごとに入れる)。</summary>
    private async Task<Warehouse> CreateWarehouseAsync(string code, params string[] locationCodes)
    {
        var warehouse = Warehouse.Create(Guid.CreateVersion7(), code, $"倉庫 {code}").Value;
        foreach (var locationCode in locationCodes)
        {
            Assert.True(warehouse.AddLocation(Guid.CreateVersion7(), locationCode).IsSuccess);
        }

        await using var db = _app.CreateDbContext();
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();
        return warehouse;
    }

    private async Task AddAsync(string productCode, int quantity, string? note = null)
    {
        var added = await Stock.AddStockAsync(productCode, quantity, note);
        Assert.True(added.IsSuccess, added.Error?.Message);
    }

    /// <summary>商品の在庫を、決めた棚に置く(調整の受け払いつき)。</summary>
    private async Task OpenAsync(string productCode, Location location, int quantity)
    {
        var level = StockLevel.Open(Guid.CreateVersion7(), (await _app.ProductAsync(productCode)).Id, location);
        Assert.True(level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, quantity, _app.Clock.GetUtcNow()).IsSuccess);

        await using var db = _app.CreateDbContext();
        db.StockLevels.Add(level);
        await db.SaveChangesAsync();
    }

    /// <summary>在庫を読み出して、受け払いを1つ記録し、保存する。</summary>
    private async Task RecordAsync(string productCode, StockMovementType type, int quantity)
    {
        var productId = (await _app.ProductAsync(productCode)).Id;
        await using var unitOfWork = _app.Get<IUnitOfWorkFactory>().Begin();
        var level = await LevelAsync(unitOfWork, productId);

        var recorded = level.Record(Guid.CreateVersion7(), type, quantity, _app.Clock.GetUtcNow());
        Assert.True(recorded.IsSuccess, recorded.Error?.Message);
        var saved = await unitOfWork.SaveChangesAsync();
        Assert.True(saved.IsSuccess, saved.Error?.Message);
    }

    private static async Task<StockLevel> LevelAsync(IUnitOfWork unitOfWork, Guid productId)
    {
        var warehouse = await unitOfWork.Stock.FindDefaultWarehouseAsync();
        Assert.NotNull(warehouse);
        return Assert.Single(await unitOfWork.Stock.ListStockLevelsAsync(productId, warehouse.Id));
    }

    /// <summary>受け払いを「Id:在庫:種類:数量:時刻:メモ」で、Id の順に並べる(書き換わっていないかを比べる)。</summary>
    private Task<List<string>> MovementsAsync() => _app.QueryStringsAsync(
        """
        SELECT concat_ws(':', id, stock_level_id, type, quantity, occurred_at, coalesce(note, ''))
        FROM stock_movements
        ORDER BY id
        """);

    /// <summary>在庫の数が、受け払いの合計と合わない在庫(あってはならない)。</summary>
    private Task<List<string>> MismatchesAsync() => _app.QueryStringsAsync(
        """
        SELECT l.id::text
        FROM stock_levels l
        LEFT JOIN (SELECT stock_level_id, sum(quantity) AS total FROM stock_movements GROUP BY stock_level_id) m
            ON m.stock_level_id = l.id
        WHERE l.quantity <> coalesce(m.total, 0)
        """);

    /// <summary>在庫を「商品:棚:数」で、商品と棚の順に並べる。</summary>
    private Task<List<string>> QuantitiesAsync() => _app.QueryStringsAsync(
        """
        SELECT p.code || ':' || loc.code || ':' || l.quantity
        FROM stock_levels l
        JOIN products p ON p.id = l.product_id
        JOIN locations loc ON loc.id = l.location_id
        ORDER BY p.code, loc.code
        """);
}
