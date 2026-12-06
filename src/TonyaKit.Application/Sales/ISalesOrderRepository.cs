using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>受注を、読み出して保存する口。</summary>
public interface ISalesOrderRepository
{
    /// <summary>受注を、明細つきで読み出す。なければ null。</summary>
    Task<SalesOrder?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    void Add(SalesOrder order);
}
