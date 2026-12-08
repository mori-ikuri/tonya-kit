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
                product.Id, product.Code, product.Name, product.TaxCategory, product.UnitPrice))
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

    public async Task<IReadOnlyDictionary<Guid, decimal>> GetUnitPricesAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default)
    {
        if (productIds.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await db.Products.AsNoTracking()
            .Where(product => productIds.Contains(product.Id))
            .ToDictionaryAsync(product => product.Id, product => product.UnitPrice, cancellationToken);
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
