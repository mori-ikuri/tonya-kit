using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Tax;
using TonyaKit.Infrastructure.Auth;
using TonyaKit.Infrastructure.Persistence;

namespace TonyaKit.Infrastructure.SampleData;

/// <summary>
/// 見本データを入れる。開発の環境でだけ動く。
/// すでにあるもの(同じコードの得意先・商品、同じ名前の利用者)は、そのままにする。
/// </summary>
internal sealed class SampleDataSeeder(
    IDbContextFactory<TonyaKitDbContext> contextFactory,
    UserManager<AppUser> userManager,
    IHostEnvironment environment)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException("見本データは、開発の環境でだけ入れられます。");
        }

        var customerIds = await SeedMasterDataAsync(cancellationToken);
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

        var customerCodes = await db.Customers.Select(customer => customer.Code).ToListAsync(cancellationToken);
        foreach (var sample in SampleDataSet.Customers.Where(sample => !customerCodes.Contains(sample.Code)))
        {
            db.Customers.Add(
                Customer.Create(Guid.CreateVersion7(), sample.ToInput(), Guid.CreateVersion7(), sample.ShipTo).Value);
        }

        var productCodes = await db.Products.Select(product => product.Code).ToListAsync(cancellationToken);
        foreach (var sample in SampleDataSet.Products.Where(sample => !productCodes.Contains(sample.Code)))
        {
            db.Products.Add(Product.Create(
                Guid.CreateVersion7(), sample.Code, sample.Name, sample.TaxCategory, sample.UnitPrice, sample.UnitsPerCase).Value);
        }

        var taxRates = await db.TaxRates
            .Select(rate => new { rate.TaxCategory, rate.EffectiveFrom })
            .ToListAsync(cancellationToken);
        foreach (var sample in SampleDataSet.TaxRates.Where(sample =>
                     !taxRates.Any(rate => rate.TaxCategory == sample.TaxCategory && rate.EffectiveFrom == sample.EffectiveFrom)))
        {
            db.TaxRates.Add(
                TaxRate.Create(Guid.CreateVersion7(), sample.TaxCategory, sample.EffectiveFrom, sample.Percent).Value);
        }

        await db.SaveChangesAsync(cancellationToken);

        return await db.Customers.ToDictionaryAsync(customer => customer.Code, customer => customer.Id, cancellationToken);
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
}
