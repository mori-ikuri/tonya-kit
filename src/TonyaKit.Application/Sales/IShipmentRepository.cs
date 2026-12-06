using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>出荷を、読み出して保存する口。</summary>
public interface IShipmentRepository
{
    /// <summary>出荷を読み出す。なければ null。</summary>
    Task<Shipment?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    void Add(Shipment shipment);
}
