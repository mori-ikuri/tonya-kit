using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>受注を、読み出して保存する口。</summary>
public interface ISalesOrderRepository
{
    /// <summary>受注を、明細つきで読み出す。なければ null。</summary>
    Task<SalesOrder?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    void Add(SalesOrder order);

    /// <summary>
    /// 読み出した受注の版。保存が通ったあとに呼ぶと、保存したあとの新しい版を返す。
    /// まだ保存していない新しい受注では、意味のない値になる。
    /// </summary>
    RowVersion VersionOf(SalesOrder order);
}
