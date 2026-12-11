using System.Globalization;
using TonyaKit.Domain;
using TonyaKit.Domain.Billing;
using TonyaKit.Domain.Documents;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Web.Shared;

/// <summary>画面に出すときの書き方。サーバーの言葉の設定に左右されないように、ここで決める。</summary>
public static class DisplayFormat
{
    private static readonly string[] JapaneseWeekdays = ["日", "月", "火", "水", "木", "金", "土"];

    // 日本には夏時間がないので、時刻はUTCに9時間を足して出す(JapanCalendar と同じ決まり)
    private static readonly TimeSpan JapanOffset = TimeSpan.FromHours(9);

    public static string Date(DateOnly date) =>
        date.ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture);

    /// <summary>曜日つきの日付(例:2027/01/04(月))。</summary>
    public static string DateWithWeekday(DateOnly date) =>
        $"{Date(date)}({JapaneseWeekdays[(int)date.DayOfWeek]})";

    /// <summary>日本時間の日付と時刻(例:2027/01/20 10:15)。保存した時刻(UTC)を、画面に出すときに使う。</summary>
    public static string DateTime(DateTimeOffset instant) =>
        instant.ToOffset(JapanOffset).ToString("yyyy'/'MM'/'dd HH':'mm", CultureInfo.InvariantCulture);

    /// <summary>期間(例:2026/12/21〜2027/01/20)。</summary>
    public static string Period(DateOnly start, DateOnly end) => $"{Date(start)}〜{Date(end)}";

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

    /// <summary>税率(例:8%)。</summary>
    public static string Percent(decimal percent) =>
        percent.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// 売上の種類。出荷で立つ売上は「出荷」、返品はマイナスの売上、赤黒は、赤(取り消しの伝票)と黒(正しい伝票)。
    /// </summary>
    public static string Kind(SaleKind kind) => kind switch
    {
        SaleKind.Shipment => "出荷",
        SaleKind.Return => "返品",
        SaleKind.Reversal => "赤(取り消し)",
        SaleKind.Correction => "黒(正しい伝票)",
        _ => kind.ToString(),
    };

    /// <summary>請求書の状態。</summary>
    public static string Status(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Issued => "発行済み",
        InvoiceStatus.Cancelled => "取消",
        _ => status.ToString(),
    };

    /// <summary>請求の形。</summary>
    public static string Method(BillingMethod method) => method switch
    {
        BillingMethod.Closing => "締め請求",
        BillingMethod.PerSale => "都度請求",
        _ => method.ToString(),
    };

    /// <summary>締日(例:20日締め・末日締め)。</summary>
    public static string ClosingDay(DayOfMonth closingDay) => $"{closingDay}締め";

    /// <summary>入金の差額の種類。</summary>
    public static string DifferenceKind(PaymentDifferenceKind kind) => kind switch
    {
        PaymentDifferenceKind.Fee => "手数料",
        PaymentDifferenceKind.Discount => "値引き",
        PaymentDifferenceKind.CarryForward => "繰り越し",
        _ => kind.ToString(),
    };

    /// <summary>入金の差額(例:手数料 660円)。差額が無ければ「なし」。</summary>
    public static string Difference(PaymentDifferenceKind? kind, decimal amount) =>
        kind is { } value ? $"{DifferenceKind(value)} {Yen(amount)}" : "なし";

    /// <summary>保存した書類の種類(用語集の言葉)。</summary>
    public static string DocumentType(StoredDocumentType documentType) => documentType switch
    {
        StoredDocumentType.OrderDocument => "注文書",
        StoredDocumentType.Invoice => "請求書",
        StoredDocumentType.DeliveryNote => "納品書",
        StoredDocumentType.SupplierInvoice => "仕入先の請求書",
        _ => documentType.ToString(),
    };

    /// <summary>ファイルの大きさ(例:12,345バイト)。</summary>
    public static string Bytes(long size) =>
        size.ToString("#,0", CultureInfo.InvariantCulture) + "バイト";
}
