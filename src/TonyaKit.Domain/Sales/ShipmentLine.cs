namespace TonyaKit.Domain.Sales;

/// <summary>
/// 出荷の明細。受注の明細ごとに、この出荷で出す数(バラ)。
/// 出荷待ちのうちは、受注の明細の引当と同じ数にそろえる(<see cref="Shipment.SyncWithAllocation"/>)。
/// 出荷を確定したら、変えない(何をいくつ出したかの記録になる)。
/// </summary>
public sealed class ShipmentLine
{
    // 保存の仕組みが読み出すときに使う
    private ShipmentLine()
    {
    }

    internal ShipmentLine(Guid id, int lineNumber, Guid salesOrderLineId, int quantity)
    {
        Id = id;
        LineNumber = lineNumber;
        SalesOrderLineId = salesOrderLineId;
        Quantity = quantity;
    }

    public Guid Id { get; private set; }

    /// <summary>行の番号(1から。受注の明細の順に並べる)。</summary>
    public int LineNumber { get; private set; }

    /// <summary>出す受注の明細。商品と単価は、受注の明細のものを使う。</summary>
    public Guid SalesOrderLineId { get; private set; }

    /// <summary>この出荷で出す数(バラ)。1以上。</summary>
    public int Quantity { get; private set; }
}
