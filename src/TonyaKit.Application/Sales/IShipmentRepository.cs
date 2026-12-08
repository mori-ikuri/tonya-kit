using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>出荷を、読み出して保存する口。</summary>
public interface IShipmentRepository
{
    /// <summary>出荷を、明細つきで読み出す。なければ null。</summary>
    Task<Shipment?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>その受注の、出荷待ちの出荷を読み出す。</summary>
    Task<IReadOnlyList<Shipment>> ListPendingForOrderAsync(
        Guid salesOrderId, CancellationToken cancellationToken = default);

    void Add(Shipment shipment);

    /// <summary>読み出した出荷の版。保存が通ったあとに呼ぶと、保存したあとの新しい版を返す。</summary>
    RowVersion VersionOf(Shipment shipment);
}
