namespace TonyaKit.Domain.Sales;

/// <summary>受注の状態。下書き → 確定 → 出荷済み。</summary>
public enum SalesOrderStatus
{
    /// <summary>下書き。自由に直せる。</summary>
    Draft = 1,

    /// <summary>確定。書き換えられない。出荷を待っている。</summary>
    Confirmed = 2,

    /// <summary>出荷済み。</summary>
    Shipped = 3,
}
