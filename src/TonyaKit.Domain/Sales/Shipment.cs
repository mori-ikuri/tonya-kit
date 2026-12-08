using TonyaKit.Domain.Inventory;

namespace TonyaKit.Domain.Sales;

/// <summary>
/// 出荷。倉庫から出すこと。状態は「出荷待ち → 出荷済み」。受注を取り消したときは「出荷待ち → 取消」。
/// 明細は、受注の明細ごとに出す数。引き当てた分から作り、出荷待ちのうちは、受注の引当と同じ数にそろえる。
/// 受注1件には、出荷待ちの出荷を1つだけ持つ(引き当てた分が増えたら、その出荷に足す)。
/// 在庫が足りずに残った分(受注残)は、引き当て直したあとに、次の出荷で出す(分けて出荷)。
/// </summary>
public sealed class Shipment
{
    private readonly List<ShipmentLine> _lines = [];

    // 保存の仕組みが読み出すときに使う
    private Shipment()
    {
        Number = null!;
    }

    private Shipment(Guid id, string number, Guid salesOrderId)
    {
        Id = id;
        Number = number;
        SalesOrderId = salesOrderId;
        Status = ShipmentStatus.Pending;
    }

    public Guid Id { get; private set; }

    /// <summary>伝票の番号(例:SH-2701-0001)。主キーとは別に持つ。納品書の番号にも使う。</summary>
    public string Number { get; private set; }

    public Guid SalesOrderId { get; private set; }

    public ShipmentStatus Status { get; private set; }

    /// <summary>出荷日。日本時間の日付。出荷を確定するまでは空。</summary>
    public DateOnly? ShippedOn { get; private set; }

    /// <summary>明細(受注の明細の順)。</summary>
    public IReadOnlyList<ShipmentLine> Lines => _lines;

    /// <summary>
    /// 出荷を待っている受注(確定・一部出荷)の、引き当てた分から、出荷待ちの出荷を作る。
    /// 引き当てた分が無ければ、作らない(受注残だけの受注は、引き当て直すまで出荷を待つ)。
    /// </summary>
    public static Result<Shipment> CreateFor(SalesOrder order, Guid id, string number)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentException.ThrowIfNullOrWhiteSpace(number);

        if (!order.IsOpen)
        {
            return SalesErrors.OrderNotConfirmed;
        }

        var shipment = new Shipment(id, number, order.Id);
        var synced = shipment.SyncWithAllocation(order);
        if (synced.IsFailure)
        {
            return synced.Error;
        }

        return shipment;
    }

    /// <summary>
    /// 出荷待ちの明細を、受注の今の引当にそろえる(引当のある明細だけを、受注の明細の順に)。
    /// 受注残を引き当て直して、引当が増えたときに呼ぶ。中身が変わらなければ、何もしない。
    /// </summary>
    public Result SyncWithAllocation(SalesOrder order)
    {
        ArgumentNullException.ThrowIfNull(order);

        if (order.Id != SalesOrderId)
        {
            return SalesErrors.OrderMismatch;
        }

        var pending = EnsurePending();
        if (pending.IsFailure)
        {
            return pending;
        }

        var allocated = order.Lines
            .Where(line => line.AllocatedQuantity > 0)
            .OrderBy(line => line.LineNumber)
            .Select(line => (line.Id, line.AllocatedQuantity))
            .ToList();
        if (allocated.Count == 0)
        {
            return SalesErrors.NothingToShip;
        }

        if (allocated.SequenceEqual(_lines.Select(line => (line.SalesOrderLineId, line.Quantity))))
        {
            return Result.Success();
        }

        _lines.Clear();
        var lineNumber = 0;
        foreach (var (salesOrderLineId, quantity) in allocated)
        {
            lineNumber++;
            _lines.Add(new ShipmentLine(Guid.CreateVersion7(), lineNumber, salesOrderLineId, quantity));
        }

        return Result.Success();
    }

    /// <summary>
    /// 出荷を確定する:出荷待ち → 出荷済み。出荷日は、確定した時刻の日本時間の日付。
    /// 明細ごとに、受注の明細の引当を出荷済みに移し、在庫の数と引当を同じだけ減らして、出荷の受け払いを残す。
    /// 受注は、全部を出し終えたら出荷済み、残りがあれば一部出荷になる。
    /// 在庫は、渡された順(呼ぶ側が、倉庫のコードの順・棚のコードの順に並べる)に、引当のある在庫から減らす。
    /// 決まりに反していれば、出荷も受注も在庫も変えずに失敗を返す。
    /// </summary>
    public Result Confirm(SalesOrder order, IReadOnlyList<StockLevel> stockLevels, DateTimeOffset shippedAt)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(stockLevels);

        if (order.Id != SalesOrderId)
        {
            return SalesErrors.OrderMismatch;
        }

        var pending = EnsurePending();
        if (pending.IsFailure)
        {
            return pending;
        }

        if (!order.IsOpen)
        {
            return SalesErrors.OrderNotConfirmed;
        }

        if (_lines.Count == 0)
        {
            return SalesErrors.NothingToShip;
        }

        // 何かを変える前に、明細と在庫がそろっているかを確かめる(そろっていないのは、呼ぶ側のまちがい)
        var orderLines = _lines.ToDictionary(
            line => line.Id,
            line => order.Lines.SingleOrDefault(orderLine => orderLine.Id == line.SalesOrderLineId)
                ?? throw new InvalidOperationException("出荷の明細が、受注の明細を指していません。"));
        if (_lines.Any(line => line.Quantity > orderLines[line.Id].AllocatedQuantity))
        {
            throw new InvalidOperationException("出荷の明細が、受注の引当より多くなっています。");
        }

        foreach (var product in _lines.GroupBy(line => orderLines[line.Id].ProductId))
        {
            var held = stockLevels.Where(level => level.ProductId == product.Key).Sum(level => level.AllocatedQuantity);
            if (held < product.Sum(line => line.Quantity))
            {
                throw new InvalidOperationException("出荷する在庫(引当のある在庫)が、渡されていません。");
            }
        }

        foreach (var line in _lines.OrderBy(line => line.LineNumber))
        {
            var orderLine = orderLines[line.Id];
            orderLine.Ship(line.Quantity);

            var remaining = line.Quantity;
            foreach (var level in stockLevels.Where(level => level.ProductId == orderLine.ProductId))
            {
                var quantity = Math.Min(remaining, level.AllocatedQuantity);
                if (quantity <= 0)
                {
                    continue;
                }

                level.ShipAllocated(Guid.CreateVersion7(shippedAt), quantity, shippedAt, $"出荷 {Number}");
                remaining -= quantity;
                if (remaining == 0)
                {
                    break;
                }
            }
        }

        order.UpdateStatusAfterShipment();
        Status = ShipmentStatus.Shipped;
        ShippedOn = JapanCalendar.DateOf(shippedAt);
        return Result.Success();
    }

    /// <summary>
    /// 出荷待ちの出荷を取り消す:出荷待ち → 取消。受注を取り消したときに使う。
    /// 取り消した出荷は、消さずに残す(出荷の番号が抜けた理由が分かるように)。
    /// </summary>
    public Result Cancel()
    {
        var pending = EnsurePending();
        if (pending.IsFailure)
        {
            return pending;
        }

        Status = ShipmentStatus.Cancelled;
        return Result.Success();
    }

    private Result EnsurePending() => Status switch
    {
        ShipmentStatus.Pending => Result.Success(),
        ShipmentStatus.Cancelled => SalesErrors.ShipmentCancelled,
        _ => SalesErrors.AlreadyShipped,
    };
}
