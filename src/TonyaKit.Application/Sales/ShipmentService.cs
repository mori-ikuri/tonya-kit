using TonyaKit.Domain;

namespace TonyaKit.Application.Sales;

/// <summary>出荷のユースケース(倉庫のアプリが使う)。</summary>
public sealed class ShipmentService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IShipmentQueries queries,
    TimeProvider clock)
{
    /// <summary>出荷待ちの一覧(古い順)。</summary>
    public Task<IReadOnlyList<PendingShipment>> ListPendingAsync(CancellationToken cancellationToken = default) =>
        queries.ListPendingAsync(cancellationToken);

    /// <summary>出荷を確定する:出荷待ち → 出荷済み。受注も出荷済みになる。出荷日は、今日(日本時間)。</summary>
    public async Task<Result> ConfirmAsync(Guid shipmentId, CancellationToken cancellationToken = default)
    {
        await using var unitOfWork = unitOfWorkFactory.Begin();

        var shipment = await unitOfWork.Shipments.FindAsync(shipmentId, cancellationToken);
        if (shipment is null)
        {
            return ApplicationErrors.ShipmentNotFound;
        }

        var order = await unitOfWork.SalesOrders.FindAsync(shipment.SalesOrderId, cancellationToken);
        if (order is null)
        {
            return ApplicationErrors.SalesOrderNotFound;
        }

        var confirmed = shipment.Confirm(order, JapanCalendar.DateOf(clock.GetUtcNow()));
        if (confirmed.IsFailure)
        {
            return confirmed;
        }

        return await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
