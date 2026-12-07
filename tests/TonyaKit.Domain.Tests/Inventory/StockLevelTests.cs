using TonyaKit.Domain.Inventory;

namespace TonyaKit.Domain.Tests.Inventory;

/// <summary>
/// 在庫と受け払い。在庫の数は、受け払いを記録する操作でだけ動き、いつも受け払いの合計と一致する。
/// </summary>
public class StockLevelTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(9));

    [Fact(DisplayName = "在庫は0から始まり、引当も0。使える在庫 = 在庫 − 引当")]
    public void Opens_with_zero()
    {
        var location = Location();
        var productId = Guid.CreateVersion7();

        var level = StockLevel.Open(Guid.CreateVersion7(), productId, location);

        Assert.Equal(productId, level.ProductId);
        Assert.Equal(location.WarehouseId, level.WarehouseId);
        Assert.Equal(location.Id, level.LocationId);
        Assert.Equal(0, level.Quantity);
        Assert.Equal(0, level.AllocatedQuantity);
        Assert.Equal(0, level.AvailableQuantity);
    }

    [Fact(DisplayName = "受け払いを記録すると、在庫の数が同じだけ動き、受け払いが残る")]
    public void Recording_moves_the_quantity_and_returns_the_movement()
    {
        var level = Open();
        var movementId = Guid.CreateVersion7();

        var recorded = level.Record(movementId, StockMovementType.Adjustment, 24, Now, " 見本の入荷の代わり ");

        Assert.True(recorded.IsSuccess, recorded.Error?.Message);
        var movement = recorded.Value;
        Assert.Equal(movementId, movement.Id);
        Assert.Equal(level.Id, movement.StockLevelId);
        Assert.Equal(StockMovementType.Adjustment, movement.Type);
        Assert.Equal(24, movement.Quantity);
        Assert.Equal(Now, movement.OccurredAt);
        Assert.Equal(TimeSpan.Zero, movement.OccurredAt.Offset);
        Assert.Equal("見本の入荷の代わり", movement.Note);
        Assert.Equal(24, level.Quantity);
        Assert.Equal(24, level.AvailableQuantity);
    }

    [Fact(DisplayName = "出荷は減り、返品は増え、調整はどちらもある。在庫の数は、いつも受け払いの合計と一致する")]
    public void Quantity_always_equals_the_sum_of_movements()
    {
        var level = Open();
        var movements = new List<StockMovement>();

        (StockMovementType Type, int Quantity)[] steps =
        [
            (StockMovementType.Adjustment, 30),
            (StockMovementType.Shipment, -12),
            (StockMovementType.Return, 2),
            (StockMovementType.Shipment, -20),
        ];

        foreach (var (type, quantity) in steps)
        {
            var recorded = level.Record(Guid.CreateVersion7(), type, quantity, Now);
            Assert.True(recorded.IsSuccess, recorded.Error?.Message);
            movements.Add(recorded.Value);
            Assert.Equal(movements.Sum(movement => movement.Quantity), level.Quantity);
        }

        Assert.Equal(0, level.Quantity);
    }

    [Theory(DisplayName = "受け払いの決まりに反すると、記録せず、在庫の数も動かない")]
    [InlineData(StockMovementType.Shipment, 5, "inventory.shipment_must_decrease")]
    [InlineData(StockMovementType.Return, -5, "inventory.return_must_increase")]
    [InlineData(StockMovementType.Adjustment, 0, "inventory.zero_quantity")]
    [InlineData(StockMovementType.Shipment, -11, "inventory.insufficient_stock")]
    [InlineData(StockMovementType.Adjustment, -11, "inventory.insufficient_stock")]
    [InlineData((StockMovementType)9, 1, "inventory.invalid_movement_type")]
    public void Invalid_movement_changes_nothing(StockMovementType type, int quantity, string expectedCode)
    {
        var level = Open();
        Assert.True(level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, 10, Now).IsSuccess);

        var recorded = level.Record(Guid.CreateVersion7(), type, quantity, Now);

        Assert.Equal(expectedCode, recorded.Error?.Code);
        Assert.Equal(10, level.Quantity);
    }

    [Fact(DisplayName = "在庫をちょうど0まで減らすことはできる")]
    public void Can_go_down_to_exactly_zero()
    {
        var level = Open();
        Assert.True(level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, 10, Now).IsSuccess);

        Assert.True(level.Record(Guid.CreateVersion7(), StockMovementType.Shipment, -10, Now).IsSuccess);
        Assert.Equal(0, level.Quantity);
    }

    [Fact(DisplayName = "扱える大きさを超える在庫にはしない")]
    public void Too_much_stock_is_rejected()
    {
        var level = Open();
        Assert.True(level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, int.MaxValue, Now).IsSuccess);

        var recorded = level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, 1, Now);

        Assert.Equal(InventoryErrors.TooMuchStock, recorded.Error);
        Assert.Equal(int.MaxValue, level.Quantity);
    }

    [Fact(DisplayName = "受け払いのメモは200文字まで(空白だけなら、メモなし)")]
    public void Note_is_limited()
    {
        var level = Open();

        Assert.Null(level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, 1, Now, "  ").Value.Note);
        Assert.True(level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, 1, Now, new string('あ', 200)).IsSuccess);
        Assert.Equal(
            InventoryErrors.NoteTooLong,
            level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, 1, Now, new string('あ', 201)).Error);
        Assert.Equal(2, level.Quantity);
    }

    private static StockLevel Open() => StockLevel.Open(Guid.CreateVersion7(), Guid.CreateVersion7(), Location());

    private static Location Location()
    {
        var warehouse = Warehouse.Create(Guid.CreateVersion7(), "W01", "本社倉庫").Value;
        return warehouse.AddLocation(Guid.CreateVersion7(), "A-01").Value;
    }
}
