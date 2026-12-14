namespace TonyaKit.Application.Audit;

/// <summary>監査の記録を探す口(読むだけ。書く口は <see cref="IAuditLogRepository"/>)。</summary>
public interface IAuditLogQueries
{
    /// <summary>
    /// 条件に合う記録を、新しい順(時刻の新しい順。同じ時刻なら Id の大きい順)に、最大 <see cref="AuditLogSearchResult.MaxEntries"/> 件返す。
    /// それより多く合ったときは、新しいほうから上限の数だけを返し、多かったことを HasMore で知らせる。
    /// 範囲の向きは確かめない(呼ぶ側の <see cref="AuditLogService"/> が確かめる)。
    /// </summary>
    Task<AuditLogSearchResult> SearchAsync(AuditLogSearch search, CancellationToken cancellationToken = default);
}
