namespace TonyaKit.Application.Sales;

/// <summary>売上と納品書のユースケース(見るだけ)。売上は、出荷の確定で立つ(<see cref="ShipmentService"/>)。</summary>
public sealed class SaleService(ISaleQueries queries)
{
    /// <summary>売上の一覧(新しい順。見るだけ。赤黒は期1-3)。</summary>
    public Task<IReadOnlyList<SaleSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        queries.ListAllAsync(cancellationToken);

    /// <summary>出荷の納品書。まだ出荷を確定していなければ null。</summary>
    public Task<DeliveryNote?> FindDeliveryNoteAsync(Guid shipmentId, CancellationToken cancellationToken = default) =>
        queries.FindDeliveryNoteAsync(shipmentId, cancellationToken);
}
