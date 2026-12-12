using System.Data;
using Microsoft.EntityFrameworkCore;
using TonyaKit.Application.Home;
using TonyaKit.Domain.Billing;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Infrastructure.Persistence;

/// <summary>
/// ホームに出すものの読み出し。欄ごとに文を分けて読むので、どの欄も同じ時点の中身になるように、1つのトランザクションで読む。
/// 今日の受注は、受注の一覧と同じ形(<see cref="SalesOrderQueries.SummariesOf"/>)、締めの予定は、請求の画面と同じ読み方
/// (<see cref="InvoiceQueries.ClosingTargetsOfAsync"/>)を使い回す。
/// 出荷待ちは件数だけなので、出荷の状況の読み出し(明細まで読む)は使わず、数えるだけにする。
/// </summary>
internal sealed class HomeQueries(IDbContextFactory<TonyaKitDbContext> contextFactory) : IHomeQueries
{
    public async Task<HomeOverview> ReadAsync(DateOnly today, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);

        // 今日の受注・出荷待ち・在庫切れ・締めの予定を、いくつもの文に分けて読む。どの文も、はじめの文の時点の中身で読むように、
        // 作業のまとまりと同じ形で読む(REPEATABLE READ のトランザクション。docs/05-architecture.md の5)。
        // 読んでいる途中の、ほかの人の保存(受注の確定・出荷の確定・請求書の発行)は混ざらない。読むだけなので、コミットはしない(閉じると終わる)
        db.RequiresTransaction = true;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        // 今日の受注:今日が受注日の受注(下書き・取消も出す。受注の一覧と同じく、状態を並べて見せる)
        var todaysOrders = await SalesOrderQueries
            .SummariesOf(db, db.SalesOrders.AsNoTracking().Where(order => order.OrderDate == today))
            .ToListAsync(cancellationToken);

        var pendingShipmentCount = await db.Shipments.AsNoTracking()
            .CountAsync(shipment => shipment.Status == ShipmentStatus.Pending, cancellationToken);

        var outOfStockProducts = await OutOfStockProductsAsync(db, cancellationToken);

        var closingTargets = await InvoiceQueries.ClosingTargetsOfAsync(db, today, cancellationToken);
        var closingSchedules = closingTargets
            .Select(target => new ClosingSchedule(
                target.CustomerId,
                target.CustomerCode,
                target.CustomerName,
                target.ClosingDay,
                ClosingPeriod.NextClosingDateAfter(target.ClosingDay, today)))
            .ToList();

        // まだ出していない締め:今日までに来た、いちばん新しい締めの日の請求書を、まだ出していなくて、請求する売上がある得意先
        // (請求の画面で「請求書を出す」が出る行と同じ。前の締めに残った売上は、いちばん新しい締めの請求書に入る)
        var unissuedClosings = closingTargets.Where(target => target.CanIssue).ToList();

        return new HomeOverview(today, todaysOrders, pendingShipmentCount, outOfStockProducts, closingSchedules, unissuedClosings);
    }

    /// <summary>
    /// 在庫切れ:使える在庫(どの倉庫・棚の分も合わせた、在庫 − 引当)が0以下の商品と、その受注残。商品のコードの順。1つの文で読む。
    /// 在庫を置いたことの無い商品も、在庫が0なので出す。引当は在庫を超えない(DBの側の守り)ので、ふだんは0ちょうどだが、
    /// 守りの外のまちがいで、引当が在庫を超えた商品も、見落とさずに出す(0以下で見る)。
    /// </summary>
    private static async Task<List<OutOfStockProduct>> OutOfStockProductsAsync(
        TonyaKitDbContext db, CancellationToken cancellationToken)
    {
        // 受注残は、出荷を待っている受注(確定・一部出荷)の明細だけが持つ(受注の一覧と同じ決まり)
        var openLines =
            from order in db.SalesOrders.AsNoTracking()
            where order.Status == SalesOrderStatus.Confirmed || order.Status == SalesOrderStatus.PartiallyShipped
            from line in order.Lines
            select line;

        return await (
                from product in db.Products.AsNoTracking()
                let quantity = db.StockLevels.Where(level => level.ProductId == product.Id).Sum(level => level.Quantity)
                let allocated = db.StockLevels.Where(level => level.ProductId == product.Id).Sum(level => level.AllocatedQuantity)
                where quantity - allocated <= 0
                orderby product.Code
                select new OutOfStockProduct(
                    product.Id,
                    product.Code,
                    product.Name,
                    quantity,
                    allocated,
                    openLines
                        .Where(line => line.ProductId == product.Id)
                        .Sum(line => line.Quantity - line.AllocatedQuantity - line.ShippedQuantity)))
            .ToListAsync(cancellationToken);
    }
}
