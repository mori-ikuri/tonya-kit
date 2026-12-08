using Microsoft.EntityFrameworkCore;
using TonyaKit.Application.Tax;
using TonyaKit.Domain.Tax;

namespace TonyaKit.Infrastructure.Persistence;

internal sealed class TaxRateQueries(IDbContextFactory<TonyaKitDbContext> contextFactory) : ITaxRateQueries
{
    public async Task<TaxRateTable> LoadTableAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        var rates = await db.TaxRates.AsNoTracking().ToListAsync(cancellationToken);
        return new TaxRateTable(rates);
    }
}
