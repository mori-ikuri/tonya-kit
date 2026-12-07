namespace TonyaKit.Domain.Inventory;

/// <summary>棚。倉庫の中の置き場(例:A-01)。</summary>
public sealed class Location
{
    // 保存の仕組みが読み出すときに使う
    private Location()
    {
        Code = null!;
    }

    internal Location(Guid id, Guid warehouseId, string code)
    {
        Id = id;
        WarehouseId = warehouseId;
        Code = code;
    }

    public Guid Id { get; private set; }

    public Guid WarehouseId { get; private set; }

    /// <summary>棚のコード。同じ倉庫の中で重ならない。</summary>
    public string Code { get; private set; }
}
