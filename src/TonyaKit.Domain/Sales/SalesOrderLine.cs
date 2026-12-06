namespace TonyaKit.Domain.Sales;

/// <summary>受注の明細。商品・数量・単価を持つ。</summary>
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
}

/// <summary>明細に入れる中身(商品・数量・単価)。</summary>
public readonly record struct SalesOrderLineInput(Guid ProductId, int Quantity, decimal UnitPrice);
