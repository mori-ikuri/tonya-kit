using Microsoft.EntityFrameworkCore;
using TonyaKit.Application.Audit;
using TonyaKit.Domain;

namespace TonyaKit.Infrastructure.Persistence;

internal sealed class AuditLogQueries(IDbContextFactory<TonyaKitDbContext> contextFactory) : IAuditLogQueries
{
    public async Task<AuditLogSearchResult> SearchAsync(AuditLogSearch search, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(search);

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var logs = db.AuditLogs.AsNoTracking();

        // 期間は、日本時間の日付の範囲(両端の日を含む):始まりの日の0時ちょうど(日本時間)から、終わりの日の次の日の0時ちょうどの手前まで。
        // 保存した時刻(UTC)のまま比べる(時刻の索引を使える)。
        // 0001年1月1日から・9999年12月31日までは、その境目を UTC で表せないが、それより前・後の記録は無いので、比べずに済ませる
        if (search.DateFrom is { } dateFrom && dateFrom > DateOnly.MinValue)
        {
            var start = JapanCalendar.StartOf(dateFrom);
            logs = logs.Where(log => log.OccurredAt >= start);
        }

        if (search.DateTo is { } dateTo && dateTo < DateOnly.MaxValue)
        {
            var end = JapanCalendar.StartOf(dateTo.AddDays(1));
            logs = logs.Where(log => log.OccurredAt < end);
        }

        if (search.TargetType is { } targetType)
        {
            logs = logs.Where(log => log.TargetType == targetType);
        }

        if (search.Action is { } action)
        {
            logs = logs.Where(log => log.Action == action);
        }

        // だれがと対象の番号は、一部で探す(% や _ や \ も、ふつうの文字として探す。保存した書類の取引先と同じ書き方)。
        // 英字の大文字と小文字は区別する(PostgreSQL の LIKE。保存した書類の取引先と同じ。画面の説明にも書いてある)。
        // 番号の無い記録(会社の設定・保存した書類)は、番号で探したときは当たらない
        if (!string.IsNullOrWhiteSpace(search.ActorName))
        {
            var actorName = search.ActorName.Trim();
            logs = logs.Where(log => log.ActorName.Contains(actorName));
        }

        if (!string.IsNullOrWhiteSpace(search.TargetNumber))
        {
            var targetNumber = search.TargetNumber.Trim();
            logs = logs.Where(log => log.TargetNumber != null && log.TargetNumber.Contains(targetNumber));
        }

        // 1つの文で読む(1つの文なので、同じ時点の中身になる。トランザクションは要らない)。
        // 上限より1件多く読み、上限より多く合ったかを知る。主キーは時刻順のUUID(版7)なので、同じ時刻なら主キーの逆順
        var found = await logs
            .OrderByDescending(log => log.OccurredAt)
            .ThenByDescending(log => log.Id)
            .Take(AuditLogSearchResult.MaxEntries + 1)
            .Select(log => new AuditLogEntry(
                log.Id,
                log.OccurredAt,
                log.ActorName,
                log.TargetType,
                log.TargetNumber,
                log.Action,
                log.Before,
                log.After))
            .ToListAsync(cancellationToken);

        return new AuditLogSearchResult(
            found.Take(AuditLogSearchResult.MaxEntries).ToList(),
            found.Count > AuditLogSearchResult.MaxEntries);
    }
}
