using TonyaKit.Domain.Audit;

namespace TonyaKit.Application.Audit;

/// <summary>
/// 監査の記録を書く口。足すだけで、直す・消す口は作らない。
/// 作業のまとまり(<see cref="IUnitOfWork"/>)から使い、業務の変更と同じ保存で書く
/// (業務の変更だけが通って、記録が残らない形を作らない)。
/// </summary>
public interface IAuditLogRepository
{
    void Add(AuditLog log);
}
