namespace TonyaKit.Domain.Inventory;

/// <summary>
/// 在庫。商品・倉庫・棚ごとの数(バラ)。
/// 数は、受け払いを記録する操作(<see cref="Record"/>)でだけ動き、そのたびに同じ数の受け払いができる。
/// だから、在庫の数は、いつも受け払いの合計と一致する。
/// 引当の数も持つ(使える在庫 = 在庫 − 引当)。引当は、受注の明細の引当と同じだけ動かすので、
/// <see cref="Sales.StockAllocation"/> からだけ動かす。引当の数は、0から在庫の数までにとどまる。
/// </summary>
public sealed class StockLevel
{
    private readonly List<StockMovement> _movements = [];

    // 保存の仕組みが読み出すときに使う
    private StockLevel()
    {
    }

    private StockLevel(Guid id, Guid productId, Guid warehouseId, Guid locationId)
    {
        Id = id;
        ProductId = productId;
        WarehouseId = warehouseId;
        LocationId = locationId;
    }

    public Guid Id { get; private set; }

    public Guid ProductId { get; private set; }

    public Guid WarehouseId { get; private set; }

    public Guid LocationId { get; private set; }

    /// <summary>在庫の数(バラ)。受け払いの合計と一致する。</summary>
    public int Quantity { get; private set; }

    /// <summary>引当の数(受注のために取り置いた数)。</summary>
    public int AllocatedQuantity { get; private set; }

    /// <summary>使える在庫(在庫 − 引当)。</summary>
    public int AvailableQuantity => Quantity - AllocatedQuantity;

    // 保存の仕組みが使う:この在庫を読み出してから記録した受け払い(保存すると、DBに足される)
    private IReadOnlyCollection<StockMovement> Movements => _movements;

    /// <summary>商品の、ある棚の在庫を、0から始める。</summary>
    public static StockLevel Open(Guid id, Guid productId, Location location)
    {
        ArgumentNullException.ThrowIfNull(location);
        if (productId == Guid.Empty)
        {
            throw new ArgumentException("商品を渡してください。", nameof(productId));
        }

        return new StockLevel(id, productId, location.WarehouseId, location.Id);
    }

    /// <summary>
    /// 受け払いを記録し、在庫の数を、その分だけ動かす。数量は、増えるときはプラス、減るときはマイナス。
    /// 出荷は減るだけ、返品は増えるだけ、調整はどちらもある。在庫の数は、0より少なくできない。
    /// </summary>
    public Result<StockMovement> Record(
        Guid movementId, StockMovementType type, int quantity, DateTimeOffset occurredAt, string? note = null)
    {
        if (!Enum.IsDefined(type))
        {
            return InventoryErrors.InvalidMovementType;
        }

        if (quantity == 0)
        {
            return InventoryErrors.ZeroQuantity;
        }

        if (type == StockMovementType.Shipment && quantity > 0)
        {
            return InventoryErrors.ShipmentMustDecrease;
        }

        if (type == StockMovementType.Return && quantity < 0)
        {
            return InventoryErrors.ReturnMustIncrease;
        }

        var next = (long)Quantity + quantity;
        if (next < 0)
        {
            return InventoryErrors.InsufficientStock;
        }

        // 引き当てた分は、受注のために取り置いてあるので、減らせない(引当を戻してから減らす)
        if (next < AllocatedQuantity)
        {
            return InventoryErrors.BelowAllocated;
        }

        if (next > int.MaxValue)
        {
            return InventoryErrors.TooMuchStock;
        }

        var trimmedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (trimmedNote is { Length: > StockMovement.NoteMaxLength })
        {
            return InventoryErrors.NoteTooLong;
        }

        var movement = new StockMovement(movementId, Id, type, quantity, occurredAt, trimmedNote);
        _movements.Add(movement);
        Quantity = (int)next;
        return movement;
    }

    /// <summary>引き当てる:使える在庫の範囲で、引当の数を増やす。数は、1以上で、使える在庫まで。</summary>
    internal void Allocate(int quantity)
    {
        if (quantity < 1 || quantity > AvailableQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "引き当てる数は、1以上で、使える在庫までです。");
        }

        AllocatedQuantity += quantity;
    }

    /// <summary>引当を戻す:引当の数を減らす(使える在庫が増える)。数は、1以上で、引当の数まで。</summary>
    internal void Release(int quantity)
    {
        if (quantity < 1 || quantity > AllocatedQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "戻す数は、1以上で、引当の数までです。");
        }

        AllocatedQuantity -= quantity;
    }

    /// <summary>
    /// 引き当てた分を出荷する:引当の数と在庫の数を、同じだけ減らし、出荷の受け払いを残す(使える在庫は変わらない)。
    /// 数は、1以上で、引当の数まで。出荷の確定(<see cref="Sales.Shipment.Confirm"/>)からだけ呼ぶ。
    /// </summary>
    internal StockMovement ShipAllocated(Guid movementId, int quantity, DateTimeOffset occurredAt, string note)
    {
        if (quantity < 1 || quantity > AllocatedQuantity)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "出荷する数は、1以上で、引当の数までです。");
        }

        // 先に引当を減らす(引き当てた分は、引当のままでは減らせないため)
        AllocatedQuantity -= quantity;
        var recorded = Record(movementId, StockMovementType.Shipment, -quantity, occurredAt, note);
        if (recorded.IsFailure)
        {
            AllocatedQuantity += quantity;
            throw new InvalidOperationException($"出荷の受け払いを記録できませんでした({recorded.Error.Code})。");
        }

        return recorded.Value;
    }
}
