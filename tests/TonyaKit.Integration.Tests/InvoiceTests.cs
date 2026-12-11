using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.Billing;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Billing;
using TonyaKit.Domain.MasterData;
using TonyaKit.Infrastructure.Persistence;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 請求書(docs/phase-1.md 1-3 の手順8)。
/// 締め請求は、締めの日までの、まだ請求していない売上(前の期間の残りも含む)をまとめて1枚にする。都度請求は、売上1件につき1枚。
/// 番号の頭は IV で、番号の行を、発行と同じ作業のまとまりで進めて採る(欠番を作らない)。
/// 消費税は、請求書1枚につき、税率ごとに差し引きの合計に1回だけかけて、会社の設定の端数処理(見本は切り捨て)で丸める。
/// テストの時計の初めは、日本時間の 2026/01/05。得意先A(C0001)は20日締め・翌月末、得意先C(C0003)は都度請求・翌月末。
/// </summary>
public sealed class InvoiceTests : IAsyncLifetime
{
    private static readonly DateOnly January20 = new(2026, 1, 20);

    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "締めの見込みは、締め請求の得意先ごとに、今日までに来たいちばん新しい締めの日と期間・その日までの、まだ請求していない売上")]
    public async Task Closing_targets_show_the_latest_closing_of_each_closing_customer()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24), ("P0008", 24));
        AdvanceTo(January20);

        var targets = await _app.Invoices.ListClosingTargetsAsync();

        // 都度請求の得意先(C0003・C0006)は、締めの見込みに出ない
        Assert.Equal(["C0001", "C0002", "C0004", "C0005", "C0007", "C0008"], targets.Select(target => target.CustomerCode));
        var customerA = targets[0];
        Assert.Equal((new DateOnly(2025, 12, 21), January20), (customerA.PeriodStart, customerA.ClosingDate));
        Assert.Equal([saleId], customerA.Sales.Select(sale => sale.SaleId));
        Assert.Equal(6420m, customerA.TotalAmount);
        Assert.True(customerA.CanIssue);

        // 月末締めの得意先Bは、1/20 には、12/31 の締めがいちばん新しい(その日までの売上は無い)
        var customerB = targets[1];
        Assert.Equal((new DateOnly(2025, 12, 1), new DateOnly(2025, 12, 31)), (customerB.PeriodStart, customerB.ClosingDate));
        Assert.Empty(customerB.Sales);
        Assert.False(customerB.CanIssue);
    }

    [Fact(DisplayName = "締めの請求書を出すと、番号は IV で、期間・期日・発行元と登録番号・宛名と住所・売上の行・税率ごとの合計と消費税額が載る")]
    public async Task Issuing_a_closing_invoice_records_its_contents()
    {
        // 緑茶(軽減8%)は 89.50 × 24 = 2148、食器用洗剤(標準10%)は 178 × 24 = 4272
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24), ("P0008", 24));
        AdvanceTo(January20);

        var issued = await IssueClosingAsync("C0001", January20);

        Assert.Equal("IV-2601-0001", issued.Number);
        var invoice = await _app.Invoices.FindAsync(issued.Id);
        Assert.NotNull(invoice);
        Assert.Equal((InvoiceStatus.Issued, BillingMethod.Closing), (invoice.Status, invoice.BillingMethod));

        // 期日は、締めの日(1/20)の翌月末
        Assert.Equal(
            (January20, (DateOnly?)new DateOnly(2025, 12, 21), (DateOnly?)January20, new DateOnly(2026, 2, 28)),
            (invoice.IssueDate, invoice.PeriodStart, invoice.ClosingDate, invoice.DueDate));
        Assert.Equal(
            new InvoiceIssuer("株式会社みなも商会", "〒000-0000 架空県みなも市港町1-2-3", "000-0000-0000", "T0000000000001"),
            invoice.Issuer);
        Assert.Equal(RoundingMode.Floor, invoice.RoundingMode);
        Assert.Equal(("みなも東町ストア", "〒000-0000 架空県みなも市東町1-1"), (invoice.CustomerName, invoice.BillingAddress));
        Assert.Equal(
            [
                "1:SA-2601-0001:Shipment:2026-01-05:P0001:緑茶 500ml:24:89.50:2148:Reduced:8",
                "2:SA-2601-0001:Shipment:2026-01-05:P0008:食器用洗剤 詰替:24:178.00:4272:Standard:10",
            ],
            invoice.Lines.Select(DescribeLine));
        Assert.Equal([true, false], invoice.Lines.Select(line => line.IsReducedRate));

        // 税率ごとに、差し引きの合計に1回だけかけて、切り捨てる(10%:4272 → 427.2 → 427/8%:2148 → 171.84 → 171)
        Assert.Equal(
            [
                new InvoiceDetailTax(TaxCategory.Standard, 10m, 4272m, 427m),
                new InvoiceDetailTax(TaxCategory.Reduced, 8m, 2148m, 171m),
            ],
            invoice.TaxSummaries);
        Assert.Equal((6420m, 598m, 7018m), (invoice.TaxableAmount, invoice.TaxAmount, invoice.TotalAmount));
        Assert.Equal(["IV-2601-0001:Issued:"], invoice.History.Select(DescribeHistory));
        Assert.True(invoice.CanCancel);

        // 締めの見込みは、発行済みの請求書を指し、請求する売上は残らない
        var target = await ClosingTargetAsync("C0001");
        Assert.Equal(new InvoiceReference(issued.Id, "IV-2601-0001"), target.Issued);
        Assert.Empty(target.Sales);
        Assert.False(target.CanIssue);
        Assert.Equal(
            ["IV-2601-0001:Issued:Closing:みなも東町ストア:7018"],
            (await _app.Invoices.ListAsync()).Select(summary =>
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{summary.Number}:{summary.Status}:{summary.BillingMethod}:{summary.CustomerName}:{summary.TotalAmount:0}")));

        // 発行は、監査の記録に「発行」として、金額と入れた売上つきで残る
        await using var db = _app.CreateDbContext();
        var log = await db.AuditLogs.AsNoTracking()
            .SingleAsync(candidate => candidate.TargetType == AuditTargetType.Invoice);
        Assert.Equal((AuditAction.Issue, issued.Id, "IV-2601-0001"), (log.Action, log.TargetId, log.TargetNumber));
        Assert.Equal(TestApp.OfficeClerk.UserId, log.ActorUserId);
        Assert.Null(log.Before);
        Assert.Contains("\"TotalAmount\": 7018", log.After);
        Assert.Contains(saleId.ToString(), log.After);
    }

    [Fact(DisplayName = "同じ締めの日の請求書は、取り消すまで2枚目を出せない")]
    public async Task Second_invoice_for_the_same_closing_is_refused()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        await IssueClosingAsync("C0001", January20);

        var second = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(await _app.CustomerIdAsync("C0001"), January20, []), TestApp.OfficeClerk);

        Assert.Equal(BillingErrors.ClosingAlreadyIssued, second.Error);
        Assert.Single(await _app.Invoices.ListAsync());
    }

    [Fact(DisplayName = "締めの請求書には、締めの日までの、まだ請求していない売上が、前の期間の残りも含めて入る。締めの日のあとの売上は入らない")]
    public async Task Closing_invoice_takes_uninvoiced_sales_up_to_the_closing_date()
    {
        var january5 = await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(new DateOnly(2026, 1, 25));
        var january25 = await _app.ShipNewAsync("C0001", ("P0008", 24));

        // 1/25 には、1/20 の締めがいちばん新しい。1/25 の売上は、まだ入らない
        var target = await ClosingTargetAsync("C0001");
        Assert.Equal(January20, target.ClosingDate);
        Assert.Equal([january5], target.Sales.Select(sale => sale.SaleId));

        // 1/20 の締めを出さないまま、2/20 になった。2/20 の締めには、1/5(前の期間の残り)と 1/25 の売上が入る
        AdvanceTo(new DateOnly(2026, 2, 20));
        target = await ClosingTargetAsync("C0001");
        Assert.Equal((new DateOnly(2026, 1, 21), new DateOnly(2026, 2, 20)), (target.PeriodStart, target.ClosingDate));
        Assert.Equal([january5, january25], target.Sales.Select(sale => sale.SaleId));

        var issued = await IssueClosingAsync("C0001", new DateOnly(2026, 2, 20));

        var invoice = await _app.Invoices.FindAsync(issued.Id);
        Assert.Equal("IV-2602-0001", invoice!.Number);
        Assert.Equal([new DateOnly(2026, 1, 5), new DateOnly(2026, 1, 25)], invoice.Lines.Select(line => line.SalesDate));
        Assert.Equal(new DateOnly(2026, 3, 31), invoice.DueDate);

        // 前の締めの日(1/20)の分は、もう請求する売上が無い
        var previous = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(target.CustomerId, January20, []), TestApp.OfficeClerk);
        Assert.Equal(BillingErrors.NoSalesToInvoice, previous.Error);
    }

    [Fact(DisplayName = "都度請求の請求書は、売上1件につき1枚。期間は無く、期日は請求の日から数える。同じ売上では2枚目を出せない")]
    public async Task Per_sale_invoice_is_issued_for_each_sale()
    {
        var saleId = await _app.ShipNewAsync("C0003", ("P0001", 24));
        Assert.Equal(
            [(saleId, "みなも西口商店", 2148m)],
            (await _app.Invoices.ListPerSaleTargetsAsync()).Select(sale => (sale.SaleId, sale.CustomerName, sale.TotalAmount)));

        var issued = await IssuePerSaleAsync(saleId);

        var invoice = await _app.Invoices.FindAsync(issued.Id);
        Assert.Equal(("IV-2601-0001", BillingMethod.PerSale), (invoice!.Number, invoice.BillingMethod));

        // 期日は、請求の日(1/5)の翌月末
        Assert.Equal(
            (new DateOnly(2026, 1, 5), (DateOnly?)null, (DateOnly?)null, new DateOnly(2026, 2, 28)),
            (invoice.IssueDate, invoice.PeriodStart, invoice.ClosingDate, invoice.DueDate));
        Assert.Equal(("みなも西口商店", "〒000-0000 架空県みなも市西口3-8"), (invoice.CustomerName, invoice.BillingAddress));
        Assert.Equal([new InvoiceDetailTax(TaxCategory.Reduced, 8m, 2148m, 171m)], invoice.TaxSummaries);
        Assert.Equal(2319m, invoice.TotalAmount);
        Assert.Empty(await _app.Invoices.ListPerSaleTargetsAsync());

        var second = await _app.Invoices.IssuePerSaleAsync(new PerSaleInvoiceRequest(saleId), TestApp.OfficeClerk);
        Assert.Equal(BillingErrors.SaleAlreadyInvoiced, second.Error);
    }

    [Fact(DisplayName = "都度請求の返品は、返品の売上で1枚出す(マイナスの請求書)。行に元の売上の番号と日を載せ、消費税額もマイナス")]
    public async Task Per_sale_return_is_invoiced_as_a_negative_invoice()
    {
        var saleId = await _app.ShipNewAsync("C0003", ("P0001", 24));
        await IssuePerSaleAsync(saleId);
        AdvanceTo(new DateOnly(2026, 1, 8));
        var returned = await _app.ReturnAsync(saleId, ("P0001", 2));
        Assert.True(returned.IsSuccess, returned.Error?.Message);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));

        var issued = await IssuePerSaleAsync(returned.Value.SaleId);

        var invoice = await _app.Invoices.FindAsync(issued.Id);
        Assert.Equal("IV-2601-0002", invoice!.Number);

        // 89.50 × 2 = 179 のマイナス。消費税額は、絶対値を切り捨ててから符号を戻す(-14.32 → -14)
        Assert.Equal(
            ["1:SA-2601-0002:Return:2026-01-08:P0001:緑茶 500ml:-2:89.50:-179:Reduced:8:SA-2601-0001:2026-01-05"],
            invoice.Lines.Select(line => string.Create(
                CultureInfo.InvariantCulture,
                $"{DescribeLine(line)}:{line.OriginalSaleNumber}:{line.OriginalSalesDate:yyyy-MM-dd}")));
        Assert.Equal([new InvoiceDetailTax(TaxCategory.Reduced, 8m, -179m, -14m)], invoice.TaxSummaries);
        Assert.Equal(-193m, invoice.TotalAmount);
    }

    [Fact(DisplayName = "締め請求の得意先の売上は都度請求の請求書にできず、都度請求の得意先は締めの請求書にできない。締めの日は得意先の締日に合わせ、来てから出す")]
    public async Task Invoice_follows_the_billing_terms_of_the_customer()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var customerA = await _app.CustomerIdAsync("C0001");

        var perSale = await _app.Invoices.IssuePerSaleAsync(new PerSaleInvoiceRequest(saleId), TestApp.OfficeClerk);
        var closing = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(await _app.CustomerIdAsync("C0003"), January20, []), TestApp.OfficeClerk);
        var wrongDay = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(customerA, new DateOnly(2026, 1, 31), [saleId]), TestApp.OfficeClerk);
        var notReached = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(customerA, new DateOnly(2026, 2, 20), [saleId]), TestApp.OfficeClerk);
        var noCustomer = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(Guid.NewGuid(), January20, []), TestApp.OfficeClerk);
        var noSale = await _app.Invoices.IssuePerSaleAsync(new PerSaleInvoiceRequest(Guid.NewGuid()), TestApp.OfficeClerk);

        Assert.Equal(BillingErrors.NotPerSaleCustomer, perSale.Error);
        Assert.Equal(BillingErrors.NotClosingCustomer, closing.Error);
        Assert.Equal(BillingErrors.InvalidClosingDate, wrongDay.Error);
        Assert.Equal(BillingErrors.ClosingDateNotReached, notReached.Error);
        Assert.Equal(ApplicationErrors.CustomerNotFound, noCustomer.Error);
        Assert.Equal(ApplicationErrors.SaleNotFound, noSale.Error);
        Assert.Empty(await _app.Invoices.ListAsync());
        Assert.Equal(["0"], await _app.QueryStringsAsync("SELECT last_serial::text FROM invoice_number_counters"));
    }

    [Fact(DisplayName = "締めの請求書を取り消して出し直すと、前の請求書は取消として残り、出し直した請求書は前を指して、あとから足した赤黒も入る")]
    public async Task Reissuing_a_closing_invoice_keeps_both_and_takes_the_corrections()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var first = await IssueClosingAsync("C0001", January20);

        // 単価のまちがいに気づいて、赤黒で直す(赤と黒の売上の日は、元の売上の日 = 1/5)
        var reversed = await _app.ReverseAsync(saleId, ("P0001", 85m));
        Assert.True(reversed.IsSuccess, reversed.Error?.Message);
        _app.Clock.Advance(TimeSpan.FromHours(1));
        var opened = await _app.Invoices.FindAsync(first.Id);

        var reissued = await _app.Invoices.ReissueAsync(
            await _app.ReissueRequestAsync(first.Id, opened!.Version), TestApp.OfficeClerk);

        Assert.True(reissued.IsSuccess, reissued.Error?.Message);
        Assert.Equal(("IV-2601-0001", "IV-2601-0002"), (reissued.Value.Cancelled.Number, reissued.Value.Issued.Number));

        // 前の請求書は、中身も番号もそのままで、取消になる
        var cancelled = await _app.Invoices.FindAsync(first.Id);
        Assert.Equal((InvoiceStatus.Cancelled, _app.Clock.GetUtcNow()), (cancelled!.Status, cancelled.CancelledAt));
        Assert.Equal(opened.Lines, cancelled.Lines);
        Assert.Equal(opened.TaxSummaries, cancelled.TaxSummaries);
        Assert.False(cancelled.CanCancel);

        // 出し直した請求書には、同じ締めの日までの、いまの売上(元の売上・赤・黒)が入る
        var invoice = await _app.Invoices.FindAsync(reissued.Value.Issued.Id);
        Assert.Equal((InvoiceStatus.Issued, (DateOnly?)January20), (invoice!.Status, invoice.ClosingDate));
        Assert.Equal(
            [
                "1:SA-2601-0001:Shipment:2026-01-05:P0001:緑茶 500ml:24:89.50:2148:Reduced:8",
                "2:SA-2601-0002:Reversal:2026-01-05:P0001:緑茶 500ml:-24:89.50:-2148:Reduced:8",
                "3:SA-2601-0003:Correction:2026-01-05:P0001:緑茶 500ml:24:85.00:2040:Reduced:8",
            ],
            invoice.Lines.Select(DescribeLine));

        // 8%:2148 - 2148 + 2040 = 2040 → 163.2 → 163
        Assert.Equal([new InvoiceDetailTax(TaxCategory.Reduced, 8m, 2040m, 163m)], invoice.TaxSummaries);
        Assert.Equal(["IV-2601-0001:Cancelled:", "IV-2601-0002:Issued:IV-2601-0001"], invoice.History.Select(DescribeHistory));
        Assert.Equal(invoice.History, cancelled.History);
        Assert.Equal(
            (await IdOfAsync(first.Number)).ToString(),
            (await _app.QueryStringsAsync("SELECT replaces_invoice_id::text FROM invoices WHERE number = 'IV-2601-0002'")).Single());

        // 締めの見込みは、出し直した請求書を指す
        var target = await ClosingTargetAsync("C0001");
        Assert.Equal(new InvoiceReference(invoice.Id, "IV-2601-0002"), target.Issued);
        Assert.Empty(target.Sales);

        // 監査の記録:発行(1枚目)・取り消し(1枚目)・発行(2枚目)
        Assert.Equal(["Cancel:IV-2601-0001", "Issue:IV-2601-0001", "Issue:IV-2601-0002"], await InvoiceAuditAsync());
    }

    [Fact(DisplayName = "都度請求の請求書を出し直すと、同じ売上で、いまの宛名と住所の請求書になる。前の請求書は、前の住所のまま取消で残る")]
    public async Task Reissuing_a_per_sale_invoice_takes_the_current_billing_address()
    {
        var saleId = await _app.ShipNewAsync("C0003", ("P0001", 24));
        var first = await IssuePerSaleAsync(saleId);
        await _app.ExecuteAsync("UPDATE customers SET billing_address = '〒000-0000 架空県みなも市西口3-9' WHERE code = 'C0003'");
        _app.Clock.Advance(TimeSpan.FromHours(1));
        var opened = await _app.Invoices.FindAsync(first.Id);

        var reissued = await _app.Invoices.ReissueAsync(
            await _app.ReissueRequestAsync(first.Id, opened!.Version), TestApp.OfficeClerk);

        Assert.True(reissued.IsSuccess, reissued.Error?.Message);
        var cancelled = await _app.Invoices.FindAsync(first.Id);
        var invoice = await _app.Invoices.FindAsync(reissued.Value.Issued.Id);
        Assert.Equal((InvoiceStatus.Cancelled, "〒000-0000 架空県みなも市西口3-8"), (cancelled!.Status, cancelled.BillingAddress));
        Assert.Equal((InvoiceStatus.Issued, "〒000-0000 架空県みなも市西口3-9"), (invoice!.Status, invoice.BillingAddress));
        Assert.Equal([saleId], invoice.Lines.Select(line => line.SaleId));
        Assert.Equal(cancelled.TotalAmount, invoice.TotalAmount);
        Assert.Equal(["IV-2601-0001:Cancelled:", "IV-2601-0002:Issued:IV-2601-0001"], invoice.History.Select(DescribeHistory));
        Assert.Empty(await _app.Invoices.ListPerSaleTargetsAsync());
    }

    [Fact(DisplayName = "締めの請求書の出し直しの確かめには、出し直した請求書に入る売上(前の請求書の売上と、発行のあとに立った、その期間の売上)が並ぶ。確かめを開いたあとに、その期間の売上が立つと「ぶつかった」になり、何も変わらない。並べ直した売上で頼めば通り、新しい売上も入る")]
    public async Task Closing_reissue_conflicts_with_a_sale_added_after_the_confirmation_opened()
    {
        // 1/5 に緑茶を出荷し、1/20 に締めの請求書を出す。そのあとで、緑茶の単価を赤黒で直す(赤と黒は、元の売上の日 1/5 に立つ)
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var first = await IssueClosingAsync("C0001", January20);
        Assert.True((await _app.ReverseAsync(saleId, ("P0001", 85m))).IsSuccess);
        _app.Clock.Advance(TimeSpan.FromHours(1));

        // 請求書を開き、出し直しの確かめを開く
        var opened = await _app.Invoices.FindAsync(first.Id);
        var confirmed = await _app.ReissueRequestAsync(first.Id, opened!.Version);
        Assert.Equal(
            ["SA-2601-0001:Shipment:2026-01-05:2148", "SA-2601-0002:Reversal:2026-01-05:-2148", "SA-2601-0003:Correction:2026-01-05:2040"],
            (await _app.Invoices.ListReissueSalesAsync(first.Id)).Select(DescribeSale));

        // 確かめを開いたあとに、ほかの人が、同じ期間(1/20 まで)の売上を立てる。請求書の版は進まない
        await _app.ShipNewAsync("C0001", ("P0008", 24));
        Assert.Equal(opened.Version, (await _app.Invoices.FindAsync(first.Id))!.Version);
        var before = await InvoiceRowsAsync();

        var stale = await _app.Invoices.ReissueAsync(confirmed, TestApp.OfficeClerk);

        // 確かめで見ていた売上と違うので「ぶつかった」。取り消しも発行も、番号も写しも、何も変わらない
        Assert.Equal(ApplicationErrors.Conflict, stale.Error);
        Assert.Equal(before, await InvoiceRowsAsync());
        Assert.Equal(["1"], await _app.QueryStringsAsync("SELECT count(*)::text FROM stored_documents"));
        Assert.Equal(["Issue:IV-2601-0001"], await InvoiceAuditAsync());

        // 確かめを開き直すと、立った売上も並ぶ。並べ直した売上で頼めば通り、出し直した請求書に入る
        var reopened = await _app.ReissueRequestAsync(first.Id, opened.Version);
        Assert.Equal(
            ["SA-2601-0001", "SA-2601-0002", "SA-2601-0003", "SA-2601-0004"],
            (await _app.Invoices.ListReissueSalesAsync(first.Id)).Select(sale => sale.Number));

        var reissued = await _app.Invoices.ReissueAsync(reopened, TestApp.OfficeClerk);

        Assert.True(reissued.IsSuccess, reissued.Error?.Message);
        var invoice = await _app.Invoices.FindAsync(reissued.Value.Issued.Id);
        Assert.Equal(
            ["SA-2601-0001", "SA-2601-0002", "SA-2601-0003", "SA-2601-0004"],
            invoice!.Lines.Select(line => line.SaleNumber));

        // 締めの日のあとの売上は並ばない。取り消した請求書には、もう並ぶ売上が無い(どれも出し直した請求書に入っている)
        AdvanceTo(January20.AddDays(1));
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        Assert.Equal(
            ["SA-2601-0001", "SA-2601-0002", "SA-2601-0003", "SA-2601-0004"],
            (await _app.Invoices.ListReissueSalesAsync(invoice.Id)).Select(sale => sale.Number));
        Assert.Empty(await _app.Invoices.ListReissueSalesAsync(first.Id));
    }

    [Fact(DisplayName = "都度請求の請求書の出し直しの確かめに並ぶのは、その請求書の売上(同じ1件)だけ。並ぶ売上と違う売上で頼むと「ぶつかった」になる")]
    public async Task Per_sale_reissue_lists_only_its_own_sale()
    {
        var saleId = await _app.ShipNewAsync("C0003", ("P0001", 24));
        var first = await IssuePerSaleAsync(saleId);
        var otherSaleId = await _app.ShipNewAsync("C0003", ("P0008", 24));
        var opened = await _app.Invoices.FindAsync(first.Id);

        // 同じ得意先の、まだ請求していない売上は並ばない(都度請求は、売上1件につき1枚)
        Assert.Equal([saleId], (await _app.Invoices.ListReissueSalesAsync(first.Id)).Select(sale => sale.SaleId));

        var withOther = await _app.Invoices.ReissueAsync(
            new InvoiceReissueRequest(first.Id, opened!.Version, [saleId, otherSaleId]), TestApp.OfficeClerk);
        var withNone = await _app.Invoices.ReissueAsync(
            new InvoiceReissueRequest(first.Id, opened.Version, []), TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, withOther.Error);
        Assert.Equal(ApplicationErrors.Conflict, withNone.Error);
        Assert.Equal(["IV-2601-0001:Issued"], (await _app.Invoices.ListAsync()).Select(summary => $"{summary.Number}:{summary.Status}"));

        var reissued = await _app.Invoices.ReissueAsync(
            await _app.ReissueRequestAsync(first.Id, opened.Version), TestApp.OfficeClerk);

        Assert.True(reissued.IsSuccess, reissued.Error?.Message);
        Assert.Equal([saleId], (await _app.Invoices.FindAsync(reissued.Value.Issued.Id))!.Lines.Select(line => line.SaleId));
        Assert.Equal([otherSaleId], (await _app.Invoices.ListPerSaleTargetsAsync()).Select(sale => sale.SaleId));

        // 無い請求書には、並ぶ売上も無い
        Assert.Empty(await _app.Invoices.ListReissueSalesAsync(Guid.NewGuid()));
    }

    [Fact(DisplayName = "請求書を取り消すと、入れていた売上は、まだ請求していない売上に戻り、次の番号で出せる(取り消した請求書と番号は残る)")]
    public async Task Cancelled_invoice_returns_its_sales_to_the_uninvoiced_sales()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var first = await IssueClosingAsync("C0001", January20);
        var opened = await _app.Invoices.FindAsync(first.Id);

        var cancelled = await _app.Invoices.CancelAsync(
            new InvoiceCancelRequest(first.Id, opened!.Version), TestApp.OfficeClerk);

        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
        Assert.Equal(new InvoiceCancelled(first.Id, "IV-2601-0001"), cancelled.Value);
        var target = await ClosingTargetAsync("C0001");
        Assert.Null(target.Issued);
        Assert.Equal([saleId], target.Sales.Select(sale => sale.SaleId));
        Assert.True(target.CanIssue);

        _app.Clock.Advance(TimeSpan.FromHours(1));
        var second = await IssueClosingAsync("C0001", January20);

        // 出し直し(取り消して出し直す)ではないので、前の請求書は指さない。履歴には、同じ締めの日の2枚が出る
        Assert.Equal("IV-2601-0002", second.Number);
        var invoice = await _app.Invoices.FindAsync(second.Id);
        Assert.Equal(["IV-2601-0001:Cancelled:", "IV-2601-0002:Issued:"], invoice!.History.Select(DescribeHistory));
        Assert.Equal(
            ["IV-2601-0002:Issued", "IV-2601-0001:Cancelled"],
            (await _app.Invoices.ListAsync()).Select(summary => $"{summary.Number}:{summary.Status}"));

        // 取り消しは、監査の記録に、取り消す前と後の中身つきで残る
        await using var db = _app.CreateDbContext();
        var log = await db.AuditLogs.AsNoTracking()
            .SingleAsync(candidate => candidate.TargetType == AuditTargetType.Invoice && candidate.Action == AuditAction.Cancel);
        Assert.Equal((first.Id, "IV-2601-0001"), (log.TargetId, log.TargetNumber));
        Assert.Contains("\"Status\": \"Issued\"", log.Before);
        Assert.Contains("\"Status\": \"Cancelled\"", log.After);
    }

    [Fact(DisplayName = "請求書の番号は、出せなかったとき(ぶつかった・請求する売上が無い・登録番号が無い)には進まない(欠番を作らない)")]
    public async Task Failed_issues_do_not_use_up_invoice_numbers()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        var perSaleId = await _app.ShipNewAsync("C0003", ("P0001", 24));
        AdvanceTo(January20);

        // 画面で見ていた売上と、いまの売上が違う(画面を開いたあとに、売上が立った)
        var stale = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(await _app.CustomerIdAsync("C0001"), January20, []), TestApp.OfficeClerk);

        // 請求する売上が無い(得意先Bの 12/31 の締め)
        var empty = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(await _app.CustomerIdAsync("C0002"), new DateOnly(2025, 12, 31), []), TestApp.OfficeClerk);

        // 会社の設定に、登録番号が無い
        await _app.ExecuteAsync("UPDATE company_settings SET registration_number = NULL");
        var noRegistration = await _app.Invoices.IssuePerSaleAsync(new PerSaleInvoiceRequest(perSaleId), TestApp.OfficeClerk);
        await _app.ExecuteAsync("UPDATE company_settings SET registration_number = 'T0000000000001'");

        Assert.Equal(ApplicationErrors.Conflict, stale.Error);
        Assert.Equal(BillingErrors.NoSalesToInvoice, empty.Error);
        Assert.Equal(BillingErrors.RegistrationNumberRequired, noRegistration.Error);
        Assert.Empty(await _app.Invoices.ListAsync());
        Assert.Equal(["0"], await _app.QueryStringsAsync("SELECT last_serial::text FROM invoice_number_counters"));
        Assert.Empty(await _app.QueryStringsAsync("SELECT id::text FROM stored_documents"));

        var first = await IssueClosingAsync("C0001", January20);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await IssuePerSaleAsync(perSaleId);

        Assert.Equal(("IV-2601-0001", "IV-2601-0002"), (first.Number, second.Number));
        Assert.Equal(["2"], await _app.QueryStringsAsync("SELECT last_serial::text FROM invoice_number_counters"));
    }

    [Fact(DisplayName = "同じ締めの請求書を2人が同時に出すと、あとの人は「ぶつかった」になる。請求書は1枚だけで、番号も1つだけ進む")]
    public async Task Concurrent_closing_issues_make_one_invoice()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var request = new ClosingInvoiceRequest(await _app.CustomerIdAsync("C0001"), January20, [saleId]);

        // 読み出しを終えて保存する直前に、ほかの人が同じ締めの請求書を出す
        _app.Interruptions.BeforeNextSave(async () =>
        {
            var other = await _app.Invoices.IssueClosingAsync(request, TestApp.OfficeClerk);
            Assert.True(other.IsSuccess, other.Error?.Message);
        });

        var result = await _app.Invoices.IssueClosingAsync(request, TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, result.Error);
        Assert.Equal(["IV-2601-0001"], (await _app.Invoices.ListAsync()).Select(invoice => invoice.Number));
        Assert.Equal(["1"], await _app.QueryStringsAsync("SELECT last_serial::text FROM invoice_number_counters"));
        Assert.Equal(["Issue:IV-2601-0001"], await InvoiceAuditAsync());
    }

    [Fact(DisplayName = "同じ売上の都度請求の請求書を2人が同時に出すと、あとの人は「ぶつかった」になる")]
    public async Task Concurrent_per_sale_issues_make_one_invoice()
    {
        var saleId = await _app.ShipNewAsync("C0003", ("P0001", 24));
        var request = new PerSaleInvoiceRequest(saleId);
        _app.Interruptions.BeforeNextSave(async () =>
        {
            var other = await _app.Invoices.IssuePerSaleAsync(request, TestApp.OfficeClerk);
            Assert.True(other.IsSuccess, other.Error?.Message);
        });

        var result = await _app.Invoices.IssuePerSaleAsync(request, TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, result.Error);
        Assert.Equal(["IV-2601-0001"], (await _app.Invoices.ListAsync()).Select(invoice => invoice.Number));
        Assert.Equal(["1"], await _app.QueryStringsAsync("SELECT last_serial::text FROM invoice_number_counters"));
    }

    [Fact(DisplayName = "請求書を読み出したあとに、ほかの人が取り消していたら、古い画面からの取り消しも出し直しも「ぶつかった」になり、何も変わらない")]
    public async Task Stale_invoice_cannot_be_cancelled_or_reissued()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var issued = await IssueClosingAsync("C0001", January20);
        var opened = await _app.Invoices.FindAsync(issued.Id);
        var cancelled = await _app.Invoices.CancelAsync(
            new InvoiceCancelRequest(issued.Id, opened!.Version), TestApp.OfficeClerk);
        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
        var before = await InvoiceRowsAsync();

        var cancelAgain = await _app.Invoices.CancelAsync(
            new InvoiceCancelRequest(issued.Id, opened.Version), TestApp.OfficeClerk);
        var reissue = await _app.Invoices.ReissueAsync(
            await _app.ReissueRequestAsync(issued.Id, opened.Version), TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, cancelAgain.Error);
        Assert.Equal(ApplicationErrors.Conflict, reissue.Error);

        // 新しく読み出しても、取り消した請求書は、もう取り消せない・出し直せない
        var current = await _app.Invoices.FindAsync(issued.Id);
        Assert.False(current!.CanCancel);
        var cancelCurrent = await _app.Invoices.CancelAsync(
            new InvoiceCancelRequest(issued.Id, current.Version), TestApp.OfficeClerk);
        var reissueCurrent = await _app.Invoices.ReissueAsync(
            await _app.ReissueRequestAsync(issued.Id, current.Version), TestApp.OfficeClerk);
        Assert.Equal(BillingErrors.AlreadyCancelled, cancelCurrent.Error);
        Assert.Equal(BillingErrors.AlreadyCancelled, reissueCurrent.Error);

        // 無い請求書
        var missing = await _app.Invoices.CancelAsync(
            new InvoiceCancelRequest(Guid.NewGuid(), current.Version), TestApp.OfficeClerk);
        Assert.Equal(ApplicationErrors.InvoiceNotFound, missing.Error);

        Assert.Equal(before, await InvoiceRowsAsync());
    }

    [Fact(DisplayName = "取り消しを保存する直前に、ほかの人が同じ請求書を出し直していたら、「ぶつかった」になる")]
    public async Task Cancel_conflicts_with_a_concurrent_reissue()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var issued = await IssueClosingAsync("C0001", January20);
        _app.Clock.Advance(TimeSpan.FromHours(1));
        var opened = await _app.Invoices.FindAsync(issued.Id);
        _app.Interruptions.BeforeNextSave(async () =>
        {
            var other = await _app.Invoices.ReissueAsync(
                await _app.ReissueRequestAsync(issued.Id, opened!.Version), TestApp.OfficeClerk);
            Assert.True(other.IsSuccess, other.Error?.Message);
        });

        var result = await _app.Invoices.CancelAsync(
            new InvoiceCancelRequest(issued.Id, opened!.Version), TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, result.Error);
        Assert.Equal(
            ["IV-2601-0002:Issued", "IV-2601-0001:Cancelled"],
            (await _app.Invoices.ListAsync()).Select(summary => $"{summary.Number}:{summary.Status}"));
    }

    [Fact(DisplayName = "DBの側でも、同じ売上は、取り消していない2枚の請求書に入らない")]
    public async Task Database_refuses_a_sale_in_two_active_invoices()
    {
        var closingSaleId = await _app.ShipNewAsync("C0001", ("P0001", 24));
        var perSaleId = await _app.ShipNewAsync("C0003", ("P0001", 24));
        AdvanceTo(January20);
        await IssueClosingAsync("C0001", January20);
        var perSaleInvoice = await IssuePerSaleAsync(perSaleId);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(
            $"INSERT INTO invoice_sales (invoice_id, sale_id, is_cancelled) VALUES ('{perSaleInvoice.Id}', '{closingSaleId}', false)"));

        Assert.Equal("ix_invoice_sales_active_sale", exception.ConstraintName);
    }

    [Fact(DisplayName = "DBの側でも、同じ得意先・同じ締めの日の、取り消していない締めの請求書は1枚だけ")]
    public async Task Database_refuses_a_second_issued_invoice_for_the_same_closing()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        await IssueClosingAsync("C0001", January20);

        // 写しの列は必須なので、指す先の無い Id を入れる(外部キーは文の終わりに確かめるので、一意の索引が先に断る)
        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(
            """
            INSERT INTO invoices (
                id, number, status, billing_method, customer_id, issue_date, closing_date, period_start, due_date,
                issuer_name, registration_number, customer_name, rounding_mode, issued_at, copy_document_id)
            SELECT gen_random_uuid(), 'IV-2601-9999', status, billing_method, customer_id, issue_date, closing_date,
                period_start, due_date, issuer_name, registration_number, customer_name, rounding_mode, issued_at,
                gen_random_uuid()
            FROM invoices
            """));

        Assert.Equal("ix_invoices_issued_closing", exception.ConstraintName);
    }

    [Theory(DisplayName = "DBに直接つないでも、発行した請求書・行・税率ごとの合計・入れた売上・番号の行は、決めた書き換えのほかはできない")]
    [InlineData("UPDATE invoices SET customer_name = '書き換え'", "発行した請求書は")]
    [InlineData("UPDATE invoices SET status = 'Cancelled', cancelled_at = now(), due_date = due_date + 1", "発行した請求書は")]
    [InlineData("UPDATE invoices SET number = number", "発行した請求書は")]
    [InlineData("UPDATE invoices SET copy_document_id = NULL", "発行した請求書は")]
    [InlineData("UPDATE invoices SET replaces_invoice_number = 'IV-2601-9999'", "発行した請求書は")]
    [InlineData("DELETE FROM invoices", "発行した請求書は")]
    [InlineData("TRUNCATE invoices CASCADE", "できません")]
    [InlineData("UPDATE invoice_lines SET amount = 0", "足すだけの表")]
    [InlineData("DELETE FROM invoice_lines", "足すだけの表")]
    [InlineData("TRUNCATE invoice_lines", "足すだけの表")]
    [InlineData("UPDATE invoice_tax_summaries SET tax_amount = 0", "足すだけの表")]
    [InlineData("DELETE FROM invoice_tax_summaries", "足すだけの表")]
    [InlineData("TRUNCATE invoice_tax_summaries", "足すだけの表")]
    [InlineData("UPDATE invoice_sales SET sale_id = sale_id", "請求書に入れた売上は")]
    [InlineData("DELETE FROM invoice_sales", "請求書に入れた売上は")]
    [InlineData("TRUNCATE invoice_sales", "請求書に入れた売上は")]
    [InlineData("UPDATE invoice_number_counters SET last_serial = 0", "請求書の番号の行は")]
    [InlineData("DELETE FROM invoice_number_counters", "請求書の番号の行は")]
    [InlineData("TRUNCATE invoice_number_counters", "請求書の番号の行は")]
    public async Task Invoices_cannot_be_changed_in_the_database(string sql, string message)
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24), ("P0008", 24));
        AdvanceTo(January20);
        await IssueClosingAsync("C0001", January20);
        var before = await InvoiceRowsAsync();

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(sql));

        Assert.Contains(message, exception.MessageText);
        Assert.Equal(before, await InvoiceRowsAsync());
    }

    [Theory(DisplayName = "DBに直接つないでも、取り消した請求書は発行済みに戻せず、入れた売上の取り消しの印も外せない")]
    [InlineData("UPDATE invoices SET status = 'Issued', cancelled_at = NULL", "発行した請求書は")]
    [InlineData("UPDATE invoice_sales SET is_cancelled = false", "請求書に入れた売上は")]
    public async Task Cancelled_invoices_cannot_be_restored_in_the_database(string sql, string message)
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var issued = await IssueClosingAsync("C0001", January20);
        var opened = await _app.Invoices.FindAsync(issued.Id);
        var cancelled = await _app.Invoices.CancelAsync(
            new InvoiceCancelRequest(issued.Id, opened!.Version), TestApp.OfficeClerk);
        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
        var before = await InvoiceRowsAsync();

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(sql));

        Assert.Contains(message, exception.MessageText);
        Assert.Equal(before, await InvoiceRowsAsync());
    }

    [Theory(DisplayName = "作業のまとまりの中で、発行した請求書を、取り消しのほかに書き換え・消そうとしても、保存の前に止まる(トリガーの手前の守り)")]
    [InlineData("宛名を書き換える", "取り消すほか")]
    [InlineData("行の金額を書き換える", "足すだけ")]
    [InlineData("税率ごとの合計を書き換える", "足すだけ")]
    [InlineData("入れた売上を外す", "取り消すほか")]
    [InlineData("写しを付け直す", "取り消すほか")]
    [InlineData("前の請求書の番号を書き換える", "取り消すほか")]
    [InlineData("請求書を消す", "足すだけ")]
    public async Task Unit_of_work_refuses_to_change_issued_invoices(string change, string message)
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        await IssueClosingAsync("C0001", January20);
        var before = await InvoiceRowsAsync();

        // 請求書の口(IInvoiceRepository)には、足す操作しか無い。ここでは、中の DbContext をじかに使って、まちがいを作る
        // (作業のまとまりを作る前に読む。作ったあとは、トランザクションの外の読み出しを、見張りが止める。
        // 集まりごとに文を分けて読む。分けないと、テストでは例外になる)
        var db = _app.CreateDbContext();
        var invoice = await db.Invoices.AsSplitQuery().SingleAsync();
        await using var unitOfWork = new EfUnitOfWork(db);
        switch (change)
        {
            case "宛名を書き換える":
                db.Entry(invoice).Property(entry => entry.CustomerName).CurrentValue = "書き換え";
                break;
            case "行の金額を書き換える":
                db.Entry(invoice.Lines[0]).Property(entry => entry.Amount).CurrentValue = 0m;
                break;
            case "税率ごとの合計を書き換える":
                db.Entry(invoice.TaxSummaries[0]).Property(entry => entry.TaxAmount).CurrentValue = 0m;
                break;
            case "入れた売上を外す":
                db.Entry(invoice.Sales[0]).State = EntityState.Deleted;
                break;
            case "写しを付け直す":
                db.Entry(invoice).Property(entry => entry.CopyDocumentId).CurrentValue = Guid.CreateVersion7();
                break;
            case "前の請求書の番号を書き換える":
                db.Entry(invoice).Property(entry => entry.ReplacesInvoiceNumber).CurrentValue = "IV-2601-9999";
                break;
            default:
                // 請求書を消すと、行と税率ごとの合計もいっしょに消える(足すだけの守りが先に止める)
                db.Invoices.Remove(invoice);
                break;
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => unitOfWork.SaveChangesAsync());

        Assert.Contains(message, exception.Message);
        Assert.Equal(before, await InvoiceRowsAsync());
    }

    [Fact(DisplayName = "発行した請求書の発行元・宛名・商品の名前は、発行した時の写し。あとで会社の設定・得意先・商品を変えても変わらない")]
    public async Task Issued_invoice_keeps_the_names_at_the_time_of_issue()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var issued = await IssueClosingAsync("C0001", January20);
        var before = await _app.Invoices.FindAsync(issued.Id);

        await _app.ExecuteAsync("UPDATE company_settings SET company_name = '株式会社みなも商会(新)', address = NULL, rounding_mode = 'Ceiling'");
        await _app.ExecuteAsync("UPDATE customers SET name = 'みなも東町ストア(新)', billing_address = NULL WHERE code = 'C0001'");
        await _app.ExecuteAsync("UPDATE products SET name = '緑茶 500ml(新)' WHERE code = 'P0001'");

        var after = await _app.Invoices.FindAsync(issued.Id);
        Assert.Equal(before!.Issuer, after!.Issuer);
        Assert.Equal((RoundingMode.Floor, RoundingMode.Floor), (before.RoundingMode, after.RoundingMode));
        Assert.Equal(("みなも東町ストア", "〒000-0000 架空県みなも市東町1-1"), (after.CustomerName, after.BillingAddress));
        Assert.Equal(["緑茶 500ml"], after.Lines.Select(line => line.ProductName));
        Assert.Equal(before.Version, after.Version);
    }

    [Fact(DisplayName = "請求書のマイグレーションは、戻すと表と守りの関数が消え、当て直すと番号の行が0から始まる")]
    public async Task Invoice_migration_can_be_rolled_back_and_reapplied()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        await IssueClosingAsync("C0001", January20);

        await using (var db = _app.CreateDbContext())
        {
            var migrations = db.Database.GetMigrations().ToList();
            var previous = migrations[
                migrations.FindIndex(name => name.EndsWith("_AddInvoices", StringComparison.Ordinal)) - 1];
            await db.GetService<IMigrator>().MigrateAsync(previous);
        }

        Assert.Empty(await _app.QueryStringsAsync(
            "SELECT table_name::text FROM information_schema.tables WHERE table_name LIKE 'invoice%'"));
        Assert.Empty(await _app.QueryStringsAsync("SELECT proname::text FROM pg_proc WHERE proname LIKE 'reject_invoice%'"));

        // 足すだけの表の守りの関数は、ほかの表(売上・監査の記録など)も使うので残る
        Assert.Equal(
            ["reject_append_only_change"],
            await _app.QueryStringsAsync("SELECT proname::text FROM pg_proc WHERE proname = 'reject_append_only_change'"));

        await _app.PrepareDatabaseAsync();

        Assert.Equal(["1:0"], await _app.QueryStringsAsync("SELECT id || ':' || last_serial FROM invoice_number_counters"));
        var issued = await IssueClosingAsync("C0001", January20);
        Assert.Equal("IV-2601-0001", issued.Number);
    }

    private static string DescribeLine(InvoiceDetailLine line) => string.Create(
        CultureInfo.InvariantCulture,
        $"{line.LineNumber}:{line.SaleNumber}:{line.SaleKind}:{line.SalesDate:yyyy-MM-dd}:{line.ProductCode}:{line.ProductName}:"
        + $"{line.Quantity}:{line.UnitPrice:0.00}:{line.Amount:0}:{line.TaxCategory}:{line.TaxPercent:0}");

    private static string DescribeHistory(InvoiceHistoryEntry entry) => $"{entry.Number}:{entry.Status}:{entry.ReplacesNumber}";

    private static string DescribeSale(UninvoicedSale sale) => string.Create(
        CultureInfo.InvariantCulture, $"{sale.Number}:{sale.Kind}:{sale.SalesDate:yyyy-MM-dd}:{sale.TotalAmount:0}");

    /// <summary>テストの時計を、日本時間のその日(時刻はそのまま)まで進める。</summary>
    private void AdvanceTo(DateOnly date)
    {
        var today = JapanCalendar.DateOf(_app.Clock.GetUtcNow());
        Assert.True(date >= today, $"時計は戻せません({today:yyyy-MM-dd} → {date:yyyy-MM-dd})。");
        _app.Clock.Advance(TimeSpan.FromDays(date.DayNumber - today.DayNumber));
    }

    private async Task<ClosingTarget> ClosingTargetAsync(string customerCode) =>
        (await _app.Invoices.ListClosingTargetsAsync()).Single(target => target.CustomerCode == customerCode);

    /// <summary>
    /// 請求の画面の「締めの請求書を出す」と同じことをする:締めの見込みを開き、見ていた売上のまま頼む。
    /// 締めの見込みには、いちばん新しい締めの日だけが出るので、その日でなければ、テストを失敗させる。
    /// </summary>
    private async Task<InvoiceIssued> IssueClosingAsync(string customerCode, DateOnly closingDate)
    {
        var target = await ClosingTargetAsync(customerCode);
        Assert.Equal(closingDate, target.ClosingDate);
        var issued = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(target.CustomerId, target.ClosingDate, target.Sales.Select(sale => sale.SaleId).ToList()),
            TestApp.OfficeClerk);
        Assert.True(issued.IsSuccess, issued.Error?.Message);
        return issued.Value;
    }

    /// <summary>請求の画面の「都度請求の請求書を出す」と同じことをする。</summary>
    private async Task<InvoiceIssued> IssuePerSaleAsync(Guid saleId)
    {
        var issued = await _app.Invoices.IssuePerSaleAsync(new PerSaleInvoiceRequest(saleId), TestApp.OfficeClerk);
        Assert.True(issued.IsSuccess, issued.Error?.Message);
        return issued.Value;
    }

    private async Task<Guid> IdOfAsync(string number) =>
        Guid.Parse((await _app.QueryStringsAsync($"SELECT id::text FROM invoices WHERE number = '{number}'")).Single());

    /// <summary>請求書の監査の記録(「操作:番号」の、文字の順)。</summary>
    private async Task<List<string>> InvoiceAuditAsync() =>
        (await _app.QueryStringsAsync("SELECT action || ':' || target_number FROM audit_logs WHERE target_type = 'Invoice'"))
        .Order(StringComparer.Ordinal)
        .ToList();

    /// <summary>請求書の表の、いまの行(表の名前・行の版(xmin)・行の中身)。操作の前とあとで比べて、何も変わっていないことを確かめる。</summary>
    private async Task<List<string>> InvoiceRowsAsync()
    {
        string[] tables = ["invoices", "invoice_lines", "invoice_tax_summaries", "invoice_sales", "invoice_number_counters"];
        var rows = new List<string>();
        foreach (var table in tables)
        {
            rows.AddRange(await _app.QueryStringsAsync(
                $"SELECT '{table} ' || t.xmin::text || ' ' || t::text FROM {table} t ORDER BY t::text"));
        }

        return rows;
    }
}
