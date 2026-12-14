using TonyaKit.Domain;

namespace TonyaKit.Application.Audit;

/// <summary>
/// 監査の記録を探すユースケース(事務のアプリの「監査の記録」の画面が使う)。読むだけで、記録を直す・消す口は無い。
/// 見る・探すは、役を見ない(事務のアプリに入れる役ならだれでも。仮決め。アプリに入れるかは、ログインと画面が確かめる)。
/// </summary>
public sealed class AuditLogService(IAuditLogQueries queries)
{
    /// <summary>
    /// 条件に合う記録を、新しい順に、最大 <see cref="AuditLogSearchResult.MaxEntries"/> 件探す(期間・対象の種類・操作・だれが・対象の番号。組み合わせられる)。
    /// 期間の始まりが終わりより後なら、探さずに失敗を返す(何も当たらないのではなく、入力のまちがいとして知らせる。保存した書類を探す所と同じ)。
    /// </summary>
    public async Task<Result<AuditLogSearchResult>> SearchAsync(
        AuditLogSearch search, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        if (search is { DateFrom: { } dateFrom, DateTo: { } dateTo } && dateFrom > dateTo)
        {
            return ApplicationErrors.AuditLogSearchDateRangeReversed;
        }

        return await queries.SearchAsync(search, cancellationToken);
    }
}
