using System.Globalization;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Web.Shared;

/// <summary>画面に出すときの書き方。サーバーの言葉の設定に左右されないように、ここで決める。</summary>
public static class DisplayFormat
{
    public static string Date(DateOnly date) =>
        date.ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture);

    /// <summary>単価(税抜)。小数は、あるときだけ2桁まで出す。</summary>
    public static string UnitPrice(decimal unitPrice) =>
        unitPrice.ToString("#,0.##", CultureInfo.InvariantCulture) + "円";

    public static string Status(SalesOrderStatus status) => status switch
    {
        SalesOrderStatus.Draft => "下書き",
        SalesOrderStatus.Confirmed => "確定",
        SalesOrderStatus.Shipped => "出荷済み",
        _ => status.ToString(),
    };
}
