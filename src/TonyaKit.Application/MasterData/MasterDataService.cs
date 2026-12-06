namespace TonyaKit.Application.MasterData;

/// <summary>マスタのユースケース。期0では、選ぶための一覧と、会社名を返すだけ。</summary>
public sealed class MasterDataService(IMasterDataQueries queries)
{
    public Task<IReadOnlyList<CustomerOption>> ListCustomersAsync(CancellationToken cancellationToken = default) =>
        queries.ListCustomersAsync(cancellationToken);

    public Task<IReadOnlyList<ProductOption>> ListProductsAsync(CancellationToken cancellationToken = default) =>
        queries.ListProductsAsync(cancellationToken);

    /// <summary>画面の上に出す会社名など。会社の設定がまだ入っていなければ null。</summary>
    public Task<CompanyProfile?> FindCompanyProfileAsync(CancellationToken cancellationToken = default) =>
        queries.FindCompanyProfileAsync(cancellationToken);
}
