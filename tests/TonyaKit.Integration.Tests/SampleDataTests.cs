using Microsoft.EntityFrameworkCore;
using TonyaKit.Domain.Auth;
using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.MasterData;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Integration.Tests;

public sealed class SampleDataTests
{
    [Fact(DisplayName = "開発の環境では、見本データが入る(会社の設定1・得意先8・商品30・倉庫1と棚5・単価6・利用者5)")]
    public async Task Development_gets_sample_data()
    {
        await using var app = new TestApp();

        var prepared = await app.PrepareDatabaseAsync();

        Assert.True(prepared.SampleDataSeeded);
        await using var db = app.CreateDbContext();
        Assert.Equal(1, await db.CompanySettings.CountAsync());
        Assert.Equal(8, await db.Customers.CountAsync());
        Assert.Equal(30, await db.Products.CountAsync());
        Assert.Equal(1, await db.Warehouses.CountAsync());
        Assert.Equal(5, await db.Locations.CountAsync());
        Assert.Equal(30, await db.StockLevels.CountAsync());
        Assert.Equal(6, await db.CustomerPrices.CountAsync());
        Assert.Equal(5, await db.Users.CountAsync());

        // 8%(軽減)と10%(標準)が混ざっている
        var categories = await db.Products.Select(product => product.TaxCategory).Distinct().ToListAsync();
        Assert.Contains(TaxCategory.Reduced, categories);
        Assert.Contains(TaxCategory.Standard, categories);

        Assert.NotNull(await app.MasterData.FindCompanyProfileAsync());
    }

    [Fact(DisplayName = "DBの準備を2回しても、見本データは増えない")]
    public async Task Seeding_twice_adds_nothing()
    {
        await using var app = new TestApp();
        await app.PrepareDatabaseAsync();

        await app.PrepareDatabaseAsync();

        await using var db = app.CreateDbContext();
        Assert.Equal(1, await db.CompanySettings.CountAsync());
        Assert.Equal(8, await db.Customers.CountAsync());
        Assert.Equal(9, await db.ShipTos.CountAsync());
        Assert.Equal(30, await db.Products.CountAsync());
        Assert.Equal(1, await db.Warehouses.CountAsync());
        Assert.Equal(5, await db.Locations.CountAsync());
        Assert.Equal(30, await db.StockLevels.CountAsync());
        Assert.Equal(30, await db.StockMovements.CountAsync());
        Assert.Equal(6, await db.CustomerPrices.CountAsync());
        Assert.Equal(2, await db.TaxRates.CountAsync());
        Assert.Equal(5, await db.Users.CountAsync());
        Assert.Equal(5, await db.UserRoles.CountAsync());
    }

    [Fact(DisplayName = "見本の得意先は、締め(20日・末日)と都度請求が混ざり、どれも架空の住所と 000 の電話を持つ")]
    public async Task Sample_customers_follow_the_rules()
    {
        await using var app = new TestApp();
        await app.PrepareDatabaseAsync();
        await using var db = app.CreateDbContext();

        var customers = await db.Customers.AsNoTracking().ToListAsync();

        Assert.Contains(customers, customer => customer.ClosingDay == DayOfMonth.Of(20).Value);
        Assert.Contains(customers, customer => customer.ClosingDay == DayOfMonth.EndOfMonth);
        Assert.Contains(customers, customer => customer.BillingMethod == BillingMethod.PerSale);
        Assert.Contains(customers, customer => customer.ShipTos.Count > 1);
        Assert.All(customers.SelectMany(customer => customer.ShipTos), shipTo =>
        {
            Assert.StartsWith("〒000-0000 架空県みなも市", shipTo.Address, StringComparison.Ordinal);
            Assert.Equal("000-0000-0000", shipTo.Phone);
        });
    }

    [Fact(DisplayName = "初めの在庫は、商品ごとに1つの棚にあり、調整の受け払いと数が一致する")]
    public async Task Initial_stock_matches_its_movements()
    {
        await using var app = new TestApp();
        await app.PrepareDatabaseAsync();
        await using var db = app.CreateDbContext();

        var levels = await db.StockLevels.AsNoTracking().ToListAsync();
        var movements = await db.StockMovements.AsNoTracking().ToListAsync();

        Assert.Equal(30, levels.Select(level => level.ProductId).Distinct().Count());
        Assert.All(levels, level =>
        {
            Assert.True(level.Quantity > 0);
            Assert.Equal(0, level.AllocatedQuantity);
            var movement = Assert.Single(movements, movement => movement.StockLevelId == level.Id);
            Assert.Equal(StockMovementType.Adjustment, movement.Type);
            Assert.Equal(level.Quantity, movement.Quantity);
            Assert.Equal("見本の初めの在庫", movement.Note);
            Assert.Equal(TestApp.StartTime, movement.OccurredAt);
        });
    }

