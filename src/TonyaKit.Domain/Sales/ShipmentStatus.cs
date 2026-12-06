namespace TonyaKit.Domain.Sales;

/// <summary>出荷の状態。出荷待ち → 出荷済み。</summary>
public enum ShipmentStatus
{
    /// <summary>出荷待ち。</summary>
    Pending = 1,

    /// <summary>出荷済み。</summary>
    Shipped = 2,
}
