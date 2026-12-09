namespace TonyaKit.Application.Sales;

/// <summary>売上と納品書を、画面に出す形で読み出す口。</summary>
public interface ISaleQueries
{
    /// <summary>全部の売上を、新しい順に返す。事務のアプリ用。</summary>
    Task<IReadOnlyList<SaleSummary>> ListAllAsync(CancellationToken cancellationToken = default);

    /// <summary>売上の中身を返す(明細・元の売上・この売上を指している売上つき)。無ければ null。</summary>
    Task<SaleDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>出荷の納品書を返す。出荷が無いか、まだ確定していない(売上が立っていない)ときは null。</summary>
    Task<DeliveryNote?> FindDeliveryNoteAsync(Guid shipmentId, CancellationToken cancellationToken = default);
}
