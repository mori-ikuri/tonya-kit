using TonyaKit.Domain;
using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>受注残を引き当て直した受注。Quantity は、いま引き当てた数(バラ)の合計。</summary>
public sealed record ReallocatedOrder(string SalesOrderNumber, int Quantity, string ShipmentNumber);

/// <summary>
/// 受注残の引き当て直し(在庫が増えたときと、取り消しで使える在庫が増えたとき)。
/// 古い受注から順に引き当て、引き当てた受注には、出荷待ちの出荷を用意する。
/// 呼ぶ側の作業のまとまりの中で動き、保存は呼ぶ側が行う(在庫の変化と、1回で保存する)。
/// </summary>
internal sealed class BackorderReallocation(IDocumentNumberSequence numbers)
{
    /// <summary>
    /// 渡した在庫(引当に使う在庫。棚のコードの順)を、その商品に受注残のある受注に、古い順に引き当て直す。
    /// </summary>
    public async Task<IReadOnlyList<ReallocatedOrder>> ReallocateAsync(
        IUnitOfWork unitOfWork,
        IReadOnlyList<StockLevel> stockLevels,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (stockLevels.All(level => level.AvailableQuantity <= 0))
        {
            return [];
        }

        var productIds = stockLevels.Select(level => level.ProductId).Distinct().ToList();
        var orders = await unitOfWork.SalesOrders.ListWithBackorderAsync(productIds, cancellationToken);

        // 引き当てる前の受注残(受注ごと)。引き当てた数を、あとで出す
        var backorders = orders.ToDictionary(order => order.Id, order => BackorderOf(order));
        var reallocated = new List<ReallocatedOrder>();
        foreach (var order in StockAllocation.Reallocate(orders, stockLevels))
        {
            var shipment = await PrepareShipmentAsync(unitOfWork, order, now, cancellationToken);
            reallocated.Add(new ReallocatedOrder(order.Number, backorders[order.Id] - BackorderOf(order), shipment.Number));
        }

        return reallocated;
    }

    /// <summary>
    /// 引き当てた受注に、出荷待ちの出荷を用意する。出荷待ちの出荷がすでにあれば、その明細を今の引当にそろえ
    /// (引き当てた分を、同じ出荷に足す)、無ければ作る。受注1件の出荷待ちは、1つだけにする。
    /// </summary>
    internal async Task<Shipment> PrepareShipmentAsync(
        IUnitOfWork unitOfWork, SalesOrder order, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var pending = await unitOfWork.Shipments.ListPendingForOrderAsync(order.Id, cancellationToken);
        if (pending.Count > 0)
        {
            var synced = pending[0].SyncWithAllocation(order);
            if (synced.IsFailure)
            {
                // 引き当てた受注の、出荷待ちの出荷なので、かならずそろえられる
                throw new InvalidOperationException($"出荷待ちの出荷を、引当にそろえられませんでした({synced.Error.Code})。");
            }

            return pending[0];
        }

        var serial = await numbers.NextAsync(DocumentKind.Shipment, cancellationToken);
        var number = DocumentNumber.Format(DocumentNumber.ShipmentPrefix, JapanCalendar.DateOf(now), serial);
        var created = Shipment.CreateFor(order, Guid.CreateVersion7(now), number);
        if (created.IsFailure)
        {
            // 引き当てた受注(出荷を待っている受注)からは、かならず作れる
            throw new InvalidOperationException($"出荷待ちの出荷を作れませんでした({created.Error.Code})。");
        }

        unitOfWork.Shipments.Add(created.Value);
        return created.Value;
    }

    private static int BackorderOf(SalesOrder order) => order.Lines.Sum(line => line.BackorderQuantity);
}
