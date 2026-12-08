using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>受注を、画面に出す形で読み出す口。</summary>
public interface ISalesOrderQueries
{
    /// <summary>全部の受注を、新しい順に返す。事務のアプリ用。</summary>
    Task<IReadOnlyList<SalesOrderSummary>> ListAllAsync(CancellationToken cancellationToken = default);

    Task<SalesOrderDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// 出荷を待っている受注(確定・一部出荷)を、明細つきで、古い順(受注日・登録の順)に返す。事務の「出荷の状況」用。
    /// 古い順は、受注残を引き当て直す順と同じ。
    /// </summary>
    Task<IReadOnlyList<OpenSalesOrder>> ListOpenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// その得意先の受注のうち、渡した状態のものだけを、新しい順に返す。取引先の窓口用。
    /// どの状態を見せるかは、呼ぶ側(Application のユースケース)が決める。
    /// </summary>
    Task<IReadOnlyList<PartnerOrder>> ListForCustomerAsync(
        Guid customerId,
        IReadOnlyCollection<SalesOrderStatus> statuses,
        CancellationToken cancellationToken = default);
}
