using Microsoft.EntityFrameworkCore;
using TonyaKit.Application;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Infrastructure.Persistence;

internal sealed class SalesOrderQueries(IDbContextFactory<TonyaKitDbContext> contextFactory) : ISalesOrderQueries
{
    public async Task<IReadOnlyList<SalesOrderSummary>> ListAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        return await SummariesOf(db, db.SalesOrders.AsNoTracking()).ToListAsync(cancellationToken);
    }

    public async Task<SalesOrderDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 受注の行(版)を、明細より先に読む。明細を読むまでの間に、ほかの人が更新しても、
        // 手元の版は古いほうになるので、この中身で保存しようとすると「ぶつかった」になる(安全な側)
        var header = await (
            from order in db.SalesOrders.AsNoTracking()
            join customer in db.Customers.AsNoTracking() on order.CustomerId equals customer.Id
            join shipTo in db.ShipTos.AsNoTracking() on order.ShipToId equals shipTo.Id into shipTos
            from shipTo in shipTos.DefaultIfEmpty()
            where order.Id == id
            select new
            {
                order.Id,
                order.Number,
                order.OrderDate,
                order.CustomerId,
                CustomerName = customer.Name,
                order.ShipToId,
                ShipToName = shipTo == null ? null : shipTo.Name,
                order.RequestedDeliveryDate,
                order.Status,

                // 版(xmin)。画面は、これを持っておき、保存や確定のときに返す
                Version = EF.Property<uint>(order, ConfigurationExtensions.VersionPropertyName),
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (header is null)
        {
            return null;
        }

        // 受注残は、出荷を待っている受注(確定・一部出荷)だけが持つ(一覧と同じ決まり)
        var open = header.Status is SalesOrderStatus.Confirmed or SalesOrderStatus.PartiallyShipped;
        var lines = await (
            from order in db.SalesOrders.AsNoTracking()
            where order.Id == id
            from line in order.Lines
            join product in db.Products.AsNoTracking() on line.ProductId equals product.Id
            orderby line.LineNumber
            select new SalesOrderDetailLine(
                line.ProductId,
                product.Code,
                product.Name,
                line.Quantity,
                line.UnitPrice,
                product.UnitsPerCase,
                line.AllocatedQuantity,
                line.ShippedQuantity,
                open ? line.Quantity - line.AllocatedQuantity - line.ShippedQuantity : 0))
            .ToListAsync(cancellationToken);

        return new SalesOrderDetail(
            header.Id,
            header.Number,
            header.OrderDate,
            header.CustomerId,
            header.CustomerName,
            header.ShipToId,
            header.ShipToName,
            header.RequestedDeliveryDate,
            header.Status,
            new RowVersion(header.Version),
            lines);
    }

    public async Task<IReadOnlyList<OpenSalesOrder>> ListOpenAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 古い順(受注日・登録の順)。受注残を引き当て直す順と同じ
        var orders = await (
            from order in db.SalesOrders.AsNoTracking()
            join customer in db.Customers.AsNoTracking() on order.CustomerId equals customer.Id
            where order.Status == SalesOrderStatus.Confirmed || order.Status == SalesOrderStatus.PartiallyShipped
            orderby order.OrderDate, order.Id
            select new { order.Id, order.Number, order.OrderDate, CustomerName = customer.Name, order.Status })
            .ToListAsync(cancellationToken);

        if (orders.Count == 0)
        {
            return [];
        }

        var lines = await (
            from order in db.SalesOrders.AsNoTracking()
            where order.Status == SalesOrderStatus.Confirmed || order.Status == SalesOrderStatus.PartiallyShipped
            from line in order.Lines
            join product in db.Products.AsNoTracking() on line.ProductId equals product.Id
            orderby line.LineNumber
            select new
            {
                OrderId = order.Id,
                Line = new OpenSalesOrderLine(
                    product.Code,
                    product.Name,
                    line.Quantity,
                    line.AllocatedQuantity,
                    line.ShippedQuantity,
                    line.Quantity - line.AllocatedQuantity - line.ShippedQuantity),
            })
            .ToListAsync(cancellationToken);

        var linesByOrder = lines.ToLookup(line => line.OrderId, line => line.Line);

        return orders
            .Select(order => new OpenSalesOrder(
                order.Id,
                order.Number,
                order.OrderDate,
                order.CustomerName,
                order.Status,
                linesByOrder[order.Id].ToList()))
            .ToList();
    }

    public async Task<IReadOnlyList<PartnerOrder>> ListForCustomerAsync(
        Guid customerId,
        IReadOnlyCollection<SalesOrderStatus> statuses,
        CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 得意先と状態の絞り込みは、受注と明細の、どちらの読み出しにも付ける
        var orders = await db.SalesOrders.AsNoTracking()
            .Where(order => order.CustomerId == customerId && statuses.Contains(order.Status))
            .OrderByDescending(order => order.Id)
            .Select(order => new { order.Id, order.Number, order.OrderDate, order.Status })
            .ToListAsync(cancellationToken);

        var lines = await (
            from order in db.SalesOrders.AsNoTracking()
            where order.CustomerId == customerId && statuses.Contains(order.Status)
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

    /// <summary>
    /// 受注の一覧の1行の形(得意先の名前・明細の数・数量の合計・受注残)に組み立てる。1つの文になる。
    /// 新しい順(主キーは時刻順のUUID(版7)なので、主キーの逆順が、新しい順になる)。
    /// 受注の一覧と、ホームの今日の受注(<see cref="HomeQueries"/>)で、同じ形を使う。絞り込みは、渡す受注の側でする。
    /// </summary>
    internal static IQueryable<SalesOrderSummary> SummariesOf(TonyaKitDbContext db, IQueryable<SalesOrder> orders) =>
        from order in orders
        join customer in db.Customers.AsNoTracking() on order.CustomerId equals customer.Id
        orderby order.Id descending
        select new SalesOrderSummary(
            order.Id,
            order.Number,
            order.OrderDate,
            customer.Name,
            order.Status,
            order.Lines.Count,
            order.Lines.Sum(line => line.Quantity),

            // 受注残は、出荷を待っている受注(確定・一部出荷)だけが持つ
            order.Status == SalesOrderStatus.Confirmed || order.Status == SalesOrderStatus.PartiallyShipped
                ? order.Lines.Sum(line => line.Quantity - line.AllocatedQuantity - line.ShippedQuantity)
                : 0);
}
