using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>受注を、読み出して保存する口。</summary>
public interface ISalesOrderRepository
{
    /// <summary>受注を、明細つきで読み出す。なければ null。</summary>
    Task<SalesOrder?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// 渡した商品に受注残がある、出荷を待っている受注(確定・一部出荷)を、明細つきで、古い順に読み出す
    /// (受注日の順、同じ日なら登録した順)。受注残の引き当て直しに使う。
    /// </summary>
    Task<IReadOnlyList<SalesOrder>> ListWithBackorderAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);

    void Add(SalesOrder order);

    /// <summary>
    /// 読み出した受注の版。保存が通ったあとに呼ぶと、保存したあとの新しい版を返す。
    /// まだ保存していない新しい受注では、意味のない値になる。
    /// </summary>
    RowVersion VersionOf(SalesOrder order);

    /// <summary>
    /// 読み出した受注の版だけを、保存のときに進める(中身は変えない)。
    /// 受注の売上を直す操作(返品・赤黒)で使う。同じ売上を同時に直そうとした2人のうち、
    /// あとから保存した人を「ぶつかった」にし、直したことを、受注の版でも分かるようにする。
    /// </summary>
    void Touch(SalesOrder order);
}
