namespace TonyaKit.Application.Documents;

/// <summary>保存した書類を探す・見る口(読むだけ)。</summary>
public interface IStoredDocumentQueries
{
    /// <summary>
    /// 条件に合う書類を、取引の年月日の順に返す。条件は、それぞれの書類の、いちばん新しい版の項目と比べる(種類は、書類の種類と比べる)。
    /// </summary>
    Task<IReadOnlyList<StoredDocumentSummary>> SearchAsync(
        StoredDocumentSearch search, CancellationToken cancellationToken = default);

    /// <summary>書類と、版の履歴(古い順)。無ければ null。</summary>
    Task<StoredDocumentDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default);
}
