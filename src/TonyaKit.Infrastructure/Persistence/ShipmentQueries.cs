using Microsoft.EntityFrameworkCore;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.Sales;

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
                OrderId = order.Id,
                OrderNumber = order.Number,
                order.OrderDate,
                CustomerName = customer.Name,
            })
            .ToListAsync(cancellationToken);

        if (shipments.Count == 0)
        {
            return [];
        }

        // 期0では、出荷は明細を持たない。受注の明細を、そのまま出荷するものとして出す
        var orderIds = shipments.Select(shipment => shipment.OrderId).ToList();
        var lines = await (
            from order in db.SalesOrders.AsNoTracking()
            where orderIds.Contains(order.Id)
            from line in order.Lines
            join product in db.Products.AsNoTracking() on line.ProductId equals product.Id
            orderby line.LineNumber
            select new { OrderId = order.Id, product.Code, product.Name, line.Quantity })
            .ToListAsync(cancellationToken);

        var linesByOrder = lines.ToLookup(line => line.OrderId);

        return shipments
            .Select(shipment => new PendingShipment(
                shipment.Id,
                shipment.Number,
                shipment.OrderNumber,
                shipment.OrderDate,
                shipment.CustomerName,
                linesByOrder[shipment.OrderId]
                    .Select(line => new ShipmentLine(line.Code, line.Name, line.Quantity))
                    .ToList()))
            .ToList();
    }
}
