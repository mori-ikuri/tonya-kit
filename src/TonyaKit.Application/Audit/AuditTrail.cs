using System.Text.Json;
using System.Text.Json.Serialization;
using TonyaKit.Domain.Audit;

namespace TonyaKit.Application.Audit;

/// <summary>監査の記録の対象(何に:種類・Id・人が読む番号)。</summary>
public readonly record struct AuditTarget(AuditTargetType Type, Guid Id, string? Number);

/// <summary>監査の記録を、作業のまとまりに足すための助け。</summary>
public static class AuditTrail
{
    // 前と後の中身は、JSON にして持つ。状態などの種類は、数ではなく名前で書く(あとで読みやすいように)
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>
    /// 監査の記録を1件作って、足す。保存は、業務の変更といっしょに、作業のまとまりの SaveChangesAsync で行う。
    /// 前と後には、そのときの中身(記録用に写したもの)を渡す。前の無いとき(新しく作ったとき)は null。
    /// </summary>
    public static void Record(
        this IAuditLogRepository logs,
        Actor actor,
        DateTimeOffset occurredAt,
        AuditTarget target,
        AuditAction action,
        object? before,
        object after)
    {
        ArgumentNullException.ThrowIfNull(logs);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(after);

        logs.Add(AuditLog.Create(
            Guid.CreateVersion7(occurredAt),
            occurredAt,
            actor.UserId,
            actor.Name,
            target.Type,
            target.Id,
            target.Number,
            action,
            ToJson(before),
            ToJson(after)));
    }

    /// <summary>記録用に写した中身を、JSON にする。</summary>
    public static string? ToJson(object? snapshot) =>
        snapshot is null ? null : JsonSerializer.Serialize(snapshot, snapshot.GetType(), JsonOptions);
}
