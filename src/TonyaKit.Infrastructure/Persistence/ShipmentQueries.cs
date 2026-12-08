using Microsoft.EntityFrameworkCore;
using TonyaKit.Application;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Infrastructure.Persistence;

internal sealed class ShipmentQueries(IDbContextFactory<TonyaKitDbContext> contextFactory) : IShipmentQueries
{
    public async Task<IReadOnlyList<PendingShipment>> ListPendingAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 主キーは時刻順のUUID(版7)なので、主キーの順が、古い順になる
        var shipments = await (
            from shipment in db.Shipments.AsNoTracking()
            join order in db.SalesOrders.AsNoTracking() on shipment.SalesOrderId equals order.Id
            join customer in db.Customers.AsNoTracking() on order.CustomerId equals customer.Id
            where shipment.Status == ShipmentStatus.Pending
            orderby shipment.Id
            select new
            {
                shipment.Id,
                shipment.Number,
                OrderNumber = order.Number,
                order.OrderDate,
                CustomerName = customer.Name,
            })
            .ToListAsync(cancellationToken);

        if (shipments.Count == 0)
        {
            return [];
        }

        var linesByShipment = await LinesAsync(
            db, db.Shipments.Where(shipment => shipment.Status == ShipmentStatus.Pending), cancellationToken);

        return shipments
            .Select(shipment => new PendingShipment(
                shipment.Id,
                shipment.Number,
                shipment.OrderNumber,
                shipment.OrderDate,
                shipment.CustomerName,
                linesByShipment[shipment.Id].ToList()))
            .ToList();
    }

    public async Task<ShipmentDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 出荷の行(版)を、明細より先に読む。明細を読むまでの間に、ほかの人が更新しても、
        // 手元の版は古いほうになるので、この中身で確定しようとすると「ぶつかった」になる(安全な側)
        var header = await (
            from shipment in db.Shipments.AsNoTracking()
            join order in db.SalesOrders.AsNoTracking() on shipment.SalesOrderId equals order.Id
            join customer in db.Customers.AsNoTracking() on order.CustomerId equals customer.Id
            join shipTo in db.ShipTos.AsNoTracking() on order.ShipToId equals shipTo.Id into shipTos
            from shipTo in shipTos.DefaultIfEmpty()
            where shipment.Id == id
            select new
            {
                shipment.Id,
                shipment.Number,
                shipment.Status,
                shipment.ShippedOn,
                OrderNumber = order.Number,
                order.OrderDate,
                CustomerName = customer.Name,
                ShipToName = shipTo == null ? null : shipTo.Name,
                ShipToAddress = shipTo == null ? null : shipTo.Address,
                order.RequestedDeliveryDate,
                Version = EF.Property<uint>(shipment, ConfigurationExtensions.VersionPropertyName),
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (header is null)
        {
            return null;
        }

        var lines = await LinesAsync(db, db.Shipments.Where(shipment => shipment.Id == id), cancellationToken);

        return new ShipmentDetail(
            header.Id,
            header.Number,
            header.Status,
            header.ShippedOn,
            header.OrderNumber,
            header.OrderDate,
            header.CustomerName,
            header.ShipToName,
            header.ShipToAddress,
            header.RequestedDeliveryDate,
            new RowVersion(header.Version),
            lines[header.Id].ToList());
    }

    /// <summary>出荷の明細を、商品つきで、出荷ごと・行の番号の順に読み出す。</summary>
    private static async Task<ILookup<Guid, ShipmentDetailLine>> LinesAsync(
        TonyaKitDbContext db, IQueryable<Shipment> shipments, CancellationToken cancellationToken)
    {
        var lines = await (
            from shipment in shipments.AsNoTracking()
            from line in shipment.Lines
            join orderLine in db.SalesOrderLines.AsNoTracking() on line.SalesOrderLineId equals orderLine.Id
            join product in db.Products.AsNoTracking() on orderLine.ProductId equals product.Id
            orderby line.LineNumber
            select new { ShipmentId = shipment.Id, product.Code, product.Name, line.Quantity })
            .ToListAsync(cancellationToken);

        return lines.ToLookup(
            line => line.ShipmentId,
            line => new ShipmentDetailLine(line.Code, line.Name, line.Quantity));
    }
}
