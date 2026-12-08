namespace TonyaKit.Domain.Inventory;

/// <summary>在庫の決まりに反したときの失敗。</summary>
public static class InventoryErrors
{
    public static readonly Error CodeRequired =
        new("inventory.code_required", "コードを入れてください。");

    public static readonly Error CodeTooLong =
        new("inventory.code_too_long", $"コードは{Warehouse.CodeMaxLength}文字までです。");

    public static readonly Error NameRequired =
        new("inventory.name_required", "名前を入れてください。");

    public static readonly Error NameTooLong =
        new("inventory.name_too_long", $"名前は{Warehouse.NameMaxLength}文字までです。");

    public static readonly Error DuplicateLocationCode =
        new("inventory.duplicate_location_code", "同じ倉庫に、同じコードの棚があります。");

    public static readonly Error InvalidMovementType =
        new("inventory.invalid_movement_type", "受け払いの種類を選んでください。");

    public static readonly Error ZeroQuantity =
        new("inventory.zero_quantity", "数量が0の受け払いは、記録しません。");

    public static readonly Error ShipmentMustDecrease =
        new("inventory.shipment_must_decrease", "出荷は、在庫を減らす受け払いです(数量はマイナス)。");

    public static readonly Error ReturnMustIncrease =
        new("inventory.return_must_increase", "返品は、在庫を増やす受け払いです(数量はプラス)。");

    public static readonly Error InsufficientStock =
        new("inventory.insufficient_stock", "在庫が足りません(在庫の数は、0より少なくできません)。");

    public static readonly Error BelowAllocated =
        new("inventory.below_allocated", "在庫の数は、引き当てた数より少なくできません(受注のために取り置いてあります)。");

    public static readonly Error TooMuchStock =
        new("inventory.too_much_stock", "在庫の数が、扱える大きさを超えます。");

    public static readonly Error NoteTooLong =
        new("inventory.note_too_long", $"受け払いのメモは{StockMovement.NoteMaxLength}文字までです。");

    public static readonly Error QuantityToAddMustBePositive =
        new("inventory.quantity_to_add_must_be_positive", "足す数は、1以上にしてください。");
}
