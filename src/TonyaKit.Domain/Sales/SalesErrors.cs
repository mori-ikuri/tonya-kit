namespace TonyaKit.Domain.Sales;

/// <summary>販売(受注・出荷)の決まりに反したときの失敗。</summary>
public static class SalesErrors
{
    public static readonly Error CustomerRequired =
        new("sales_order.customer_required", "得意先を選んでください。");

    public static readonly Error ShipToRequired =
        new("sales_order.ship_to_required", "納品先を選んでください。");

    public static readonly Error ShipToNotOfCustomer =
        new("sales_order.ship_to_not_of_customer", "納品先は、選んだ得意先のものを選んでください。");

    public static readonly Error RequestedDeliveryDateBeforeOrderDate =
        new("sales_order.requested_delivery_date_before_order_date", "希望の納期は、受注日より前にはできません。");

    public static readonly Error ProductRequired =
        new("sales_order.product_required", "商品を選んでください。");

    public static readonly Error InvalidQuantity =
        new("sales_order.invalid_quantity", "数量は1以上の整数で入れてください。");

    public static readonly Error InvalidQuantityUnit =
        new("sales_order.invalid_quantity_unit", "数量の単位は、バラかケースを選んでください。");

    public static readonly Error QuantityTooLarge =
        new("sales_order.quantity_too_large", "数量が、扱える大きさを超えます。");

    public static readonly Error InvalidUnitPrice =
        new("sales_order.invalid_unit_price", "単価は0以上で、小数は2桁までです。");

    /// <summary>
    /// 明細の金額(数量 × 単価を、端数処理で円に丸めた額)か、その合計が、上限(<see cref="SalesOrder.MaxAmount"/>)を超える。
    /// 受注の画面にも、注文書の取り込みの画面にも、金額の欄は無い(数量と単価だけ)ので、金額が何かを言葉に入れる。
    /// 「12桁まで」は、保存した書類の決まりの言葉(金額は…12桁まで)に合わせた。
    /// </summary>
    public static readonly Error AmountTooLarge =
        new("sales_order.amount_too_large", "明細の金額(数量 × 単価)と、その合計は、12桁までにしてください。");

    public static readonly Error NotEditable =
        new("sales_order.not_editable", "確定した受注は書き換えられません。");

    public static readonly Error AlreadyConfirmed =
        new("sales_order.already_confirmed", "この受注は、すでに確定しています。");

    public static readonly Error NoLines =
        new("sales_order.no_lines", "明細が1行もない受注は確定できません。");

    public static readonly Error NotCancellable =
        new("sales_order.not_cancellable", "取り消せるのは、確定して、まだ1つも出荷していない受注だけです。");

    public static readonly Error OrderNotConfirmed =
        new("shipment.order_not_confirmed", "確定した受注だけ出荷できます。");

    public static readonly Error NothingToShip =
        new("shipment.nothing_to_ship", "出荷できる分(引き当てた分)がありません。");

    public static readonly Error OrderMismatch =
        new("shipment.order_mismatch", "出荷と受注の組み合わせが合っていません。");

    public static readonly Error AlreadyShipped =
        new("shipment.already_shipped", "この出荷は、すでに確定しています。");

    public static readonly Error ShipmentCancelled =
        new("shipment.cancelled", "この出荷は、受注の取り消しで、取り消されています。");

    public static readonly Error ShipmentNotShipped =
        new("sale.shipment_not_shipped", "売上は、確定した出荷からだけ作れます。");

    public static readonly Error NotReturnable =
        new("sale.not_returnable", "返品できるのは、出荷の売上と、赤黒で直した正しい伝票(黒)だけです。");

    public static readonly Error ReturnAfterReversal =
        new("sale.return_after_reversal", "この売上は赤黒で直してあります。返品は、直したあとの正しい伝票(黒)から登録してください。");

    public static readonly Error ReturnDateBeforeSalesDate =
        new("sale.return_date_before_sales_date", "返品の日は、元の売上の日より前にはできません。");

    public static readonly Error NoReturnLines =
        new("sale.no_return_lines", "返す商品の数量を、1つ以上入れてください。");

    public static readonly Error LineNotInOriginalSale =
        new("sale.line_not_in_original_sale", "明細が、元の売上の明細を指していません。画面を読み込み直してください。");

    public static readonly Error ReturnQuantityTooLarge =
        new("sale.return_quantity_too_large", "返す数が、売った数から返品済みの数を引いた数を超えています。");

    public static readonly Error NotCorrectable =
        new("sale.not_correctable", "赤黒で直せるのは、出荷の売上と、前に直した正しい伝票(黒)だけです。");

    public static readonly Error AlreadyReversed =
        new("sale.already_reversed", "この売上は、すでに赤黒で直してあります。直すときは、正しい伝票(黒)を直してください。");

    public static readonly Error CorrectionAfterReturn =
        new("sale.correction_after_return", "返品のある売上は、赤黒で直せません。");

    public static readonly Error NothingToCorrect =
        new("sale.nothing_to_correct", "単価が1つも変わっていません。");
}
