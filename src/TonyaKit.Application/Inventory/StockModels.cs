namespace TonyaKit.Application.Inventory;

/// <summary>在庫を足したあとの、その棚の在庫。</summary>
public sealed record StockAdded(
    string ProductCode,
    string WarehouseCode,
    string LocationCode,
    int Quantity,
    int AvailableQuantity);
