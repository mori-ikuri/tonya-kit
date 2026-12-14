using TonyaKit.Application.Billing;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Application.Home;

/// <summary>
/// ホーム(事務のアプリの最初の画面)に出すもの。どの欄も、同じ時点の中身で読む。
/// Today は、会社の時計の、日本時間の今日。
/// TodaysOrders は、今日が受注日の受注(状態を問わない。新しい順。受注の一覧の1行と同じ形)。
/// PendingShipmentCount は、出荷待ち(倉庫の出荷の確定を待っている出荷)の件数。
/// OutOfStockProducts は、在庫切れ(使える在庫が0以下の商品。商品のコードの順)。
/// ClosingSchedules は、締めの予定(締め請求の得意先ごとの、締日と次の締めの日。得意先のコードの順)。
/// UnissuedClosings は、まだ出していない締め(今日までに来た、いちばん新しい締めの日の請求書を、まだ出していなくて、
/// 請求する売上がある得意先。請求の画面で「請求書を出す」が出る行と同じ。得意先のコードの順)。
/// </summary>
public sealed record HomeOverview(
    DateOnly Today,
    IReadOnlyList<SalesOrderSummary> TodaysOrders,
    int PendingShipmentCount,
    IReadOnlyList<OutOfStockProduct> OutOfStockProducts,
    IReadOnlyList<ClosingSchedule> ClosingSchedules,
    IReadOnlyList<ClosingTarget> UnissuedClosings);

/// <summary>
/// 在庫切れの商品。数はバラで、在庫と引当は、どの倉庫・棚の分も合わせた数。在庫を置いたことの無い商品は、在庫も引当も0。
/// 受注残は、出荷を待っている受注(確定・一部出荷)の明細の、まだ引き当てていない数の合計(受注の一覧と同じ決まり)。
/// </summary>
public sealed record OutOfStockProduct(
    Guid ProductId,
    string ProductCode,
    string ProductName,
    int Quantity,
    int AllocatedQuantity,
    int BackorderQuantity)
{
    /// <summary>使える在庫(在庫 − 引当)。在庫切れの商品では、0以下。</summary>
    public int AvailableQuantity => Quantity - AllocatedQuantity;
}

/// <summary>締めの予定の1行。次の締めの日は、今日より後に来る、いちばん近い締めの日(締めの日の当日は、次の月の締めの日)。</summary>
public sealed record ClosingSchedule(
    Guid CustomerId,
    string CustomerCode,
    string CustomerName,
    DayOfMonth ClosingDay,
    DateOnly NextClosingDate);
