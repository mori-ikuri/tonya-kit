using Microsoft.EntityFrameworkCore;
using TonyaKit.Application.Auth;
using TonyaKit.Infrastructure.Persistence;

namespace TonyaKit.Infrastructure.Auth;

internal sealed class PartnerDirectory(IDbContextFactory<TonyaKitDbContext> contextFactory) : IPartnerDirectory
{
    public async Task<Guid?> FindCustomerIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await db.Users
            .Where(user => user.Id == userId)
            .Select(user => user.CustomerId)
            .SingleOrDefaultAsync(cancellationToken);
    }
}
