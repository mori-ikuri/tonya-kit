using System.Globalization;

namespace TonyaKit.Domain;

/// <summary>
/// 伝票の番号の形。種類の頭 + 年月 + 連番(例:受注は SO-2701-0001)。
/// 連番そのものは、DBのシーケンスで採番する(ここでは形だけを決める)。
/// </summary>
public static class DocumentNumber
{
    /// <summary>受注(SalesOrder)の頭。</summary>
    public const string SalesOrderPrefix = "SO";

    /// <summary>出荷(Shipment)の頭。</summary>
    public const string ShipmentPrefix = "SH";

    /// <summary>売上(Sale)の頭。</summary>
    public const string SalePrefix = "SA";

    /// <summary>請求書(Invoice)の頭。請求書の連番だけは、DBのシーケンスではなく、番号の行で採る(欠番を作らない)。</summary>
    public const string InvoicePrefix = "IV";

    /// <summary>入金(CustomerPayment)の頭。</summary>
    public const string CustomerPaymentPrefix = "CP";

    public static string Format(string prefix, DateOnly date, long serial)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        ArgumentOutOfRangeException.ThrowIfLessThan(serial, 1);

        // 連番は4桁にそろえる。9999 を超えたら、桁を増やしてそのまま続ける。
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{prefix}-{date:yyMM}-{serial:0000}");
    }
}
