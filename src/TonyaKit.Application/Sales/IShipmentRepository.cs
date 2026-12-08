using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>出荷を、読み出して保存する口。</summary>
public interface IShipmentRepository
{
    /// <summary>出荷を読み出す。なければ null。</summary>
    Task<Shipment?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>その受注の、出荷待ちの出荷を読み出す。</summary>
    Task<IReadOnlyList<Shipment>> ListPendingForOrderAsync(
        Guid salesOrderId, CancellationToken cancellationToken = default);

    void Add(Shipment shipment);
}
