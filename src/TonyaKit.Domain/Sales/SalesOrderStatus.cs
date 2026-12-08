namespace TonyaKit.Domain.Sales;

/// <summary>
/// 受注の状態。下書き → 確定 → 一部出荷 → 出荷済み。
/// 取消は、確定のあと・出荷の前(確定のまま)だけ。
/// </summary>
public enum SalesOrderStatus
{
    /// <summary>下書き。自由に直せる。</summary>
    Draft = 1,

    /// <summary>確定。書き換えられない。出荷を待っている。</summary>
    Confirmed = 2,

    /// <summary>出荷済み。</summary>
    Shipped = 3,

    /// <summary>一部出荷。一部を出荷し、残りを待っている。</summary>
    PartiallyShipped = 4,

    /// <summary>取消。出荷の前に取り消した。</summary>
    Cancelled = 5,
}
