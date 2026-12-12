using System.Data;
using Microsoft.EntityFrameworkCore;
using TonyaKit.Application.Billing;
using TonyaKit.Application.Home;
using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// ホーム(事務のアプリの最初の画面。docs/phase-1.md 1-4)に出すもの:今日の受注・出荷待ち・在庫切れ・締めの予定。
/// 今日は、会社の時計の、日本時間の日付。時計は 2026/1/5 1:30(日本時間。UTC では 1/4 の16:30)から始まる。
/// 見本の締め請求の得意先は、20日締めが C0001・C0004・C0008、末日締めが C0002・C0005・C0007(C0003・C0006 は都度請求)。
/// 見本の商品は、どれも在庫がある(P0012 ミネラルウォーター 2L は4本だけ。P0016 白米 5kg は20袋)。
/// 欄ごとに文を分けて読むので、作業のまとまりと同じく、見張りの印を立てて、REPEATABLE READ のトランザクションの中で読む
/// (docs/05-architecture.md の5)。確かめ方:アプリがDBに打った文を記録し、文と文のあいだに、ほかの人の確定を割り込ませる。
/// </summary>
public sealed class HomeTests : IAsyncLifetime
{
    private static readonly TimeSpan Japan = TimeSpan.FromHours(9);

    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "今日の受注は、日本時間の今日が受注日の受注(下書き・確定・取消も。新しい順)。日本時間の0時が境目で、0時になると、前の日の受注は出ない(UTC では、まだ前の日でも)")]
    public async Task Todays_orders_turn_over_at_midnight_in_japan()
    {
        // 1/5 1:30。下書き・確定・取消の受注を作る
        var draft = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var confirmed = await ConfirmNewAsync("C0003", ("P0003", 2));
        var cancelled = await ConfirmNewAsync("C0002", ("P0002", 6));
        await CancelOrderAsync(cancelled);

        // 1/5 23:59:59(日本時間。UTC では 1/5 の14:59:59)。今日の終わりの受注
        AdvanceTo(new DateTimeOffset(2026, 1, 5, 23, 59, 59, Japan));
        var lastOfDay = await _app.SaveDraftAsync("C0004", ("P0004", 20), ("P0005", 12));

        var home = await _app.Home.ReadAsync();

        Assert.Equal(new DateOnly(2026, 1, 5), home.Today);
        Assert.Equal([lastOfDay, cancelled, confirmed, draft], home.TodaysOrders.Select(order => order.Id));
        Assert.Equal(
            [
                ("みなも北町マート", SalesOrderStatus.Draft, 2, 32),
                ("食堂みなも亭", SalesOrderStatus.Cancelled, 1, 6),
                ("みなも西口商店", SalesOrderStatus.Confirmed, 1, 2),
                ("みなも東町ストア", SalesOrderStatus.Draft, 1, 24),
            ],
            home.TodaysOrders.Select(order => (order.CustomerName, order.Status, order.LineCount, order.TotalQuantity)));
        Assert.All(home.TodaysOrders, order => Assert.Equal(new DateOnly(2026, 1, 5), order.OrderDate));

        // 1秒進めて、日本時間の 1/6 0:00(UTC では、まだ 1/5 の15:00)。前の日の受注は出ない
        _app.Clock.Advance(TimeSpan.FromSeconds(1));
        home = await _app.Home.ReadAsync();

        Assert.Equal(new DateOnly(2026, 1, 6), home.Today);
        Assert.Empty(home.TodaysOrders);

        // 1/6 の受注は出る
        var nextDay = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        Assert.Equal([nextDay], (await _app.Home.ReadAsync()).TodaysOrders.Select(order => order.Id));
    }

    [Fact(DisplayName = "出荷待ちは、倉庫の出荷の確定を待っている出荷の件数(出荷した出荷・取り消した受注の出荷は数えない)。出荷の状況の出荷待ちと同じ数")]
    public async Task Pending_shipments_are_counted()
    {
        Assert.Equal(0, (await _app.Home.ReadAsync()).PendingShipmentCount);

        var shipped = await ConfirmNewAsync("C0001", ("P0001", 24));
        await ConfirmNewAsync("C0003", ("P0003", 2));
        await ConfirmNewAsync("C0001", ("P0004", 20));
        var cancelled = await ConfirmNewAsync("C0002", ("P0002", 6));
        Assert.Equal(4, (await _app.Home.ReadAsync()).PendingShipmentCount);

        await ShipAsync(shipped);
        await CancelOrderAsync(cancelled);

        var home = await _app.Home.ReadAsync();
        Assert.Equal(2, home.PendingShipmentCount);
        Assert.Equal((await _app.Shipments.ListPendingAsync()).Count, home.PendingShipmentCount);
    }

    [Fact(DisplayName = "在庫切れは、使える在庫(在庫 − 引当)が0以下の商品(商品のコードの順)と、その受注残(確定・一部出荷の受注だけ。下書きと取消は入れない)。使える在庫が1なら出ない。在庫を置いたことの無い商品も出て、在庫を足すと出なくなる")]
    public async Task Out_of_stock_products_are_listed_with_backorders()
    {
        var rice = await _app.ProductAsync("P0016");
        var water = await _app.ProductAsync("P0012");

        // はじめは、どの商品にも使える在庫がある
        Assert.Empty((await _app.Home.ReadAsync()).OutOfStockProducts);

        // 白米 5kg(在庫20袋)を19袋引き当てると、使える在庫は1(在庫切れではない)。もう1袋で、0ちょうど(在庫切れ)
        await ConfirmNewAsync("C0001", ("P0016", 19));
        Assert.Empty((await _app.Home.ReadAsync()).OutOfStockProducts);
        await ConfirmNewAsync("C0001", ("P0016", 1));
        Assert.Equal(
            [new OutOfStockProduct(rice.Id, "P0016", "白米 5kg", 20, 20, 0)],
            (await _app.Home.ReadAsync()).OutOfStockProducts);

        // ミネラルウォーター 2L(在庫4本)に6本の注文:4本を引き当て、2本は受注残。べつの得意先の3本は、全部が受注残
        var partial = await ConfirmNewAsync("C0003", ("P0012", 6));
        await ConfirmNewAsync("C0002", ("P0012", 3));

        // 下書きの数と、取り消した受注の受注残は、入れない
        await _app.SaveDraftAsync("C0004", ("P0012", 5));
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var cancelled = await ConfirmNewAsync("C0005", ("P0012", 7));
        await CancelOrderAsync(cancelled);

        var home = await _app.Home.ReadAsync();
        Assert.Equal(
            [
                new OutOfStockProduct(water.Id, "P0012", "ミネラルウォーター 2L", 4, 4, 5),
                new OutOfStockProduct(rice.Id, "P0016", "白米 5kg", 20, 20, 0),
            ],
            home.OutOfStockProducts);
        Assert.All(home.OutOfStockProducts, product => Assert.Equal(0, product.AvailableQuantity));

        // 4本を出荷すると、在庫も引当も0。一部出荷の受注の受注残2本と、確定の受注の3本は、残る
        await ShipAsync(partial);
        Assert.Equal(
            new OutOfStockProduct(water.Id, "P0012", "ミネラルウォーター 2L", 0, 0, 5),
            (await _app.Home.ReadAsync()).OutOfStockProducts.Single(product => product.ProductCode == "P0012"));

        // 在庫を置いたことの無い商品(新しい商品)も、在庫0として出る
        var added = Product.Create(Guid.CreateVersion7(), "P0099", "玄米茶 500ml", TaxCategory.Reduced, 98m, 24).Value;
        await using (var db = _app.CreateDbContext())
        {
            db.Products.Add(added);
            await db.SaveChangesAsync();
        }

        Assert.Equal(
            ["P0012", "P0016", "P0099"],
            (await _app.Home.ReadAsync()).OutOfStockProducts.Select(product => product.ProductCode));
        Assert.Equal(
            new OutOfStockProduct(added.Id, "P0099", "玄米茶 500ml", 0, 0, 0),
            (await _app.Home.ReadAsync()).OutOfStockProducts.Single(product => product.ProductCode == "P0099"));

        // 在庫を足すと、受注残に引き当たる。使える在庫が残れば、出なくなる(ミネラルウォーターは、10本のうち5本を引き当てて、5本残る)
        Assert.True((await _app.Stock.AddStockAsync("P0099", 24)).IsSuccess);
        Assert.True((await _app.Stock.AddStockAsync("P0012", 10)).IsSuccess);
        Assert.Equal(["P0016"], (await _app.Home.ReadAsync()).OutOfStockProducts.Select(product => product.ProductCode));
    }

    [Fact(DisplayName = "使える在庫は、商品ごとに、どの倉庫・棚の分も合わせて見る(1つの棚の使える在庫が0でも、ほかの棚にあれば在庫切れではない)")]
    public async Task Available_stock_is_summed_over_locations()
    {
        var rice = await _app.ProductAsync("P0016");
        await ConfirmNewAsync("C0001", ("P0016", 20));
        Assert.Equal(["P0016"], (await _app.Home.ReadAsync()).OutOfStockProducts.Select(product => product.ProductCode));

        // 見本の棚 B-01 に、白米 5kg を3袋置く(はじめの棚 A-03 は、20袋とも引き当て済み)
        await using (var db = _app.CreateDbContext())
        {
            var location = await db.Locations.SingleAsync(candidate => candidate.Code == "B-01");
            var level = StockLevel.Open(Guid.CreateVersion7(), rice.Id, location);
            Assert.True(level.Record(Guid.CreateVersion7(), StockMovementType.Adjustment, 3, _app.Clock.GetUtcNow()).IsSuccess);
            db.StockLevels.Add(level);
            await db.SaveChangesAsync();
        }

        Assert.Empty((await _app.Home.ReadAsync()).OutOfStockProducts);
    }

    [Fact(DisplayName = "引当が在庫を超えた商品(DBの守りの外のまちがい)も、使える在庫がマイナスの在庫切れとして出す")]
    public async Task Products_with_negative_available_stock_are_listed()
    {
        // 引当の数の守り(DBの check)を外して、濃口しょうゆ 1L(在庫72本)の引当を、在庫より2本多くする
        await _app.ExecuteAsync($"""
            ALTER TABLE stock_levels DROP CONSTRAINT {StockLevelConfiguration.AllocatedQuantityCheckName};
            UPDATE stock_levels SET allocated_quantity = quantity + 2
            WHERE product_id = (SELECT id FROM products WHERE code = 'P0005');
            """);

        var product = Assert.Single((await _app.Home.ReadAsync()).OutOfStockProducts);

        Assert.Equal(
            ("P0005", "濃口しょうゆ 1L", 72, 74, -2, 0),
            (product.ProductCode, product.ProductName, product.Quantity, product.AllocatedQuantity, product.AvailableQuantity,
                product.BackorderQuantity));
    }

    [Fact(DisplayName = "締めの予定は、締め請求の得意先ごと(得意先のコードの順。都度請求の得意先は出ない)の締日と、次の締めの日。締めの日の当日は、次の月の締めの日。末日締めは、その月の日数で決まる(2月は28日)")]
    public async Task Closing_schedules_show_the_next_closing_date()
    {
        await AssertSchedulesAsync(today: new(2026, 1, 5), twentieth: new(2026, 1, 20), endOfMonth: new(2026, 1, 31));

        // 1/20 0:00:20日締めは、当日の締めが来たので、次は 2/20
        AdvanceTo(new DateTimeOffset(2026, 1, 20, 0, 0, 0, Japan));
        await AssertSchedulesAsync(today: new(2026, 1, 20), twentieth: new(2026, 2, 20), endOfMonth: new(2026, 1, 31));

        // 1/31:末日締めの次は、2月の末日(2026年は28日)
        AdvanceTo(new DateTimeOffset(2026, 1, 31, 9, 0, 0, Japan));
        await AssertSchedulesAsync(today: new(2026, 1, 31), twentieth: new(2026, 2, 20), endOfMonth: new(2026, 2, 28));

        // 2/28:2月の末日の当日。末日締めの次は 3/31
        AdvanceTo(new DateTimeOffset(2026, 2, 28, 9, 0, 0, Japan));
        await AssertSchedulesAsync(today: new(2026, 2, 28), twentieth: new(2026, 3, 20), endOfMonth: new(2026, 3, 31));
    }

    [Fact(DisplayName = "まだ出していない締めは、今日までに来た締めの日の請求書を、まだ出していなくて、請求する売上がある得意先(請求の画面の、請求書を出せる行と同じ)。締めの日が来るまでは出ず、請求書を出すと出なくなる")]
    public async Task Unissued_closings_are_listed_until_issued()
    {
        // 1/5:20日締めの C0001 と、末日締めの C0002 に出荷して、売上を立てる。どちらも、締めの日(1/20・1/31)が来ていない
        var east = await _app.ShipNewAsync("C0001", ("P0001", 24));
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var diner = await _app.ShipNewAsync("C0002", ("P0002", 6));
        Assert.Empty((await _app.Home.ReadAsync()).UnissuedClosings);

        // 1/20 0:00:C0001 の締めの日が来た(当日を含む)。売上の無い、ほかの20日締めの得意先は出ない
        AdvanceTo(new DateTimeOffset(2026, 1, 20, 0, 0, 0, Japan));
        var home = await _app.Home.ReadAsync();

        var unissued = Assert.Single(home.UnissuedClosings);
        Assert.Equal(
            ("C0001", "みなも東町ストア", new DateOnly(2025, 12, 21), new DateOnly(2026, 1, 20)),
            (unissued.CustomerCode, unissued.CustomerName, unissued.PeriodStart, unissued.ClosingDate));
        Assert.Equal([east], unissued.Sales.Select(sale => sale.SaleId));
        Assert.Equivalent(
            (await _app.Invoices.ListClosingTargetsAsync()).Where(target => target.CanIssue), home.UnissuedClosings, strict: true);

        // C0001 の締めの請求書を出すと、出なくなる(締めの予定には、次の締めの日 2/20 で残る)
        await IssueClosingAsync("C0001");
        home = await _app.Home.ReadAsync();

        Assert.Empty(home.UnissuedClosings);
        Assert.Equal(new DateOnly(2026, 2, 20), home.ClosingSchedules.Single(schedule => schedule.CustomerCode == "C0001").NextClosingDate);

        // 1/21:C0001 に、また出荷する(次の締めの日 2/20 の売上なので、まだ出ない)
        AdvanceTo(new DateTimeOffset(2026, 1, 21, 9, 0, 0, Japan));
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        Assert.Empty((await _app.Home.ReadAsync()).UnissuedClosings);

        // 1/31:C0002 の締めの日が来た
        AdvanceTo(new DateTimeOffset(2026, 1, 31, 9, 0, 0, Japan));
        unissued = Assert.Single((await _app.Home.ReadAsync()).UnissuedClosings);

        Assert.Equal(
            ("C0002", new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31)),
            (unissued.CustomerCode, unissued.PeriodStart, unissued.ClosingDate));
        Assert.Equal([diner], unissued.Sales.Select(sale => sale.SaleId));
    }

    [Fact(DisplayName = "ホームは、いくつもの文に分けて読んでも、はじめの文の時点の中身で読む(見張りの対象の、REPEATABLE READ のトランザクション)。読んでいる途中の、ほかの人の確定は混ざらない")]
    public async Task Home_is_read_at_one_point_in_time()
    {
        await ConfirmNewAsync("C0001", ("P0001", 24));

        // はじめの文(今日の受注)を読んだあと、2番めの文(出荷待ちの件数)を打つ前に、ほかの人が、
        // ミネラルウォーター 2L の在庫4本を、全部引き当てる受注を確定する(出荷待ちが1件、在庫切れの商品が1つ増える)
        var interrupted = false;
        _app.Sql.BeforeStatement(2, async () =>
        {
            await ConfirmNewAsync("C0003", ("P0012", 4));
            interrupted = true;
        });
        var (home, statements) = await _app.Sql.RecordAsync(() => _app.Home.ReadAsync());

        Assert.True(interrupted, "2番めの文の直前に、割り込めていません(ホームを、いくつもの文に分けて読んでいない)。");
        Assert.Single(home.TodaysOrders);
        Assert.Equal(1, home.PendingShipmentCount);
        Assert.Empty(home.OutOfStockProducts);

        // 今日の受注・出荷待ち・在庫切れ・締めの予定(得意先・まだ請求していない売上・発行済みの請求書)の6つの文
        Assert.Equal(6, statements.Count);
        Assert.All(statements, statement => Assert.True(statement.Watched, "見張りの対象ではない DbContext で、文が走りました。"));
        Assert.All(statements, statement => Assert.Equal(IsolationLevel.RepeatableRead, statement.IsolationLevel));

        // 読み直すと、割り込ませた確定が見える
        var reread = await _app.Home.ReadAsync();
        Assert.Equal(2, reread.TodaysOrders.Count);
        Assert.Equal(2, reread.PendingShipmentCount);
        Assert.Equal(["P0012"], reread.OutOfStockProducts.Select(product => product.ProductCode));
    }

    private async Task AssertSchedulesAsync(DateOnly today, DateOnly twentieth, DateOnly endOfMonth)
    {
        var home = await _app.Home.ReadAsync();

        Assert.Equal(today, home.Today);
        Assert.Equal(
            [
                ("C0001", "みなも東町ストア", "20日", twentieth),
                ("C0002", "食堂みなも亭", "末日", endOfMonth),
                ("C0004", "みなも北町マート", "20日", twentieth),
                ("C0005", "居酒屋みなも浜", "末日", endOfMonth),
                ("C0007", "みなも南町ストア", "末日", endOfMonth),
                ("C0008", "洋食みなも軒", "20日", twentieth),
            ],
            home.ClosingSchedules.Select(schedule =>
                (schedule.CustomerCode, schedule.CustomerName, schedule.ClosingDay.ToString(), schedule.NextClosingDate)));
    }

    /// <summary>受注を作って確定する(通ることを確かめる)。受注の Id が新しい順に並ぶように、そのあと時計を1分進める。</summary>
    private async Task<Guid> ConfirmNewAsync(string customerCode, params (string ProductCode, int Quantity)[] lines)
    {
        var id = await _app.SaveDraftAsync(customerCode, lines);
        var confirmed = await _app.ConfirmAsync(id);
        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        return id;
    }

    /// <summary>受注を開いて、その版のまま取り消す(通ることを確かめる)。</summary>
    private async Task CancelOrderAsync(Guid orderId)
    {
        var opened = await _app.SalesOrders.FindAsync(orderId);
        var cancelled = await _app.SalesOrders.CancelAsync(orderId, opened!.Version, TestApp.OfficeClerk);
        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
    }

    /// <summary>受注の出荷待ちの出荷を、倉庫が確定する(通ることを確かめる)。</summary>
    private async Task ShipAsync(Guid orderId)
    {
        var orderNumber = (await _app.SalesOrders.FindAsync(orderId))!.Number;
        var pending = (await _app.Shipments.ListPendingAsync()).Single(shipment => shipment.SalesOrderNumber == orderNumber);
        var shipped = await _app.ConfirmShipmentAsync(pending.Id);
        Assert.True(shipped.IsSuccess, shipped.Error?.Message);
    }

    /// <summary>締めの見込みを開き、見ていた売上のまま、締めの請求書を出す(通ることを確かめる)。</summary>
    private async Task IssueClosingAsync(string customerCode)
    {
        var target = (await _app.Invoices.ListClosingTargetsAsync()).Single(candidate => candidate.CustomerCode == customerCode);
        var issued = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(target.CustomerId, target.ClosingDate, target.Sales.Select(sale => sale.SaleId).ToList()),
            TestApp.OfficeClerk);
        Assert.True(issued.IsSuccess, issued.Error?.Message);
    }

    /// <summary>時計を、その時刻まで進める(戻せない)。</summary>
    private void AdvanceTo(DateTimeOffset time)
    {
        var now = _app.Clock.GetUtcNow();
        Assert.True(time >= now, $"時計は戻せません({now:O} → {time:O})。");
        _app.Clock.Advance(time - now);
    }
}
