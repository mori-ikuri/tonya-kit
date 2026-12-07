namespace TonyaKit.Domain.Inventory;

/// <summary>
/// 受け払い。在庫が動いた記録。数量は、増えたときはプラス、減ったときはマイナス(バラの数)。
/// 在庫(<see cref="StockLevel"/>)の数を動かす操作からだけ作られ、あとから直さない・消さない
/// (直すときは、調整の受け払いを足す。DBの側でも、行の書き換えと削除を断っている)。
/// </summary>
public sealed class StockMovement
{
    public const int NoteMaxLength = 200;

    // 保存の仕組みが読み出すときに使う
    private StockMovement()
    {
    }

    internal StockMovement(
        Guid id, Guid stockLevelId, StockMovementType type, int quantity, DateTimeOffset occurredAt, string? note)
    {
        Id = id;
        StockLevelId = stockLevelId;
        Type = type;
        Quantity = quantity;
        OccurredAt = occurredAt.ToUniversalTime();
        Note = note;
    }

    public Guid Id { get; private set; }

    /// <summary>どの在庫(商品 × 倉庫 × 棚)が動いたか。</summary>
    public Guid StockLevelId { get; private set; }

    public StockMovementType Type { get; private set; }

    /// <summary>動いた数(バラ)。増えたときはプラス、減ったときはマイナス。</summary>
    public int Quantity { get; private set; }

    /// <summary>動いた時刻(UTC)。</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>メモ(調整の理由など)。</summary>
    public string? Note { get; private set; }
}
