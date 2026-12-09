using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>
/// 売上を読み出して保存する口。売上は足すだけ(書き換える操作は無い)。
/// 出荷の確定で立て、直すときは、返品か赤黒で、元の売上を指す新しい売上を足す。
/// </summary>
public interface ISaleRepository
{
    /// <summary>売上を、明細つきで読み出す。なければ null。</summary>
    Task<Sale?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>売上を、明細つきで、まとめて読み出す(請求書で、返品・赤・黒の元の売上を読むときに使う)。無い売上は入らない。</summary>
    Task<IReadOnlyList<Sale>> ListAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);

    /// <summary>元の売上を指している売上(返品・赤・黒)を、明細つきで、立てた順に読み出す。</summary>
    Task<IReadOnlyList<Sale>> ListByOriginalAsync(Guid originalSaleId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 売上の明細に写す、商品のいまの税率の区分(商品の Id ごと)。無い商品は入らない。
    /// </summary>
    Task<IReadOnlyDictionary<Guid, TaxCategory>> GetTaxCategoriesAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);

    void Add(Sale sale);
}