    [Fact(DisplayName = "S07で使う商品(P0012)の初めの在庫は、1ケースに足りない(ほかの商品は、1ケース以上)")]
    public async Task Short_stock_product_for_S07_has_less_than_a_case()
    {
        await using var app = new TestApp();
        await app.PrepareDatabaseAsync();

        var stock = await app.QueryStringsAsync(
            """
            SELECT p.code || ':' || l.quantity || ':' || p.units_per_case
            FROM stock_levels l JOIN products p ON p.id = l.product_id
            WHERE l.quantity < p.units_per_case
            """);

        Assert.Equal([$"{SampleDataSet.ShortStockProductCode}:4:6"], stock);
    }

    [Fact(DisplayName = "得意先ごとの単価は、見本の得意先と商品を指し、ふだんの単価より安い")]
    public async Task Sample_customer_prices_are_lower_than_the_list_price()
    {
        await using var app = new TestApp();
        await app.PrepareDatabaseAsync();

        var prices = await app.QueryStringsAsync(
            """
            SELECT c.code || ':' || p.code || ':' || cp.unit_price || ':' || p.unit_price
            FROM customer_prices cp
            JOIN customers c ON c.id = cp.customer_id
            JOIN products p ON p.id = cp.product_id
            WHERE cp.unit_price < p.unit_price
            ORDER BY c.code, p.code
            """);

        Assert.Equal(
            [
                "C0001:P0002:150.00:158.00", "C0001:P0013:70.50:72.50", "C0002:P0005:280.00:298.00",
                "C0002:P0006:378.00:398.00", "C0002:P0007:1880.00:1980.00", "C0005:P0023:188.00:198.00",
            ],
            prices);
    }

    [Fact(DisplayName = "DBの準備をもう一度しても、動いた在庫は、初めの在庫に戻らない")]
    public async Task Seeding_again_keeps_the_moved_stock()
    {
        await using var app = new TestApp();
        await app.PrepareDatabaseAsync();
        var added = await app.Stock.AddStockAsync("P0001", 24);
        Assert.True(added.IsSuccess, added.Error?.Message);

        await app.PrepareDatabaseAsync();

        Assert.Equal(["264:2"], await app.QueryStringsAsync(
            """
            SELECT l.quantity || ':' || (SELECT count(*) FROM stock_movements m WHERE m.stock_level_id = l.id)
            FROM stock_levels l JOIN products p ON p.id = l.product_id
            WHERE p.code = 'P0001'
            """));
    }

    [Fact(DisplayName = "期0で作ったDB(納品先の無い見本の得意先)に、見本の納品先を足す。請求の形などは書き換えない")]
    public async Task Seeding_adds_ship_tos_to_customers_from_phase_0()
    {
        await using var app = new TestApp();
        await app.PrepareDatabaseAsync();

        // 期0で作ったDBの形にする:納品先が無く、請求の形は、表を足したときの既定の値(締め・末日)
        await app.ExecuteAsync(
            """
            DELETE FROM ship_tos WHERE customer_id IN (SELECT id FROM customers WHERE code IN ('C0001', 'C0003'));
            UPDATE customers SET billing_method = 'Closing', closing_day = 31 WHERE code IN ('C0001', 'C0003');
            """);

        await app.PrepareDatabaseAsync();

        Assert.Equal(
            ["C0001:Closing:31:本店:〒000-0000 架空県みなも市東町1-1", "C0003:Closing:31:本店:〒000-0000 架空県みなも市西口3-8"],
            await app.QueryStringsAsync(
                """
                SELECT c.code || ':' || c.billing_method || ':' || c.closing_day || ':' || s.name || ':' || s.address
                FROM customers c JOIN ship_tos s ON s.customer_id = c.id
                WHERE c.code IN ('C0001', 'C0003')
                ORDER BY c.code
                """));
    }

