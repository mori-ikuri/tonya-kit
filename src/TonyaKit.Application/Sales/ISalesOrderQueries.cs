using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>受注を、画面に出す形で読み出す口。</summary>
public interface ISalesOrderQueries
{
    /// <summary>全部の受注を、新しい順に返す。事務のアプリ用。</summary>
    Task<IReadOnlyList<SalesOrderSummary>> ListAllAsync(CancellationToken cancellationToken = default);

    Task<SalesOrderDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// その得意先の受注のうち、渡した状態のものだけを、新しい順に返す。取引先の窓口用。
    /// どの状態を見せるかは、呼ぶ側(Application のユースケース)が決める。
    /// </summary>
    Task<IReadOnlyList<PartnerOrder>> ListForCustomerAsync(
        Guid customerId,
        IReadOnlyCollection<SalesOrderStatus> statuses,
        CancellationToken cancellationToken = default);
}
