namespace TonyaKit.Application.Sales;

/// <summary>売上と納品書のユースケース(見るだけ)。売上は、出荷の確定で立つ(<see cref="ShipmentService"/>)。</summary>
public sealed class SaleService(ISaleQueries queries)
{
    /// <summary>出荷の納品書。まだ出荷を確定していなければ null。</summary>
    public Task<DeliveryNote?> FindDeliveryNoteAsync(Guid shipmentId, CancellationToken cancellationToken = default) =>
        queries.FindDeliveryNoteAsync(shipmentId, cancellationToken);
}
