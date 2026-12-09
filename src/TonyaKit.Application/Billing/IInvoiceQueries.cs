namespace TonyaKit.Application.Billing;

/// <summary>請求の画面に出すものを読み出す口。</summary>
public interface IInvoiceQueries
{
    /// <summary>
    /// 締め請求の得意先ごとの、締めの見込み(得意先のコードの順)。
    /// <paramref name="today"/> までに来た、いちばん新しい締めの日と期間・その締めの日までの、まだ請求していない売上・
    /// その締めの日の、発行済みの請求書。
    /// </summary>
    Task<IReadOnlyList<ClosingTarget>> ListClosingTargetsAsync(DateOnly today, CancellationToken cancellationToken = default);

    /// <summary>都度請求の得意先の、まだ請求していない売上(売上の日・番号の順)。</summary>
    Task<IReadOnlyList<UninvoicedSale>> ListPerSaleTargetsAsync(CancellationToken cancellationToken = default);

    /// <summary>請求書の一覧(新しい順。取り消した請求書も出す)。</summary>
    Task<IReadOnlyList<InvoiceSummary>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>請求書の中身(行・税率ごとの合計・出し直しの履歴)。無ければ null。</summary>
    Task<InvoiceDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default);
}
