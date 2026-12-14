namespace TonyaKit.Application.OrderIntake;

/// <summary>注文書の取り込みの読み出し(画面の一覧と詳しく)。</summary>
public interface IOrderIntakeQueries
{
    /// <summary>取り込みの一覧(新しい順)。</summary>
    Task<IReadOnlyList<OrderIntakeSummary>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>取り込み1件の中身(下書き・版つき)。無ければ null。</summary>
    Task<OrderIntakeDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default);
}
