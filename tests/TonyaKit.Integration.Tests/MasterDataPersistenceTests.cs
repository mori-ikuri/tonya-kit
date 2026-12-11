using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// マスタの足し(docs/phase-1.md 1-1 の手順7)。
/// 得意先の請求の形・締日・回収の期日・納品先、商品の入数、得意先ごとの単価を、DBに持てる。
/// </summary>
public sealed class MasterDataPersistenceTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "見本の得意先A・B・Cが、請求の形・締日・回収の期日・納品先を持つ")]
    public async Task Sample_customers_have_billing_terms_and_ship_tos()
    {
        await _app.PrepareDatabaseAsync();
        await using var db = _app.CreateDbContext();

        var customers = await db.Customers.AsNoTracking()
            .Where(customer => customer.Code == "C0001" || customer.Code == "C0002" || customer.Code == "C0003")
            .OrderBy(customer => customer.Code)
            .ToListAsync();

        Assert.Equal(3, customers.Count);
        var (a, b, c) = (customers[0], customers[1], customers[2]);

        // 得意先A:20日締め/得意先B:月末締め/得意先C:都度請求
        Assert.Equal(BillingMethod.Closing, a.BillingMethod);
        Assert.Equal(DayOfMonth.Of(20).Value, a.ClosingDay);
        Assert.Equal(BillingMethod.Closing, b.BillingMethod);
        Assert.Equal(DayOfMonth.EndOfMonth, b.ClosingDay);
        Assert.Equal(BillingMethod.PerSale, c.BillingMethod);
        Assert.Null(c.ClosingDay);
        Assert.All(customers, customer =>
        {
            Assert.Equal(CollectionDue.EndOfNextMonth, customer.CollectionDue);
            var shipTo = Assert.Single(customer.ShipTos);
            Assert.Equal(customer.Id, shipTo.CustomerId);
            Assert.StartsWith("〒000-0000 架空県みなも市", shipTo.Address, StringComparison.Ordinal);
        });
    }

    [Fact(DisplayName = "得意先は、納品先をいくつも持て、読み出すと納品先もいっしょに出る")]
    public async Task Customer_with_several_ship_tos_round_trips()
    {
        await _app.PrepareDatabaseAsync();
        var customer = Customer.Create(
            Guid.CreateVersion7(),
            new CustomerInput("C9001", "見本の店", BillingMethod.Closing, DayOfMonth.Of(15).Value, new CollectionDue(2, DayOfMonth.Of(10).Value)),
            Guid.CreateVersion7(),
            new ShipToInput("本店", "〒000-0000 架空県みなも市東町1-1")).Value;
        Assert.True(customer.AddShipTo(Guid.CreateVersion7(), new ShipToInput("倉庫", "〒000-0000 架空県みなも市港町9-9", "000-0000-0000")).IsSuccess);

        await using (var db = _app.CreateDbContext())
        {
            db.Customers.Add(customer);
            await db.SaveChangesAsync();
        }

        await using var reader = _app.CreateDbContext();
        var loaded = await reader.Customers.AsNoTracking().SingleAsync(candidate => candidate.Code == "C9001");

        Assert.Equal(DayOfMonth.Of(15).Value, loaded.ClosingDay);
        Assert.Equal(new CollectionDue(2, DayOfMonth.Of(10).Value), loaded.CollectionDue);
        Assert.Equal(["倉庫", "本店"], loaded.ShipTos.Select(shipTo => shipTo.Name).Order());
        Assert.Equal("000-0000-0000", loaded.ShipTos.Single(shipTo => shipTo.Name == "倉庫").Phone);
        Assert.Null(loaded.ShipTos.Single(shipTo => shipTo.Name == "本店").Phone);
    }

    [Fact(DisplayName = "見本の得意先は、請求先の住所を持つ(本店と同じ、架空の住所)")]
    public async Task Sample_customers_have_billing_addresses()
    {
        await _app.PrepareDatabaseAsync();

        Assert.Equal(
            [
                "C0001:〒000-0000 架空県みなも市東町1-1",
                "C0002:〒000-0000 架空県みなも市港町2-5",
                "C0003:〒000-0000 架空県みなも市西口3-8",
            ],
            await _app.QueryStringsAsync(
                """
                SELECT code || ':' || coalesce(billing_address, '-')
                FROM customers WHERE code IN ('C0001', 'C0002', 'C0003') ORDER BY code
                """));
    }

    [Fact(DisplayName = "請求先の住所は、DBに持て、無くてもよい")]
    public async Task Billing_address_round_trips_and_is_optional()
    {
        await _app.PrepareDatabaseAsync();
        var withAddress = Customer.Create(
            Guid.CreateVersion7(),
            new CustomerInput("C9002", "住所のある店", BillingMethod.PerSale, null, CollectionDue.EndOfNextMonth, "〒000-0000 架空県みなも市北町4-4"),
            Guid.CreateVersion7(),
            new ShipToInput("本店", "〒000-0000 架空県みなも市北町4-4")).Value;
        var withoutAddress = Customer.Create(
            Guid.CreateVersion7(),
            new CustomerInput("C9003", "住所の無い店", BillingMethod.PerSale, null, CollectionDue.EndOfNextMonth),
            Guid.CreateVersion7(),
            new ShipToInput("本店", "〒000-0000 架空県みなも市北町4-5")).Value;

        await using (var db = _app.CreateDbContext())
        {
            db.Customers.AddRange(withAddress, withoutAddress);
            await db.SaveChangesAsync();
        }

        await using var reader = _app.CreateDbContext();
        var loaded = await reader.Customers.AsNoTracking()
            .Where(customer => customer.Code == "C9002" || customer.Code == "C9003")
            .OrderBy(customer => customer.Code)
            .Select(customer => customer.BillingAddress)
            .ToListAsync();

        Assert.Equal(["〒000-0000 架空県みなも市北町4-4", null], loaded);
    }

    [Fact(DisplayName = "締日と回収の日の末日は、31 の数で持つ")]
    public async Task End_of_month_is_stored_as_31()
    {
        await _app.PrepareDatabaseAsync();

        var values = await _app.QueryStringsAsync(
            """
            SELECT billing_method || ':' || coalesce(closing_day::text, '-') || ':' || collection_months_after || ':' || collection_day
            FROM customers WHERE code IN ('C0001', 'C0002', 'C0003') ORDER BY code
            """);

        Assert.Equal(["Closing:20:1:31", "Closing:31:1:31", "PerSale:-:1:31"], values);
    }

    [Fact(DisplayName = "見本の商品は、入数を持つ")]
    public async Task Sample_products_have_units_per_case()
    {
        await _app.PrepareDatabaseAsync();
        await using var db = _app.CreateDbContext();

        var greenTea = await db.Products.AsNoTracking().SingleAsync(product => product.Code == "P0001");

        Assert.Equal(24, greenTea.UnitsPerCase);
        Assert.True(await db.Products.AllAsync(product => product.UnitsPerCase >= 1));
    }

    [Fact(DisplayName = "得意先ごとの単価を、小数2桁まで持てる。得意先と商品の組み合わせごとに1つだけ")]
    public async Task Customer_price_is_one_per_customer_and_product()
    {
        await _app.PrepareDatabaseAsync();
        var customerId = await _app.CustomerIdAsync("C0001");
        var productId = (await _app.ProductAsync("P0001")).Id;

        await using (var db = _app.CreateDbContext())
        {
            db.CustomerPrices.Add(CustomerPrice.Create(Guid.CreateVersion7(), customerId, productId, 85.25m).Value);
            await db.SaveChangesAsync();
        }

        await using (var reader = _app.CreateDbContext())
        {
            // 見本の単価も入っているので、この得意先と商品の組み合わせで探す
            var price = await reader.CustomerPrices.AsNoTracking()
                .SingleAsync(candidate => candidate.CustomerId == customerId && candidate.ProductId == productId);
            Assert.Equal(customerId, price.CustomerId);
            Assert.Equal(productId, price.ProductId);
            Assert.Equal(85.25m, price.UnitPrice);
        }

        // 同じ得意先と商品に、2つ目の単価は持てない
        await using var second = _app.CreateDbContext();
        second.CustomerPrices.Add(CustomerPrice.Create(Guid.CreateVersion7(), customerId, productId, 80m).Value);
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }

    [Fact(DisplayName = "得意先ごとの単価は、無い得意先や商品を指せない")]
    public async Task Customer_price_must_point_to_existing_rows()
    {
        await _app.PrepareDatabaseAsync();
        var productId = (await _app.ProductAsync("P0001")).Id;

        await using var db = _app.CreateDbContext();
        db.CustomerPrices.Add(CustomerPrice.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), productId, 80m).Value);

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }

    [Fact(DisplayName = "期0のDBに当てると、今ある得意先と商品に、決まりに合うふつうの値が入る")]
    public async Task Existing_rows_get_sensible_defaults_when_migrating()
    {
        // 期0のDB(このマイグレーションの1つ前まで)を作り、期0の形の行を入れておく
        await using (var db = _app.CreateDbContext())
        {
            var migrations = db.Database.GetMigrations().ToList();
            var previous = migrations[migrations.FindIndex(name => name.EndsWith("_ExtendMasterData", StringComparison.Ordinal)) - 1];
            await db.GetService<IMigrator>().MigrateAsync(previous);
        }

        await _app.ExecuteAsync(
            """
            INSERT INTO customers (id, code, name) VALUES ('0193d4c0-0000-7000-8000-000000000001', 'C9001', '期0の店');
            INSERT INTO products (id, code, name, tax_category, unit_price)
                VALUES ('0193d4c0-0000-7000-8000-000000000002', 'P9001', '期0の品', 'Reduced', 100);
            """);

        // 残りのマイグレーションを当てる(見本データも入る)
        await _app.PrepareDatabaseAsync();

        await using var reader = _app.CreateDbContext();
        var customer = await reader.Customers.AsNoTracking().SingleAsync(candidate => candidate.Code == "C9001");
        Assert.Equal(BillingMethod.Closing, customer.BillingMethod);
        Assert.Equal(DayOfMonth.EndOfMonth, customer.ClosingDay);
        Assert.Equal(CollectionDue.EndOfNextMonth, customer.CollectionDue);

        var product = await reader.Products.AsNoTracking().SingleAsync(candidate => candidate.Code == "P9001");
        Assert.Equal(1, product.UnitsPerCase);
    }
}
