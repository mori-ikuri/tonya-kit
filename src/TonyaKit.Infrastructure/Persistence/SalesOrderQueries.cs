using Microsoft.EntityFrameworkCore;
using TonyaKit.Application.Sales;

namespace TonyaKit.Infrastructure.Persistence;

internal sealed class SalesOrderQueries(IDbContextFactory<TonyaKitDbContext> contextFactory) : ISalesOrderQueries
{
    public async Task<IReadOnlyList<SalesOrderSummary>> ListAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 主キーは時刻順のUUID(版7)なので、主キーの逆順が、新しい順になる
        return await (
            from order in db.SalesOrders.AsNoTracking()
            join customer in db.Customers.AsNoTracking() on order.CustomerId equals customer.Id
            orderby order.Id descending
            select new SalesOrderSummary(
                order.Id,
                order.Number,
                order.OrderDate,
                customer.Name,
                order.Status,
                order.Lines.Count,
                order.Lines.Sum(line => line.Quantity)))
            .ToListAsync(cancellationToken);
    }

    public async Task<SalesOrderDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        var header = await (
            from order in db.SalesOrders.AsNoTracking()
            join customer in db.Customers.AsNoTracking() on order.CustomerId equals customer.Id
            where order.Id == id
            select new
            {
                order.Id,
                order.Number,
                order.OrderDate,
                order.CustomerId,
                CustomerName = customer.Name,
                order.Status,
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (header is null)
        {
            return null;
        }

        var lines = await (
            from order in db.SalesOrders.AsNoTracking()
            where order.Id == id
            from line in order.Lines
            join product in db.Products.AsNoTracking() on line.ProductId equals product.Id
            orderby line.LineNumber
            select new SalesOrderDetailLine(line.ProductId, product.Code, product.Name, line.Quantity, line.UnitPrice))
            .ToListAsync(cancellationToken);

        return new SalesOrderDetail(
            header.Id, header.Number, header.OrderDate, header.CustomerId, header.CustomerName, header.Status, lines);
    }

    public async Task<IReadOnlyList<PartnerOrder>> ListForCustomerAsync(
        Guid customerId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        var orders = await db.SalesOrders.AsNoTracking()
            .Where(order => order.CustomerId == customerId)
            .OrderByDescending(order => order.Id)
            .Select(order => new { order.Id, order.Number, order.OrderDate, order.Status })
            .ToListAsync(cancellationToken);

        var lines = await (
            from order in db.SalesOrders.AsNoTracking()
            where order.CustomerId == customerId
            from line in order.Lines
            join product in db.Products.AsNoTracking() on line.ProductId equals product.Id
            orderby line.LineNumber
            select new { OrderId = order.Id, ProductName = product.Name, line.Quantity })
            .ToListAsync(cancellationToken);

        var linesByOrder = lines.ToLookup(line => line.OrderId);

        return orders
            .Select(order => new PartnerOrder(
                order.Number,
                order.OrderDate,
                order.Status,
                linesByOrder[order.Id].Select(line => new PartnerOrderLine(line.ProductName, line.Quantity)).ToList()))
            .ToList();
    }
}
