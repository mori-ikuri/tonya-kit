using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.MasterData;
using TonyaKit.Infrastructure.Auth;
using TonyaKit.Infrastructure.Persistence;

namespace TonyaKit.Infrastructure.SampleData;

/// <summary>
/// 見本データを入れる。開発の環境でだけ動く。足りない分だけ足し、すでにあるものは書き換えない
/// (同じコードの得意先・商品・倉庫・棚、同じ組み合わせの単価、同じ名前の利用者)。
/// 初めの在庫は、まだ在庫の行が1つも無い商品にだけ入れる(2回目からは、動いた在庫を元に戻さない)。
/// 税率の表は、見本データではない。法で決まった値なので、どの環境でも、マイグレーション InsertStatutoryTaxRates で入る。
/// </summary>
internal sealed class SampleDataSeeder(
    IDbContextFactory<TonyaKitDbContext> contextFactory,
    UserManager<AppUser> userManager,
    IHostEnvironment environment,
    TimeProvider clock)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException("見本データは、開発の環境でだけ入れられます。");
        }

        var customerIds = await SeedMasterDataAsync(cancellationToken);
        await SeedInventoryAsync(cancellationToken);
        await SeedUsersAsync(customerIds);
    }

    private async Task<Dictionary<string, Guid>> SeedMasterDataAsync(CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        if (!await db.CompanySettings.AnyAsync(cancellationToken))
        {
            db.CompanySettings.Add(
                CompanySettings.Create(Guid.CreateVersion7(), SampleDataSet.CompanySettings).Value);
        }

        // 納品先も、いっしょに読み出す(AutoInclude)
        var customers = await db.Customers.ToListAsync(cancellationToken);
        foreach (var sample in SampleDataSet.Customers)
        {
            var customer = customers.SingleOrDefault(candidate => candidate.Code == sample.Code);
            if (customer is null)
            {
                customer = Customer.Create(Guid.CreateVersion7(), sample.ToInput(), Guid.CreateVersion7(), sample.ShipTos[0]).Value;
                AddShipTos(customer, sample.ShipTos.Skip(1));
                db.Customers.Add(customer);
            }
            else
            {
                if (customer.ShipTos.Count == 0)
                {
                    // 期0で作ったDBの得意先には、納品先が無い(納品先は期1で足した)。見本の納品先を足す
                    AddShipTos(customer, sample.ShipTos);
                }

                if (customer.BillingAddress is null)
                {
                    // 期1-2までに作ったDBの得意先には、請求先の住所が無い(請求先の住所は1-3で足した)。見本の住所を入れる
                    var changed = customer.ChangeBillingAddress(sample.BillingAddress);
                    if (changed.IsFailure)
                    {
                        throw new InvalidOperationException($"見本の請求先の住所を入れられません({changed.Error.Code})。");
                    }
                }
            }
        }

        var productCodes = await db.Products.Select(product => product.Code).ToListAsync(cancellationToken);
        foreach (var sample in SampleDataSet.Products.Where(sample => !productCodes.Contains(sample.Code)))
        {
            db.Products.Add(Product.Create(
                Guid.CreateVersion7(), sample.Code, sample.Name, sample.TaxCategory, sample.UnitPrice, sample.UnitsPerCase).Value);
        }

        await db.SaveChangesAsync(cancellationToken);

        // 得意先ごとの単価は、得意先と商品が入ってから足す
        var customerIds = await CustomerIdsAsync(db, cancellationToken);
        var productIds = await ProductIdsAsync(db, cancellationToken);
        var prices = await db.CustomerPrices
            .Select(price => new { price.CustomerId, price.ProductId })
            .ToListAsync(cancellationToken);
        foreach (var sample in SampleDataSet.CustomerPrices)
        {
            var customerId = customerIds[sample.CustomerCode];
            var productId = productIds[sample.ProductCode];
            if (!prices.Any(price => price.CustomerId == customerId && price.ProductId == productId))
            {
                db.CustomerPrices.Add(CustomerPrice.Create(Guid.CreateVersion7(), customerId, productId, sample.UnitPrice).Value);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return customerIds;
    }

    /// <summary>倉庫と棚を入れ、初めの在庫を、調整の受け払いとして入れる(在庫の数と受け払いの合計が一致する)。</summary>
    private async Task SeedInventoryAsync(CancellationToken cancellationToken)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var sample = SampleDataSet.Warehouse;

        // 棚も、いっしょに読み出す(AutoInclude)
        var warehouse = await db.Warehouses.SingleOrDefaultAsync(candidate => candidate.Code == sample.Code, cancellationToken);
        if (warehouse is null)
        {
            warehouse = Warehouse.Create(Guid.CreateVersion7(), sample.Code, sample.Name).Value;
            db.Warehouses.Add(warehouse);
        }

        foreach (var locationCode in sample.LocationCodes.Where(code => warehouse.Locations.All(location => location.Code != code)))
        {
            _ = warehouse.AddLocation(Guid.CreateVersion7(), locationCode).Value;
        }

        var productIds = await ProductIdsAsync(db, cancellationToken);
        var stockedProductIds = await db.StockLevels.Select(level => level.ProductId).Distinct().ToListAsync(cancellationToken);
        var now = clock.GetUtcNow();
        foreach (var product in SampleDataSet.Products.Where(product => !stockedProductIds.Contains(productIds[product.Code])))
        {
            var location = warehouse.Locations.Single(location => location.Code == product.LocationCode);
            var level = StockLevel.Open(Guid.CreateVersion7(now), productIds[product.Code], location);
            _ = level.Record(
                Guid.CreateVersion7(now), StockMovementType.Adjustment, product.InitialStock, now, SampleDataSet.InitialStockNote).Value;
            db.StockLevels.Add(level);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task SeedUsersAsync(Dictionary<string, Guid> customerIds)
    {
        foreach (var sample in SampleDataSet.Users)
        {
            if (await userManager.FindByNameAsync(sample.UserName) is not null)
            {
                continue;
            }

            var user = new AppUser
            {
                Id = Guid.CreateVersion7(),
                UserName = sample.UserName,
                DisplayName = sample.DisplayName,
                CustomerId = sample.CustomerCode is null ? null : customerIds[sample.CustomerCode],
            };

            var created = await userManager.CreateAsync(user, SampleAccounts.Password);
            created.ThrowIfFailed($"見本の利用者「{sample.UserName}」を入れられませんでした。");

            var added = await userManager.AddToRoleAsync(user, sample.Role);
            added.ThrowIfFailed($"見本の利用者「{sample.UserName}」に役を付けられませんでした。");
        }
    }

    private static void AddShipTos(Customer customer, IEnumerable<ShipToInput> shipTos)
    {
        foreach (var shipTo in shipTos)
        {
            _ = customer.AddShipTo(Guid.CreateVersion7(), shipTo).Value;
        }
    }

    private static Task<Dictionary<string, Guid>> CustomerIdsAsync(TonyaKitDbContext db, CancellationToken cancellationToken) =>
        db.Customers
            .Select(customer => new { customer.Code, customer.Id })
            .ToDictionaryAsync(customer => customer.Code, customer => customer.Id, cancellationToken);

    private static Task<Dictionary<string, Guid>> ProductIdsAsync(TonyaKitDbContext db, CancellationToken cancellationToken) =>
        db.Products
            .Select(product => new { product.Code, product.Id })
            .ToDictionaryAsync(product => product.Code, product => product.Id, cancellationToken);
}
