namespace TonyaKit.Application.MasterData;

/// <summary>マスタのユースケース。選ぶための一覧と、会社名などを返す(マスタの画面は期2)。</summary>
public sealed class MasterDataService(IMasterDataQueries queries)
{
    public Task<IReadOnlyList<CustomerOption>> ListCustomersAsync(CancellationToken cancellationToken = default) =>
        queries.ListCustomersAsync(cancellationToken);

    public Task<IReadOnlyList<ProductOption>> ListProductsAsync(CancellationToken cancellationToken = default) =>
        queries.ListProductsAsync(cancellationToken);

    /// <summary>得意先の納品先(名前の順)。</summary>
    public Task<IReadOnlyList<ShipToOption>> ListShipTosAsync(Guid customerId, CancellationToken cancellationToken = default) =>
        queries.ListShipTosAsync(customerId, cancellationToken);

    /// <summary>
    /// その得意先の受注に、はじめに入れる単価(商品ごと)。
    /// 得意先ごとの単価があればそれ、なければ商品の標準の単価(受注の画面で直せる)。
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, decimal>> GetDefaultUnitPricesAsync(
        Guid customerId, CancellationToken cancellationToken = default)
    {
        var terms = await queries.GetProductTermsAsync(customerId, productIds: null, cancellationToken);
        return terms.ToDictionary(pair => pair.Key, pair => pair.Value.DefaultUnitPrice);
    }

    /// <summary>画面の上に出す会社名など。会社の設定がまだ入っていなければ null。</summary>
    public Task<CompanyProfile?> FindCompanyProfileAsync(CancellationToken cancellationToken = default) =>
        queries.FindCompanyProfileAsync(cancellationToken);
}
