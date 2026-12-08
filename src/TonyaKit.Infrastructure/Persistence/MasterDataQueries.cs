using Microsoft.EntityFrameworkCore;
using TonyaKit.Application;
using TonyaKit.Application.MasterData;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Infrastructure.Persistence;

internal sealed class MasterDataQueries(IDbContextFactory<TonyaKitDbContext> contextFactory) : IMasterDataQueries
{
    public async Task<IReadOnlyList<CustomerOption>> ListCustomersAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await db.Customers.AsNoTracking()
            .OrderBy(customer => customer.Code)
            .Select(customer => new CustomerOption(customer.Id, customer.Code, customer.Name))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ProductOption>> ListProductsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await db.Products.AsNoTracking()
            .OrderBy(product => product.Code)
            .Select(product => new ProductOption(
                product.Id, product.Code, product.Name, product.TaxCategory, product.UnitPrice, product.UnitsPerCase))
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> CustomerExistsAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await db.Customers.AnyAsync(customer => customer.Id == customerId, cancellationToken);
    }

    public async Task<string?> FindCustomerNameAsync(Guid customerId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await db.Customers.AsNoTracking()
            .Where(customer => customer.Id == customerId)
            .Select(customer => customer.Name)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ShipToOption>> ListShipTosAsync(
        Guid customerId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 名前が同じでも並びがゆれないように、Id でも並べる
        return await db.ShipTos.AsNoTracking()
            .Where(shipTo => shipTo.CustomerId == customerId)
            .OrderBy(shipTo => shipTo.Name)
            .ThenBy(shipTo => shipTo.Id)
            .Select(shipTo => new ShipToOption(shipTo.Id, shipTo.Name, shipTo.Address))
            .ToListAsync(cancellationToken);
    }

    public async Task<Guid?> FindShipToCustomerIdAsync(Guid shipToId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await db.ShipTos.AsNoTracking()
            .Where(shipTo => shipTo.Id == shipToId)
            .Select(shipTo => (Guid?)shipTo.CustomerId)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<Guid, ProductTerms>> GetProductTermsAsync(
        Guid customerId, IReadOnlyCollection<Guid>? productIds, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        var products = db.Products.AsNoTracking();
        if (productIds is not null)
        {
            products = products.Where(product => productIds.Contains(product.Id));
        }

        // 得意先ごとの単価は、得意先と商品の組み合わせごとに1つだけ(一意の索引)なので、多くても1つ
        return await (
            from product in products
            join price in db.CustomerPrices.AsNoTracking().Where(price => price.CustomerId == customerId)
                on product.Id equals price.ProductId into prices
            from price in prices.DefaultIfEmpty()
            select new
            {
                product.Id,
                product.UnitPrice,
                CustomerUnitPrice = price == null ? (decimal?)null : price.UnitPrice,
                product.UnitsPerCase,
            })
            .ToDictionaryAsync(
                product => product.Id,
                product => new ProductTerms(product.UnitPrice, product.CustomerUnitPrice, product.UnitsPerCase),
                cancellationToken);
    }

    public async Task<CompanyProfile?> FindCompanyProfileAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 会社の設定は1件だけ持つ
        return await db.CompanySettings.AsNoTracking()
            .OrderBy(settings => settings.Id)
            .Select(settings => new CompanyProfile(settings.CompanyName))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<CompanySettingsDetail?> FindCompanySettingsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        var settings = await db.CompanySettings.AsNoTracking()
            .OrderBy(settings => settings.Id)
            .Select(settings => new
            {
                settings.CompanyName,
                settings.Address,
                settings.Phone,
                settings.RegistrationNumber,
                settings.RoundingMode,

                // 版(xmin)。画面は、これを持っておき、保存のときに返す
                Version = EF.Property<uint>(settings, ConfigurationExtensions.VersionPropertyName),
            })
            .FirstOrDefaultAsync(cancellationToken);

        return settings is null
            ? null
            : new CompanySettingsDetail(
                settings.CompanyName,
                settings.Address,
                settings.Phone,
                settings.RegistrationNumber,
                settings.RoundingMode,
                new RowVersion(settings.Version));
    }
}
