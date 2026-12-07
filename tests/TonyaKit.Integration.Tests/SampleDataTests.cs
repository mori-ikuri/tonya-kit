using Microsoft.EntityFrameworkCore;
using TonyaKit.Domain.Auth;
using TonyaKit.Domain.MasterData;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Integration.Tests;

public sealed class SampleDataTests
{
    [Fact(DisplayName = "開発の環境では、見本データが入る(会社の設定1・得意先3・商品10・利用者5)")]
    public async Task Development_gets_sample_data()
    {
        await using var app = new TestApp();

        var prepared = await app.PrepareDatabaseAsync();

        Assert.True(prepared.SampleDataSeeded);
        await using var db = app.CreateDbContext();
        Assert.Equal(1, await db.CompanySettings.CountAsync());
        Assert.Equal(3, await db.Customers.CountAsync());
        Assert.Equal(10, await db.Products.CountAsync());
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
        Assert.Equal(3, await db.Customers.CountAsync());
        Assert.Equal(10, await db.Products.CountAsync());
        Assert.Equal(5, await db.Users.CountAsync());
        Assert.Equal(5, await db.UserRoles.CountAsync());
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

    [Fact(DisplayName = "開発の環境でなければ、見本データは入らない(役だけ入る)")]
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

        // 税率の表も、見本データで入れる(指示書のとおり)。開発の環境のほかでは、空のまま
        Assert.Equal(0, await db.TaxRates.CountAsync());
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
