using Microsoft.EntityFrameworkCore;
using TonyaKit.Application;
using TonyaKit.Application.OrderIntake;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Infrastructure.Persistence;

internal sealed class OrderIntakeQueries(IDbContextFactory<TonyaKitDbContext> contextFactory) : IOrderIntakeQueries
{
    public async Task<IReadOnlyList<OrderIntakeSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 1つの文で読む(取り込み・作った受注・その得意先)。主キーは時刻順のUUID(版7)なので、同じ時刻なら主キーの逆順
        var rows = await (
                from intake in db.OrderDocumentIntakes.AsNoTracking()
                join order in db.SalesOrders.AsNoTracking().IgnoreAutoIncludes()
                    on intake.SalesOrderId equals (Guid?)order.Id into orders
                from order in orders.DefaultIfEmpty()
                orderby intake.ReadAt descending, intake.Id descending
                select new
                {
                    intake.Id,
                    intake.ReadAt,
                    intake.FileName,
                    intake.Status,
                    intake.Draft,
                    intake.SalesOrderId,
                    SalesOrderNumber = order == null ? null : order.Number,
                    OrderCustomerName = order == null
                        ? null
                        : db.Customers.Where(customer => customer.Id == order.CustomerId).Select(customer => customer.Name).FirstOrDefault(),
                })
            .ToListAsync(cancellationToken);

        // 得意先は、確定したものは受注の得意先、まだのものは下書きの得意先の候補
        return rows
            .Select(row => new OrderIntakeSummary(
                row.Id,
                row.ReadAt,
                row.FileName,
                row.Status,
                row.OrderCustomerName ?? row.Draft.Customer?.Name,
                row.SalesOrderId,
                row.SalesOrderNumber))
            .ToList();
    }

    public async Task<OrderIntakeDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 取り込みの行と、作った受注の番号を、1つの文で読む(下書きと直した所は、取り込みの行の jsonb の列)
        var row = await (
                from intake in db.OrderDocumentIntakes.AsNoTracking()
                join order in db.SalesOrders.AsNoTracking().IgnoreAutoIncludes()
                    on intake.SalesOrderId equals (Guid?)order.Id into orders
                from order in orders.DefaultIfEmpty()
                where intake.Id == id
                select new
                {
                    Intake = intake,
                    SalesOrderNumber = order == null ? null : order.Number,

                    // 版(xmin)。画面は、これを持っておき、確定のときに返す
                    Version = EF.Property<uint>(intake, ConfigurationExtensions.VersionPropertyName),
                })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var found = row.Intake;
        return new OrderIntakeDetail(
            found.Id,
            found.Status,
            found.FileName,
            found.ContentType,
            found.Sha256,
            found.Size,
            found.ReaderName,
            found.Draft,
            found.ReadByName,
            found.ReadAt,
            found.ConfirmedByName,
            found.ConfirmedAt,
            found.SalesOrderId,
            row.SalesOrderNumber,
            found.StoredDocumentId,
            found.Amendments ?? [],
            new RowVersion(row.Version));
    }
}
