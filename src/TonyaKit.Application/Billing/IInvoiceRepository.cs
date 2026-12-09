using TonyaKit.Domain.Billing;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;
using TonyaKit.Domain.Tax;

namespace TonyaKit.Application.Billing;

/// <summary>請求書の読み書きと、請求書を出すのに読むもの(作業のまとまりの中で使う)。請求書を消す操作は無い。</summary>
public interface IInvoiceRepository
{
    /// <summary>
    /// 請求書の番号の行(1行だけ)。進めて保存すると、番号が採れる。
    /// 同じ時に、ほかの人も進めて先に保存していたら、保存のときに「ぶつかった」になる(欠番も、同じ番号も作らない)。
    /// </summary>
    Task<InvoiceNumberCounter> GetNumberCounterAsync(CancellationToken cancellationToken = default);

    /// <summary>請求書を、行・税率ごとの合計・入れた売上といっしょに読み出す。無ければ null。</summary>
    Task<Invoice?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>得意先と締めの日の、取り消していない締めの請求書があるか。</summary>
    Task<bool> HasIssuedClosingInvoiceAsync(Guid customerId, DateOnly closingDate, CancellationToken cancellationToken = default);

    /// <summary>
    /// 得意先の、まだ請求していない売上(取り消していない請求書に入っていない売上)。売上の日が <paramref name="upTo"/> 以前のもの。
    /// <paramref name="ignoringInvoiceId"/> の請求書に入っている売上は、入っていないものとして扱う
    /// (出し直しで、前の請求書を、同じ作業のまとまりの中で取り消すため)。売上の日・番号の順。
    /// </summary>
    Task<IReadOnlyList<Sale>> ListUninvoicedSalesAsync(
        Guid customerId, DateOnly upTo, Guid? ignoringInvoiceId, CancellationToken cancellationToken = default);

    /// <summary>売上が、取り消していない請求書に入っているか。</summary>
    Task<bool> IsInvoicedAsync(Guid saleId, CancellationToken cancellationToken = default);

    /// <summary>得意先(請求の形・締日・回収の期日・名前・請求先の住所)。無ければ null。</summary>
    Task<Customer?> FindCustomerAsync(Guid customerId, CancellationToken cancellationToken = default);

    /// <summary>商品のコードと名前(請求書の行に写す)。商品の Id ごと。</summary>
    Task<IReadOnlyDictionary<Guid, InvoiceProduct>> GetProductsAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);

    /// <summary>税率の表。</summary>
    Task<TaxRateTable> LoadTaxRatesAsync(CancellationToken cancellationToken = default);

    void Add(Invoice invoice);

    /// <summary>読み出した請求書の版。保存が通ったあとに呼ぶと、保存したあとの新しい版を返す。</summary>
    RowVersion VersionOf(Invoice invoice);
}
