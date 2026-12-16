using TonyaKit.Domain.Billing;

namespace TonyaKit.Application.Billing;

/// <summary>
/// 入金の読み書きと、得意先の売掛の版(作業のまとまりの中で使う)。入金は足すだけで、書き換え・取り消し・削除の口は無い。
/// </summary>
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

    /// <summary>
    /// 得意先の売掛の版を進める(行がまだ無ければ、作って足してから進める)。保存しなければ、進めたことにならない。
    /// 入金の登録と、請求書の取り消し・出し直しが呼ぶ。同じ得意先で、同じ時に、ほかの作業も進めて先に保存していたら、
    /// 保存のときに「ぶつかった」になる。
    /// </summary>
    Task AdvanceReceivableVersionAsync(Guid customerId, CancellationToken cancellationToken = default);

    void Add(CustomerPayment payment);
}
