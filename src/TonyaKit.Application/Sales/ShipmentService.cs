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

    /// <summary>出荷1件の中身(確かめの画面に出す)。なければ null。</summary>
    public Task<ShipmentDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        queries.FindAsync(id, cancellationToken);

    /// <summary>
    /// 出荷を確定する:出荷待ち → 出荷済み。出荷日は、今日(日本時間)。
    /// 在庫が減り(受け払い:出荷)、引当が減り、受注は一部出荷か出荷済みになる。
    /// 確かめの画面を開いたときの版(version)から変わっていたら(ほかの人が確定した・引当が増えて明細が変わった・
    /// 受注が取り消された)、何も変えずに「ぶつかった」を返す。
    /// 確定・在庫・受注・監査の記録は、1つの作業のまとまりで保存する(全部通るか、何も変わらないか)。
    /// </summary>
    public async Task<Result> ConfirmAsync(
        Guid shipmentId, RowVersion version, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        await using var unitOfWork = unitOfWorkFactory.Begin();

        var shipment = await unitOfWork.Shipments.FindAsync(shipmentId, cancellationToken);
        if (shipment is null)
        {
            return ApplicationErrors.ShipmentNotFound;
        }

        // 見てから押すまでの間に、ほかの人が変えていたら、何も変えない
        if (unitOfWork.Shipments.VersionOf(shipment) != version)
        {
            return ApplicationErrors.Conflict;
        }

        var order = await unitOfWork.SalesOrders.FindAsync(shipment.SalesOrderId, cancellationToken);
        if (order is null)
        {
            return ApplicationErrors.SalesOrderNotFound;
        }

        // 出す商品の在庫(引当のある在庫から減らす)
        var shippedLineIds = shipment.Lines.Select(line => line.SalesOrderLineId).ToHashSet();
        var productIds = order.Lines
            .Where(line => shippedLineIds.Contains(line.Id))
            .Select(line => line.ProductId)
            .Distinct()
            .ToList();
        var stockLevels = await unitOfWork.Stock.ListAllocatableStockAsync(productIds, cancellationToken);

        var now = clock.GetUtcNow();
        var before = ShipmentSnapshot.Of(shipment);
        var confirmed = shipment.Confirm(order, stockLevels, now);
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
