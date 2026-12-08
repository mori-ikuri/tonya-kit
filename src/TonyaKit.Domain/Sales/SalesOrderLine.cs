namespace TonyaKit.Domain.Sales;

/// <summary>
/// 受注の明細。商品・数量・単価を持つ。
/// 確定のあとは、数量のうち、引き当てた数(引当)・出荷した数(出荷済み)・まだ引き当てていない数(受注残)を持つ。
/// 数量 = 引当 + 出荷済み + 受注残。
/// </summary>
public sealed class SalesOrderLine
{
    // 保存の仕組みが読み出すときに使う
    private SalesOrderLine()
    {
    }

    internal SalesOrderLine(Guid id, int lineNumber, Guid productId, int quantity, decimal unitPrice)
    {
        Id = id;
        LineNumber = lineNumber;
        ProductId = productId;
        Quantity = quantity;
        UnitPrice = unitPrice;
    }

    public Guid Id { get; private set; }

    /// <summary>明細の行の番号。1から始まる。</summary>
    public int LineNumber { get; private set; }

    public Guid ProductId { get; private set; }

    /// <summary>数量。バラ(最小の単位)の整数。</summary>
    public int Quantity { get; private set; }

    /// <summary>単価。バラ1つの税抜の値段。</summary>
    public decimal UnitPrice { get; private set; }

    /// <summary>引当の数。この明細のために在庫を取り置いた数のうち、まだ出荷していない分(バラ)。</summary>
    public int AllocatedQuantity { get; private set; }

    /// <summary>出荷済みの数(バラ)。</summary>
    public int ShippedQuantity { get; private set; }

    /// <summary>受注残の数。在庫が足りず、まだ引き当てていない分(バラ)= 数量 − 引当 − 出荷済み。</summary>
    public int BackorderQuantity => Quantity - AllocatedQuantity - ShippedQuantity;

    /// <summary>受注残から、引き当てる。数は、1以上で、受注残まで(呼ぶ側の <see cref="StockAllocation"/> が守る)。</summary>
    internal void Allocate(int quantity)
    {
        if (quantity < 1 || quantity > BackorderQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "引き当てる数は、1以上で、受注残までです。");
        }

        AllocatedQuantity += quantity;
    }

    /// <summary>引当を、全部戻す(受注残に戻る)。戻した数を返す。</summary>
    internal int ReleaseAllocation()
    {
        var released = AllocatedQuantity;
        AllocatedQuantity = 0;
        return released;
    }

    /// <summary>
    /// 引き当てた分から出荷する(引当 → 出荷済み)。数は、1以上で、引当まで
    /// (呼ぶ側の <see cref="Shipment.Confirm"/> が守る)。
    /// </summary>
    internal void Ship(int quantity)
    {
        if (quantity < 1 || quantity > AllocatedQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "出荷する数は、1以上で、引当までです。");
        }

        AllocatedQuantity -= quantity;
        ShippedQuantity += quantity;
    }
}

/// <summary>明細に入れる中身(商品・数量・単価)。</summary>
public readonly record struct SalesOrderLineInput(Guid ProductId, int Quantity, decimal UnitPrice);
