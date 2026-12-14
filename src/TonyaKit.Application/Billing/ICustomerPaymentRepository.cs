using TonyaKit.Domain.Billing;

namespace TonyaKit.Application.Billing;

/// <summary>入金の読み書き(作業のまとまりの中で使う)。入金は足すだけで、書き換え・取り消し・削除の口は無い。</summary>
public interface ICustomerPaymentRepository
{
    /// <summary>
    /// 得意先の売掛のいま(入金を登録するときに確かめるもの):最後の入金の連番(まだ無ければ 0)・繰り越しの残り・
    /// <paramref name="invoiceIds"/> の請求書のうち、その得意先の発行済みの請求書の残り
    /// (ほかの得意先の請求書・取り消した請求書・無い請求書は入らない)。
    /// </summary>
    Task<ReceivableState> LoadReceivableStateAsync(
        Guid customerId, IReadOnlyCollection<Guid> invoiceIds, CancellationToken cancellationToken = default);

    /// <summary>請求書に、入金を消し込んであるか。</summary>
    Task<bool> HasApplicationsAsync(Guid invoiceId, CancellationToken cancellationToken = default);

    void Add(CustomerPayment payment);
}
