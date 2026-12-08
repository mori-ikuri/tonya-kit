using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TonyaKit.Application;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.Sales;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 売上と納品書(docs/phase-1.md 1-2 の手順5)。
/// 売上は、出荷の確定で、出荷1回につき1件立つ。番号の頭は SA。明細は出荷の明細から作り、
/// 行の金額 = 数量 × 単価を、会社の設定の端数処理で丸める。消費税は、売上では計算しない。
/// 見本の会社の設定の端数処理は、切り捨て。テストの時計の初めは、日本時間の 2026/01/05。
/// </summary>
public sealed class SaleTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "出荷を確定すると、売上が1件立つ。番号は SA、売上の日は出荷日、明細と金額は出荷の明細と受注の単価から")]
    public async Task Confirming_a_shipment_records_a_sale()
    {
        // P0013 は、得意先Aの単価(70.50)。70.50 × 3 = 211.5 は、切り捨てで 211
        var shipmentId = await ShipNewAsync("C0001", ("P0001", 24), ("P0013", 3));

        Assert.Equal(
            ["SA-2601-0001:SH-2601-0001:SO-2601-0001:C0001:2026-01-05"],
            await _app.QueryStringsAsync(
                """
                SELECT sa.number || ':' || sh.number || ':' || so.number || ':' || c.code || ':' || sa.sales_date
                FROM sales sa
                JOIN shipments sh ON sh.id = sa.shipment_id
                JOIN sales_orders so ON so.id = sa.sales_order_id
                JOIN customers c ON c.id = sa.customer_id
                """));
        Assert.Equal(["1:P0001:24:89.50:2148", "2:P0013:3:70.50:211"], await SaleLinesAsync());

        // 売上は、確定した出荷を指している
        Assert.Equal([shipmentId.ToString()], await _app.QueryStringsAsync("SELECT shipment_id::text FROM sales"));
    }

    [Theory(DisplayName = "行の金額の端数は、会社の設定の端数処理で丸める(70.50 × 3 = 211.5)")]
    [InlineData(RoundingMode.Floor, "211")]
    [InlineData(RoundingMode.HalfUp, "212")]
    [InlineData(RoundingMode.Ceiling, "212")]
    public async Task Line_amount_follows_the_company_rounding_mode(RoundingMode roundingMode, string expected)
    {
        await ChangeRoundingModeAsync(roundingMode);

        await ShipNewAsync("C0001", ("P0013", 3));

        Assert.Equal([$"1:P0013:3:70.50:{expected}"], await SaleLinesAsync());
    }

    [Fact(DisplayName = "分けて出荷すると、出荷ごとに売上が1件ずつ立つ。売上の日は、それぞれの出荷日(S07の出荷)")]
    public async Task Each_split_shipment_records_its_own_sale()
    {
        // 6本の注文に、在庫は4本。まず4本を出荷する
        var id = await ConfirmNewAsync("C0003", ("P0012", 6));
        var first = Assert.Single(await _app.Shipments.ListPendingAsync());
        _app.Clock.Advance(TimeSpan.FromHours(1));
        Assert.True((await _app.ConfirmShipmentAsync(first.Id)).IsSuccess);

        // 2日後に5本足すと、残りの2本を引き当て直すので、それを出荷する
        _app.Clock.Advance(TimeSpan.FromDays(2));
        await _app.Stock.AddStockAsync("P0012", 5);
        var second = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.True((await _app.ConfirmShipmentAsync(second.Id)).IsSuccess);

        Assert.Equal(SalesOrderStatus.Shipped, (await _app.SalesOrders.FindAsync(id))!.Status);
        Assert.Equal(
            ["SA-2601-0001:SH-2601-0001:2026-01-05:4:392", "SA-2601-0002:SH-2601-0002:2026-01-07:2:196"],
            await _app.QueryStringsAsync(
                """
                SELECT sa.number || ':' || sh.number || ':' || sa.sales_date || ':' || l.quantity || ':' || l.amount
                FROM sales sa
                JOIN shipments sh ON sh.id = sa.shipment_id
                JOIN sale_lines l ON l.sale_id = sa.id
                ORDER BY sa.number
                """));
    }

    [Fact(DisplayName = "2人が同じ出荷を確定して、2人目が「ぶつかった」になったときは、売上は1件だけ")]
    public async Task Conflicting_confirmation_records_no_second_sale()
    {
        await ConfirmNewAsync("C0001", ("P0001", 24));
        var shipmentId = Assert.Single(await _app.Shipments.ListPendingAsync()).Id;
        var first = await _app.Shipments.FindAsync(shipmentId);
        var second = await _app.Shipments.FindAsync(shipmentId);

        Assert.True((await _app.Shipments.ConfirmAsync(shipmentId, first!.Version, TestApp.WarehouseWorker)).IsSuccess);
        var conflicted = await _app.Shipments.ConfirmAsync(shipmentId, second!.Version, TestApp.WarehouseWorker);

        Assert.Equal(ApplicationErrors.Conflict, conflicted.Error);
        Assert.Equal(["SA-2601-0001"], await _app.QueryStringsAsync("SELECT number FROM sales"));
    }

    [Fact(DisplayName = "出荷1回につき、売上は1件。同じ出荷の売上を2件めに足そうとすると、DBが断り「ぶつかった」になる")]
    public async Task Second_sale_for_the_same_shipment_is_refused()
    {
        var shipmentId = await ShipNewAsync("C0001", ("P0001", 24));

        await using var unitOfWork = _app.Get<IUnitOfWorkFactory>().Begin();
        var shipment = await unitOfWork.Shipments.FindAsync(shipmentId);
        var order = await unitOfWork.SalesOrders.FindAsync(shipment!.SalesOrderId);
        var taxCategories = await unitOfWork.Sales.GetTaxCategoriesAsync(order!.Lines.Select(line => line.ProductId).ToList());
        var duplicate = Sale.CreateFor(
            shipment, order, taxCategories, Guid.CreateVersion7(), "SA-2601-9999", RoundingMode.Floor);
        unitOfWork.Sales.Add(duplicate.Value);

        var saved = await unitOfWork.SaveChangesAsync();

        Assert.Equal(ApplicationErrors.Conflict, saved.Error);
        Assert.Equal(["SA-2601-0001"], await _app.QueryStringsAsync("SELECT number FROM sales"));
    }

    [Fact(DisplayName = "受注を取り消したあとの出荷の確定では、売上は立たない")]
    public async Task Cancelled_order_records_no_sale()
    {
        var id = await ConfirmNewAsync("C0001", ("P0001", 24));
        var shipmentId = Assert.Single(await _app.Shipments.ListPendingAsync()).Id;
        var order = await _app.SalesOrders.FindAsync(id);
        Assert.True((await _app.SalesOrders.CancelAsync(id, order!.Version, TestApp.OfficeClerk)).IsSuccess);

        var confirmed = await _app.ConfirmShipmentAsync(shipmentId);

        Assert.Equal(SalesErrors.ShipmentCancelled, confirmed.Error);
        Assert.Empty(await _app.QueryStringsAsync("SELECT number FROM sales"));
        Assert.Null(await _app.Sales.FindDeliveryNoteAsync(shipmentId));
    }

    [Fact(DisplayName = "売上が立ったことは、監査の記録に「作成」として、明細と金額つきで残る")]
    public async Task Sale_is_recorded_in_the_audit_log()
    {
        await ShipNewAsync("C0001", ("P0001", 24));

        await using var db = _app.CreateDbContext();
        var log = await db.AuditLogs.AsNoTracking()
            .SingleAsync(candidate => candidate.TargetType == AuditTargetType.Sale);
        Assert.Equal(AuditAction.Create, log.Action);
        Assert.Equal("SA-2601-0001", log.TargetNumber);
        Assert.Equal(TestApp.WarehouseWorker.UserId, log.ActorUserId);
        Assert.Null(log.Before);
        Assert.Contains("\"Amount\": 2148", log.After);
        Assert.Contains("\"TaxCategory\": \"Reduced\"", log.After);
    }

    [Fact(DisplayName = "売上の明細には、売上を立てるときの商品の税率の区分(軽減・標準)を写す。金額は税抜のまま")]
    public async Task Sale_lines_copy_the_tax_category_of_the_products()
    {
        // 緑茶は軽減、食器用洗剤は標準
        await ShipNewAsync("C0001", ("P0001", 24), ("P0008", 6));

        Assert.Equal(["1:P0001:Reduced", "2:P0008:Standard"], await SaleLineTaxCategoriesAsync());

        // 消費税額は、売上では計算しない(合計は、行の金額(税抜)の合計)
        Assert.Equal(3216m, Assert.Single(await _app.Sales.ListAsync()).TotalAmount);
    }

    [Fact(DisplayName = "あとで商品の税率の区分が変わっても、立てた売上の明細は変わらない。次に立てる売上には、変わったあとの区分を写す")]
    public async Task Changing_the_product_tax_category_later_keeps_recorded_sales()
    {
        await ShipNewAsync("C0001", ("P0001", 24));

        // 商品の区分が変わる(商品を直す画面は、まだ無いので、DBをじかに変える)
        await _app.ExecuteAsync("UPDATE products SET tax_category = 'Standard' WHERE code = 'P0001'");
        _app.Clock.Advance(TimeSpan.FromDays(1));
        await ShipNewAsync("C0001", ("P0001", 24));

        Assert.Equal(
            ["SA-2601-0001:P0001:Reduced", "SA-2601-0002:P0001:Standard"],
            await _app.QueryStringsAsync(
                """
                SELECT sa.number || ':' || p.code || ':' || l.tax_category
                FROM sale_lines l JOIN sales sa ON sa.id = l.sale_id JOIN products p ON p.id = l.product_id
                ORDER BY sa.number, l.line_number
                """));
    }

    [Fact(DisplayName = "区分を足す前に立てた売上の明細(期1-2の途中のDB)には、マイグレーションで、商品の今の区分が入る")]
    public async Task Migration_fills_the_tax_category_of_existing_sale_lines()
    {
        // 売上を立ててから、区分を足すマイグレーションの1つ前まで戻す(明細に区分の列が無いDBにする)
        await ShipNewAsync("C0001", ("P0001", 24), ("P0008", 6));
        await using (var db = _app.CreateDbContext())
        {
            var migrations = db.Database.GetMigrations().ToList();
            var previous = migrations[
                migrations.FindIndex(name => name.EndsWith("_AddSaleLineTaxCategory", StringComparison.Ordinal)) - 1];
            await db.GetService<IMigrator>().MigrateAsync(previous);
        }

        Assert.Empty(await TaxCategoryColumnAsync());

        // 残りのマイグレーションを当てる
        await _app.PrepareDatabaseAsync();

        Assert.Equal(["1:P0001:Reduced", "2:P0008:Standard"], await SaleLineTaxCategoriesAsync());

        // 入れたあとは、区分の無い明細を許さない
        Assert.Equal(["NO"], await TaxCategoryColumnAsync());
    }

    [Fact(DisplayName = "売上の一覧は、新しい順に、売上の日・得意先・受注・出荷(納品書)・金額(税抜)を返す")]
    public async Task Sales_are_listed_newest_first()
    {
        await ShipNewAsync("C0001", ("P0001", 24), ("P0013", 3));
        _app.Clock.Advance(TimeSpan.FromDays(1));
        await ShipNewAsync("C0002", ("P0007", 2));

        var sales = await _app.Sales.ListAsync();

        // 得意先Bの清酒は、得意先Bの単価(1,880円)
        Assert.Equal(
            [
                ("SA-2601-0002", new DateOnly(2026, 1, 6), "食堂みなも亭", "SO-2601-0002", "SH-2601-0002", 3760m),
                ("SA-2601-0001", new DateOnly(2026, 1, 5), "みなも東町ストア", "SO-2601-0001", "SH-2601-0001", 2359m),
            ],
            sales.Select(sale => (
                sale.Number, sale.SalesDate, sale.CustomerName, sale.SalesOrderNumber, sale.ShipmentNumber, sale.TotalAmount)));
    }

    [Fact(DisplayName = "納品書は、出荷の番号(SH)で、得意先・納品先・発行元と、売上の明細と金額(税抜)を載せる")]
    public async Task Delivery_note_shows_the_sale_of_the_shipment()
    {
        var shipmentId = await ShipNewAsync("C0001", ("P0001", 24), ("P0013", 3));

        var note = await _app.Sales.FindDeliveryNoteAsync(shipmentId);

        Assert.NotNull(note);
        Assert.Equal("SH-2601-0001", note.Number);
        Assert.Equal(new DateOnly(2026, 1, 5), note.ShippedOn);
        Assert.Equal("SO-2601-0001", note.SalesOrderNumber);
        Assert.Equal("みなも東町ストア", note.CustomerName);
        Assert.Equal(("本店", "〒000-0000 架空県みなも市東町1-1"), (note.ShipToName, note.ShipToAddress));
        Assert.Equal(
            new DeliveryNoteIssuer("株式会社みなも商会", "〒000-0000 架空県みなも市港町1-2-3", "000-0000-0000"), note.Issuer);
        Assert.Equal(
            [
                new DeliveryNoteLine("P0001", "緑茶 500ml", 24, 89.50m, 2148m),
                new DeliveryNoteLine("P0013", "炭酸水 500ml", 3, 70.50m, 211m),
            ],
            note.Lines);
        Assert.Equal(2359m, note.TotalAmount);
    }

    [Fact(DisplayName = "まだ確定していない出荷と、無い出荷には、納品書が無い")]
    public async Task Delivery_note_needs_a_confirmed_shipment()
    {
        await ConfirmNewAsync("C0001", ("P0001", 24));
        var pendingId = Assert.Single(await _app.Shipments.ListPendingAsync()).Id;

        Assert.Null(await _app.Sales.FindDeliveryNoteAsync(pendingId));
        Assert.Null(await _app.Sales.FindDeliveryNoteAsync(Guid.CreateVersion7()));
    }

    /// <summary>新しい受注を作って確定し、その Id を返す。</summary>
    private async Task<Guid> ConfirmNewAsync(string customerCode, params (string ProductCode, int Quantity)[] lines)
    {
        var id = await _app.SaveDraftAsync(customerCode, lines);
        var confirmed = await _app.ConfirmAsync(id);
        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        return id;
    }

    /// <summary>新しい受注を作って確定し、その出荷を確定して、出荷の Id を返す。</summary>
    private async Task<Guid> ShipNewAsync(string customerCode, params (string ProductCode, int Quantity)[] lines)
    {
        await ConfirmNewAsync(customerCode, lines);
        var shipmentId = Assert.Single(await _app.Shipments.ListPendingAsync()).Id;
        var shipped = await _app.ConfirmShipmentAsync(shipmentId);
        Assert.True(shipped.IsSuccess, shipped.Error?.Message);
        return shipmentId;
    }

    /// <summary>売上の明細を「行:商品:数量:単価:金額」で返す。</summary>
    private Task<List<string>> SaleLinesAsync() => _app.QueryStringsAsync(
        """
        SELECT l.line_number || ':' || p.code || ':' || l.quantity || ':' || l.unit_price || ':' || l.amount
        FROM sale_lines l JOIN products p ON p.id = l.product_id
        ORDER BY l.line_number
        """);

    /// <summary>売上の明細を「行:商品:税率の区分」で返す。</summary>
    private Task<List<string>> SaleLineTaxCategoriesAsync() => _app.QueryStringsAsync(
        """
        SELECT l.line_number || ':' || p.code || ':' || l.tax_category
        FROM sale_lines l JOIN products p ON p.id = l.product_id
        ORDER BY l.line_number
        """);

    /// <summary>売上の明細の、税率の区分の列が空を許すか(YES・NO)。列が無ければ、空の一覧。</summary>
    private Task<List<string>> TaxCategoryColumnAsync() => _app.QueryStringsAsync(
        """
        SELECT is_nullable::text
        FROM information_schema.columns
        WHERE table_name = 'sale_lines' AND column_name = 'tax_category'
        """);

    /// <summary>会社の設定の端数処理を、管理者が「会社の設定」の画面で変えたのと同じように変える。</summary>
    private async Task ChangeRoundingModeAsync(RoundingMode roundingMode)
    {
        var settings = _app.Get<CompanySettingsService>();
        var current = await settings.FindAsync();
        Assert.NotNull(current);
        var saved = await settings.SaveAsync(
            new CompanySettingsUpdate(
                current.Version,
                current.CompanyName,
                current.Address,
                current.Phone,
                current.RegistrationNumber,
                roundingMode),
            CompanySettingsTests.Admin);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
    }
}
