using TonyaKit.Domain.Audit;

namespace TonyaKit.Application.Audit;

/// <summary>
/// 監査の記録を探す条件。どれも省ける。2つ以上を入れると、全部に合う記録を探す。
/// 期間は、日本時間の日付の範囲(両端の日を含む。始まりだけ・終わりだけも可。始まりが終わりより後の範囲は、探さずに断る)。
/// 対象の種類と操作は、その種類・操作だけを探す。だれが(記録に残した名前)と対象の番号は、一部で探す
/// (前後の空白は除く。% や _ や \ も、ふつうの文字として探す。保存した書類の取引先と同じ探し方)。
/// </summary>
public sealed record AuditLogSearch(
    DateOnly? DateFrom = null,
    DateOnly? DateTo = null,
    AuditTargetType? TargetType = null,
    AuditAction? Action = null,
    string? ActorName = null,
    string? TargetNumber = null);

/// <summary>
/// 探して見つかった、監査の記録の1件。前と後は、記録したときの中身(JSON)のまま。
/// 番号の無い対象(会社の設定・保存した書類)は、TargetNumber が null。新しく作った・保存したときは、Before が null。
/// </summary>
public sealed record AuditLogEntry(
    Guid Id,
    DateTimeOffset OccurredAt,
    string ActorName,
    AuditTargetType TargetType,
    string? TargetNumber,
    AuditAction Action,
    string? Before,
    string? After);

/// <summary>
/// 探した結果。条件に合う記録を、新しい順(時刻の新しい順。同じ時刻なら Id の大きい順)に、最大 <see cref="MaxEntries"/> 件。
/// HasMore は、条件に合う記録が、それより多くあったか(画面は、条件をしぼるよう知らせる)。
/// </summary>
public sealed record AuditLogSearchResult(IReadOnlyList<AuditLogEntry> Entries, bool HasMore)
{
    /// <summary>1回に返す記録の数の上限。画面に出して読める数にする。</summary>
    public const int MaxEntries = 200;
}