    [Fact(DisplayName = "期1-2までに作ったDB(請求先の住所の無い見本の得意先)に、見本の請求先の住所を入れる。入っている住所は書き換えない")]
    public async Task Seeding_fills_billing_addresses_of_customers_from_before_phase_1_3()
    {
        await using var app = new TestApp();
        await app.PrepareDatabaseAsync();

        // 期1-2までに作ったDBの形にする:請求先の住所が無い。得意先Bだけは、人が別の住所を入れてある
        await app.ExecuteAsync(
            """
            UPDATE customers SET billing_address = NULL WHERE code IN ('C0001', 'C0003');
            UPDATE customers SET billing_address = '〒000-0000 架空県みなも市本町9-9' WHERE code = 'C0002';
            """);

        await app.PrepareDatabaseAsync();

        Assert.Equal(
            [
                "C0001:〒000-0000 架空県みなも市東町1-1",
                "C0002:〒000-0000 架空県みなも市本町9-9",
                "C0003:〒000-0000 架空県みなも市西口3-8",
            ],
            await app.QueryStringsAsync(
                """
                SELECT code || ':' || coalesce(billing_address, '-')
                FROM customers WHERE code IN ('C0001', 'C0002', 'C0003') ORDER BY code
                """));
    }

    [Theory(DisplayName = "見本の利用者は、役のとおりのアプリにだけ入れる")]
    [InlineData(SampleAccounts.Office, AppKind.Office)]
    [InlineData(SampleAccounts.Admin, AppKind.Office)]
    [InlineData(SampleAccounts.Warehouse, AppKind.Warehouse)]
    [InlineData(SampleAccounts.PartnerA, AppKind.Portal)]
    [InlineData(SampleAccounts.PartnerB, AppKind.Portal)]
    public async Task Sample_users_can_use_only_their_app(string userName, AppKind expectedApp)
    {
        await using var app = new TestApp();
        await app.PrepareDatabaseAsync();

        var user = await app.Users.FindByNameAsync(userName);
        Assert.NotNull(user);
        var roles = await app.Users.GetRolesAsync(user);

        Assert.All(
            Enum.GetValues<AppKind>(),
            kind => Assert.Equal(kind == expectedApp, AppAccess.CanUse(kind, roles)));
    }

    [Fact(DisplayName = "見本の利用者は、開発用のパスワードで確かめられる")]
    public async Task Sample_users_have_the_development_password()
    {
        await using var app = new TestApp();
        await app.PrepareDatabaseAsync();

        var user = await app.Users.FindByNameAsync(SampleAccounts.Office);
        Assert.NotNull(user);

        Assert.True(await app.Users.CheckPasswordAsync(user, SampleAccounts.Password));
        Assert.False(await app.Users.CheckPasswordAsync(user, SampleAccounts.Password + "x"));
    }

    [Fact(DisplayName = "取引先の利用者2人は、別々の得意先に結びついている")]
    public async Task Partner_users_belong_to_different_customers()
    {
        await using var app = new TestApp();
        await app.PrepareDatabaseAsync();

        var partnerA = await app.Users.FindByNameAsync(SampleAccounts.PartnerA);
        var partnerB = await app.Users.FindByNameAsync(SampleAccounts.PartnerB);
        var office = await app.Users.FindByNameAsync(SampleAccounts.Office);

        Assert.NotNull(partnerA?.CustomerId);
        Assert.NotNull(partnerB?.CustomerId);
        Assert.NotEqual(partnerA.CustomerId, partnerB.CustomerId);
        Assert.Null(office?.CustomerId);
    }

    [Fact(DisplayName = "開発の環境でなければ、見本データは入らない(入るのは、役と税率の表だけ)")]
    public async Task Other_environments_get_no_sample_data()
    {
        await using var app = new TestApp(environmentName: "Production");

        var prepared = await app.PrepareDatabaseAsync();

        Assert.False(prepared.SampleDataSeeded);
        await using var db = app.CreateDbContext();
        Assert.Equal(0, await db.Users.CountAsync());
        Assert.Equal(0, await db.Customers.CountAsync());
        Assert.Equal(0, await db.Products.CountAsync());
        Assert.Equal(0, await db.CompanySettings.CountAsync());

        // 税率の表は、見本データではない。法で決まった値なので、開発の環境のほかでも、マイグレーションで入る
        Assert.Equal(2, await db.TaxRates.CountAsync());
        Assert.Equal(UserRole.All.Count, await db.Roles.CountAsync());
        Assert.Null(await app.MasterData.FindCompanyProfileAsync());
    }

    [Fact(DisplayName = "開発の環境でなければ、見本データを入れる部品は断る")]
    public async Task Seeder_refuses_outside_development()
    {
        await using var app = new TestApp(environmentName: "Production");
        await app.PrepareDatabaseAsync();

        var seeder = app.Get<SampleDataSeeder>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => seeder.SeedAsync());
    }
}
