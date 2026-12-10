namespace TonyaKit.Domain.Billing;

/// <summary>
/// 請求書に入れた売上(請求書の側から、売上を指す。売上の行には書かない。docs/phase-1.md 1-3 の「始める前に決めること」の4つめの決定)。
/// 請求書を取り消すと「取り消した」の印を付ける。同じ売上は、取り消していない2枚の請求書には入らない(DBの一意の索引でも守る)。
/// </summary>
public sealed class InvoiceSale
{
    // 保存の仕組みが読み出すときに使う
    private InvoiceSale()
    {
    }

    internal InvoiceSale(Guid saleId)
    {
        SaleId = saleId;
    }

    public Guid SaleId { get; private set; }

    /// <summary>請求書を取り消したか(取り消すと、この売上は、別の請求書に入れられる)。</summary>
    public bool IsCancelled { get; private set; }

    internal void Cancel() => IsCancelled = true;
}
