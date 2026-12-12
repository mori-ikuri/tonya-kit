using TonyaKit.Domain.OrderIntake;

namespace TonyaKit.Application.OrderIntake;

/// <summary>注文書の取り込みの読み書き(作業のまとまりの中で使う)。下書きを作るための、得意先と商品の読み出しも持つ。</summary>
public interface IOrderIntakeRepository
{
    /// <summary>取り込みを読み出す。無ければ null。</summary>
    Task<OrderDocumentIntake?> FindAsync(Guid id, CancellationToken cancellationToken = default);

    void Add(OrderDocumentIntake intake);

    /// <summary>取り込みの、いまの版(読み出したときか、保存したあとの版)。</summary>
    RowVersion VersionOf(OrderDocumentIntake intake);

    /// <summary>得意先の候補を引くための、すべての得意先(コード・名前。コードの順)。</summary>
    Task<IReadOnlyList<IntakeCustomer>> ListCustomersAsync(CancellationToken cancellationToken = default);

    /// <summary>得意先1件(コード・名前)。無ければ null。</summary>
    Task<IntakeCustomer?> FindCustomerAsync(Guid customerId, CancellationToken cancellationToken = default);

    /// <summary>コードか Id が合う商品(コード・名前)。見つからないものは、結果に入らない。</summary>
    Task<IReadOnlyList<IntakeProduct>> ListProductsAsync(
        IReadOnlyCollection<string> codes, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);
}
