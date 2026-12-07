namespace TonyaKit.Application.MasterData;

/// <summary>マスタ(得意先・商品・会社の設定)を読み出す口。</summary>
public interface IMasterDataQueries
{
    /// <summary>得意先を、コードの順に返す。</summary>
    Task<IReadOnlyList<CustomerOption>> ListCustomersAsync(CancellationToken cancellationToken = default);

    /// <summary>商品を、コードの順に返す。</summary>
    Task<IReadOnlyList<ProductOption>> ListProductsAsync(CancellationToken cancellationToken = default);

    Task<bool> CustomerExistsAsync(Guid customerId, CancellationToken cancellationToken = default);

    Task<string?> FindCustomerNameAsync(Guid customerId, CancellationToken cancellationToken = default);

    /// <summary>商品の標準の単価を返す。見つからなかった商品は、結果に入らない。</summary>
    Task<IReadOnlyDictionary<Guid, decimal>> GetUnitPricesAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);

    /// <summary>画面の上に出す、会社の設定(会社名)を返す。まだ入っていなければ null。</summary>
    Task<CompanyProfile?> FindCompanyProfileAsync(CancellationToken cancellationToken = default);

    /// <summary>会社の設定の中身を、読み出したときの版つきで返す。まだ入っていなければ null。</summary>
    Task<CompanySettingsDetail?> FindCompanySettingsAsync(CancellationToken cancellationToken = default);
}
