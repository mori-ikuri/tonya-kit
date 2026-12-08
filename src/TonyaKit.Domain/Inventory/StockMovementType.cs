namespace TonyaKit.Domain.Inventory;

/// <summary>受け払いの種類。期1は、出荷・返品・調整。入荷と棚卸は、期2で足す。</summary>
public enum StockMovementType
{
    /// <summary>出荷(在庫が減る)。</summary>
    Shipment = 1,

    /// <summary>返品(在庫が増える)。</summary>
    Return = 2,

    /// <summary>調整(増えることも、減ることもある)。</summary>
    Adjustment = 3,
}
