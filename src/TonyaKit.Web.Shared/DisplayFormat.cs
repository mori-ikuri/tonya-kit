using System.Globalization;
using TonyaKit.Domain;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Web.Shared;

/// <summary>画面に出すときの書き方。サーバーの言葉の設定に左右されないように、ここで決める。</summary>
public static class DisplayFormat
{
    private static readonly string[] JapaneseWeekdays = ["日", "月", "火", "水", "木", "金", "土"];

    public static string Date(DateOnly date) =>
        date.ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture);

    /// <summary>曜日つきの日付(例:2027/01/04(月))。</summary>
    public static string DateWithWeekday(DateOnly date) =>
        $"{Date(date)}({JapaneseWeekdays[(int)date.DayOfWeek]})";

    /// <summary>単価(税抜)。小数は、あるときだけ2桁まで出す。</summary>
    public static string UnitPrice(decimal unitPrice) =>
        unitPrice.ToString("#,0.##", CultureInfo.InvariantCulture) + "円";

    /// <summary>金額(円の整数。例:2,148円)。</summary>
    public static string Yen(decimal amount) =>
        amount.ToString("#,0", CultureInfo.InvariantCulture) + "円";

    /// <summary>端数処理の名前。</summary>
    public static string Rounding(RoundingMode mode) => mode switch
    {
        RoundingMode.Floor => "切り捨て",
        RoundingMode.HalfUp => "四捨五入",
        RoundingMode.Ceiling => "切り上げ",
        _ => mode.ToString(),
    };

    /// <summary>受注の状態(事務と倉庫の言葉。取引先の窓口の言葉は、窓口の画面で決める)。</summary>
    public static string Status(SalesOrderStatus status) => status switch
    {
        SalesOrderStatus.Draft => "下書き",
        SalesOrderStatus.Confirmed => "確定",
        SalesOrderStatus.PartiallyShipped => "一部出荷",
        SalesOrderStatus.Shipped => "出荷済み",
        SalesOrderStatus.Cancelled => "取消",
        _ => status.ToString(),
    };

    /// <summary>出荷の状態。</summary>
    public static string Status(ShipmentStatus status) => status switch
    {
        ShipmentStatus.Pending => "出荷待ち",
        ShipmentStatus.Shipped => "出荷済み",
        ShipmentStatus.Cancelled => "取消",
        _ => status.ToString(),
    };
}
