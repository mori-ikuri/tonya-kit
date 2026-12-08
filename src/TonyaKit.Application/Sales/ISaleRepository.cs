using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>売上を保存する口。売上は、出荷の確定で足すだけ(書き換える操作は無い)。</summary>
public interface ISaleRepository
{
    /// <summary>
    /// 売上の明細に写す、商品のいまの税率の区分(商品の Id ごと)。無い商品は入らない。
    /// </summary>
    Task<IReadOnlyDictionary<Guid, TaxCategory>> GetTaxCategoriesAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);

    void Add(Sale sale);
}
