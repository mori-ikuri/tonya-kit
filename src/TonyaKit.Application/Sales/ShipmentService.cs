using TonyaKit.Application.Audit;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;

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

    /// <summary>
    /// 出荷を確定する:出荷待ち → 出荷済み。受注も出荷済みになる。出荷日は、今日(日本時間)。
    /// 確定と監査の記録は、1回で保存する。
    /// </summary>
    public async Task<Result> ConfirmAsync(Guid shipmentId, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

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

        var now = clock.GetUtcNow();
        var before = ShipmentSnapshot.Of(shipment);
        var confirmed = shipment.Confirm(order, JapanCalendar.DateOf(now));
        if (confirmed.IsFailure)
        {
            return confirmed;
        }

        unitOfWork.AuditLogs.Record(
            actor,
            now,
            new AuditTarget(AuditTargetType.Shipment, shipment.Id, shipment.Number),
            AuditAction.Confirm,
            before,
            ShipmentSnapshot.Of(shipment));

        return await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
