using Microsoft.EntityFrameworkCore;
using TonyaKit.Application;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Infrastructure.Persistence;

internal sealed class SaleQueries(IDbContextFactory<TonyaKitDbContext> contextFactory) : ISaleQueries
{
    public async Task<IReadOnlyList<SaleSummary>> ListAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 主キーは時刻順のUUID(版7)なので、主キーの逆順が、新しい順になる。
        // 出荷を指すのは出荷の売上だけ、元の売上を指すのは返品・赤・黒だけなので、どちらも無いことがある
        return await (
            from sale in db.Sales.AsNoTracking()
            join customer in db.Customers.AsNoTracking() on sale.CustomerId equals customer.Id
            join order in db.SalesOrders.AsNoTracking() on sale.SalesOrderId equals order.Id
            join shipment in db.Shipments.AsNoTracking() on sale.ShipmentId equals (Guid?)shipment.Id into shipments
            from shipment in shipments.DefaultIfEmpty()
            join original in db.Sales.AsNoTracking() on sale.OriginalSaleId equals (Guid?)original.Id into originals
            from original in originals.DefaultIfEmpty()
            orderby sale.Id descending
            select new SaleSummary(
                sale.Id,
                sale.Number,
                sale.Kind,
                sale.SalesDate,
                customer.Name,
                order.Number,
                shipment == null ? null : shipment.Number,
                original == null ? null : original.Number,
                sale.Lines.Sum(line => line.Amount)))
            .ToListAsync(cancellationToken);
    }

    public async Task<SaleDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        var header = await (
            from sale in db.Sales.AsNoTracking()
            join customer in db.Customers.AsNoTracking() on sale.CustomerId equals customer.Id
            join order in db.SalesOrders.AsNoTracking() on sale.SalesOrderId equals order.Id
            join shipment in db.Shipments.AsNoTracking() on sale.ShipmentId equals (Guid?)shipment.Id into shipments
            from shipment in shipments.DefaultIfEmpty()
            where sale.Id == id
            select new
            {
                sale.Id,
                sale.Number,
                sale.Kind,
                sale.SalesDate,
                sale.OriginalSaleId,
                CustomerName = customer.Name,
                sale.SalesOrderId,
                SalesOrderNumber = order.Number,
                SalesOrderVersion = EF.Property<uint>(order, ConfigurationExtensions.VersionPropertyName),
                sale.ShipmentId,
                ShipmentNumber = shipment == null ? null : shipment.Number,
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (header is null)
        {
            return null;
        }

        // 元の売上と、この売上を指している売上(返品・赤・黒)。主キーの順が、立てた順
        var references = await db.Sales.AsNoTracking()
            .Where(sale => sale.Id == header.OriginalSaleId || sale.OriginalSaleId == header.Id)
            .OrderBy(sale => sale.Id)
            .Select(sale => new
            {
                sale.OriginalSaleId,
                Reference = new SaleReference(
                    sale.Id, sale.Number, sale.Kind, sale.SalesDate, sale.Lines.Sum(line => line.Amount)),
            })
            .ToListAsync(cancellationToken);
        var original = references.SingleOrDefault(sale => sale.Reference.Id == header.OriginalSaleId)?.Reference;
        var related = references.Where(sale => sale.OriginalSaleId == header.Id).Select(sale => sale.Reference).ToList();

        // 明細ごとの、返品済みの数(この売上の明細を指している、返品の明細の数の合計。返品の数はマイナスで持つ)
        var returned = await (
            from sale in db.Sales.AsNoTracking()
            from line in sale.Lines
            where sale.OriginalSaleId == header.Id && sale.Kind == SaleKind.Return
            group line by line.OriginalLineId into returnLines
            select new { OriginalLineId = returnLines.Key, Quantity = -returnLines.Sum(line => line.Quantity) })
            .ToDictionaryAsync(line => line.OriginalLineId!.Value, line => line.Quantity, cancellationToken);

        var lines = await (
            from sale in db.Sales.AsNoTracking()
            from line in sale.Lines
            join product in db.Products.AsNoTracking() on line.ProductId equals product.Id
            where sale.Id == header.Id
            orderby line.LineNumber
            select new
            {
                line.Id,
                line.LineNumber,
                product.Code,
                product.Name,
                product.UnitsPerCase,
                line.Quantity,
                line.UnitPrice,
                line.Amount,
                line.TaxCategory,
            })
            .ToListAsync(cancellationToken);

        return new SaleDetail(
            header.Id,
            header.Number,
            header.Kind,
            header.SalesDate,
            header.CustomerName,
            header.SalesOrderId,
            header.SalesOrderNumber,
            new RowVersion(header.SalesOrderVersion),
            header.ShipmentId,
            header.ShipmentNumber,
            original,
            lines.Select(line => new SaleDetailLine(
                    line.Id,
                    line.LineNumber,
                    line.Code,
                    line.Name,
                    line.UnitsPerCase,
                    line.Quantity,
                    line.UnitPrice,
                    line.Amount,
                    line.TaxCategory,
                    returned.GetValueOrDefault(line.Id)))
                .ToList(),
            related);
    }

    public async Task<DeliveryNote?> FindDeliveryNoteAsync(Guid shipmentId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 納品書は、その出荷で立った売上から作る(売上が無ければ、まだ出荷を確定していない)
        var header = await (
            from sale in db.Sales.AsNoTracking()
            join shipment in db.Shipments.AsNoTracking() on sale.ShipmentId equals shipment.Id
            join order in db.SalesOrders.AsNoTracking() on sale.SalesOrderId equals order.Id
            join customer in db.Customers.AsNoTracking() on sale.CustomerId equals customer.Id
            join shipTo in db.ShipTos.AsNoTracking() on order.ShipToId equals shipTo.Id into shipTos
            from shipTo in shipTos.DefaultIfEmpty()
            where sale.ShipmentId == shipmentId
            select new
            {
                SaleId = sale.Id,
                ShipmentNumber = shipment.Number,
                sale.SalesDate,
                OrderNumber = order.Number,
                CustomerName = customer.Name,
                ShipToName = shipTo == null ? null : shipTo.Name,
                ShipToAddress = shipTo == null ? null : shipTo.Address,
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (header is null)
        {
            return null;
        }

        var lines = await (
            from sale in db.Sales.AsNoTracking()
            from line in sale.Lines
            join product in db.Products.AsNoTracking() on line.ProductId equals product.Id
            where sale.Id == header.SaleId
            orderby line.LineNumber
            select new DeliveryNoteLine(product.Code, product.Name, line.Quantity, line.UnitPrice, line.Amount))
            .ToListAsync(cancellationToken);

        // 発行元は、今の会社の設定(会社の設定は1件だけ持つ)
        var issuer = await db.CompanySettings.AsNoTracking()
            .OrderBy(settings => settings.Id)
            .Select(settings => new DeliveryNoteIssuer(settings.CompanyName, settings.Address, settings.Phone))
            .FirstOrDefaultAsync(cancellationToken);

        return new DeliveryNote(
            shipmentId,
            header.ShipmentNumber,
            header.SalesDate,
            header.OrderNumber,
            header.CustomerName,
            header.ShipToName,
            header.ShipToAddress,
            issuer,
            lines);
    }
}
