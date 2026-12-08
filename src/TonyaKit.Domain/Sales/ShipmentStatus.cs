namespace TonyaKit.Domain.Sales;

/// <summary>出荷の状態。出荷待ち → 出荷済み。受注を取り消したときは、出荷待ち → 取消。</summary>
public enum ShipmentStatus
{
    /// <summary>出荷待ち。</summary>
    Pending = 1,

    /// <summary>出荷済み。</summary>
    Shipped = 2,

    /// <summary>取消。受注を取り消したので、出荷しない。</summary>
    Cancelled = 3,
}
