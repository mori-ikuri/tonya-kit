namespace TonyaKit.Infrastructure.Persistence;

/// <summary>伝票の連番に使う、DBのシーケンスの名前。種類ごとに1つ。</summary>
internal static class Sequences
{
    public const string SalesOrderNumber = "sales_order_number_seq";
    public const string ShipmentNumber = "shipment_number_seq";
    public const string SaleNumber = "sale_number_seq";
    public const string CustomerPaymentNumber = "customer_payment_number_seq";
}
