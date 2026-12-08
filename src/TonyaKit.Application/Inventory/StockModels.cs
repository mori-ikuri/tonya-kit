using TonyaKit.Application.Sales;

namespace TonyaKit.Application.Inventory;

/// <summary>
/// 在庫を足したあとの、その棚の在庫。
/// Reallocated は、足した在庫を引き当て直した受注(古い順)。受注残が無ければ空。
/// </summary>
public sealed record StockAdded(
    string ProductCode,
    string WarehouseCode,
    string LocationCode,
    int Quantity,
    int AvailableQuantity,
    IReadOnlyList<ReallocatedOrder> Reallocated);
