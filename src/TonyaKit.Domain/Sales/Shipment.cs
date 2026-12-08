namespace TonyaKit.Domain.Sales;

/// <summary>
/// 出荷。倉庫から出すこと。状態は「出荷待ち → 出荷済み」。受注を取り消したときは「出荷待ち → 取消」。
/// 期0では、受注1件を1回で全部出荷する。だから出荷は明細を持たず、受注の明細をそのまま出す。
/// 分けて出荷する期1-2で、出荷の明細を足す。
/// </summary>
public sealed class Shipment
{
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

    /// <summary>伝票の番号(例:SH-2701-0001)。主キーとは別に持つ。</summary>
    public string Number { get; private set; }

    public Guid SalesOrderId { get; private set; }

    public ShipmentStatus Status { get; private set; }

    /// <summary>出荷日。日本時間の日付。出荷を確定するまでは空。</summary>
    public DateOnly? ShippedOn { get; private set; }

    /// <summary>確定した受注から、出荷待ちの出荷を作る。</summary>
    public static Result<Shipment> CreateFor(SalesOrder order, Guid id, string number)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentException.ThrowIfNullOrWhiteSpace(number);

        if (order.Status != SalesOrderStatus.Confirmed)
        {
            return SalesErrors.OrderNotConfirmed;
        }

        return new Shipment(id, number, order.Id);
    }

    /// <summary>
    /// 出荷を確定する:出荷待ち → 出荷済み。あわせて、受注も出荷済みにする。
    /// 決まりに反していれば、出荷も受注も変えずに失敗を返す。
    /// </summary>
    public Result Confirm(SalesOrder order, DateOnly shippedOn)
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

        var marked = order.MarkShipped();
        if (marked.IsFailure)
        {
            return marked;
        }

        Status = ShipmentStatus.Shipped;
        ShippedOn = shippedOn;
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
