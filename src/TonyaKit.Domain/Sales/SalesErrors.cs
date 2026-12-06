namespace TonyaKit.Domain.Sales;

/// <summary>販売(受注・出荷)の決まりに反したときの失敗。</summary>
public static class SalesErrors
{
    public static readonly Error CustomerRequired =
        new("sales_order.customer_required", "得意先を選んでください。");

    public static readonly Error ProductRequired =
        new("sales_order.product_required", "商品を選んでください。");

    public static readonly Error InvalidQuantity =
        new("sales_order.invalid_quantity", "数量は1以上の整数で入れてください。");

    public static readonly Error InvalidUnitPrice =
        new("sales_order.invalid_unit_price", "単価は0以上で、小数は2桁までです。");

    public static readonly Error NotEditable =
        new("sales_order.not_editable", "確定した受注は書き換えられません。");

    public static readonly Error AlreadyConfirmed =
        new("sales_order.already_confirmed", "この受注は、すでに確定しています。");

    public static readonly Error NoLines =
        new("sales_order.no_lines", "明細が1行もない受注は確定できません。");

    public static readonly Error OrderNotConfirmed =
        new("shipment.order_not_confirmed", "確定した受注だけ出荷できます。");

    public static readonly Error OrderMismatch =
        new("shipment.order_mismatch", "出荷と受注の組み合わせが合っていません。");

    public static readonly Error AlreadyShipped =
        new("shipment.already_shipped", "この出荷は、すでに確定しています。");
}
