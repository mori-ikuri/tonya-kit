namespace TonyaKit.Domain.Audit;

/// <summary>
/// 監査の記録。だれが・いつ・何に(種類と番号)・何をしたか・前と後の中身(JSON)を持つ。
/// 足すだけで、直さない・消さない(DBの側でも、行の書き換えと削除を断っている)。
/// 記録は、業務の変更と同じ作業のまとまりで書く。
/// </summary>
public sealed class AuditLog
{
    public const int ActorNameMaxLength = 100;

    public const int TargetNumberMaxLength = 50;

    // 保存の仕組みが読み出すときに使う
    private AuditLog()
    {
        ActorName = null!;
    }

    private AuditLog(
        Guid id,
        DateTimeOffset occurredAt,
        Guid actorUserId,
        string actorName,
        AuditTargetType targetType,
        Guid targetId,
        string? targetNumber,
        AuditAction action,
        string? before,
        string? after)
    {
        Id = id;
        OccurredAt = occurredAt;
        ActorUserId = actorUserId;
        ActorName = actorName;
        TargetType = targetType;
        TargetId = targetId;
        TargetNumber = targetNumber;
        Action = action;
        Before = before;
        After = after;
    }

    public Guid Id { get; private set; }

    /// <summary>いつ(UTC)。</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>だれが(利用者の Id)。</summary>
    public Guid ActorUserId { get; private set; }

    /// <summary>だれが(そのときの名前。あとで利用者の名前が変わっても、記録はそのまま)。</summary>
    public string ActorName { get; private set; }

    /// <summary>何に(種類)。</summary>
    public AuditTargetType TargetType { get; private set; }

    /// <summary>何に(対象の Id)。</summary>
    public Guid TargetId { get; private set; }

    /// <summary>何に(伝票の番号など、人が読む番号)。番号の無いもの(会社の設定)は null。</summary>
    public string? TargetNumber { get; private set; }

    /// <summary>何をした。</summary>
    public AuditAction Action { get; private set; }

    /// <summary>前の中身(JSON)。新しく作った・保存したときは null。</summary>
    public string? Before { get; private set; }

    /// <summary>後の中身(JSON)。</summary>
    public string? After { get; private set; }

    /// <summary>
    /// 記録を作る。中身は、プログラムが作るもの(利用者の入力ではない)なので、
    /// 決まりに反していたら、思いがけない失敗(例外)にする。
    /// </summary>
    public static AuditLog Create(
        Guid id,
        DateTimeOffset occurredAt,
        Guid actorUserId,
        string actorName,
        AuditTargetType targetType,
        Guid targetId,
        string? targetNumber,
        AuditAction action,
        string? before,
        string? after)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(actorName.Length, ActorNameMaxLength, nameof(actorName));
        if (targetNumber is not null)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(targetNumber.Length, TargetNumberMaxLength, nameof(targetNumber));
        }

        if (actorUserId == Guid.Empty)
        {
            throw new ArgumentException("だれがしたか(利用者の Id)が要ります。", nameof(actorUserId));
        }

        if (targetId == Guid.Empty)
        {
            throw new ArgumentException("何にしたか(対象の Id)が要ります。", nameof(targetId));
        }

        if (!Enum.IsDefined(targetType))
        {
            throw new ArgumentOutOfRangeException(nameof(targetType), targetType, "知らない対象の種類です。");
        }

        if (!Enum.IsDefined(action))
        {
            throw new ArgumentOutOfRangeException(nameof(action), action, "知らない操作です。");
        }

        if (after is null)
        {
            throw new ArgumentException("後の中身が要ります。", nameof(after));
        }

        return new AuditLog(
            id,
            occurredAt.ToUniversalTime(),
            actorUserId,
            actorName,
            targetType,
            targetId,
            targetNumber,
            action,
            before,
            after);
    }
}
