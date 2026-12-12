using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using TonyaKit.Application;
using TonyaKit.Application.Billing;
using TonyaKit.Domain;
using TonyaKit.Domain.Billing;
using TonyaKit.Domain.MasterData;
using TonyaKit.Infrastructure;
using TonyaKit.Infrastructure.Files;
using TonyaKit.Infrastructure.Persistence;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 請求書の読み出し(1-3のレビューからの直し)。
/// 請求書は、行・税率ごとの合計・入れた売上の3つの集まりを持つ。1つの文で読むと、3つの数を掛けた数の行が返るので、
/// 請求書の詳細の読み出しも、作業のまとまりの読み出し(取り消し・出し直しで使う)も、集まりごとに文を分けて読む。
/// 分けて読んでも、読み出しは同じ時点にそろえる(docs/05-architecture.md の5):どちらも、REPEATABLE READ のトランザクションの中で
/// 読むので、読んでいる途中の、ほかの人の取り消しは混ざらない。
/// 出し直しで入る売上の読み出し(請求書と売上の2つの文で読む)も、同じく REPEATABLE READ のトランザクションの中で読む(1-4。確かめ役の指摘から)。
/// 確かめ方:アプリがDBに打った文を記録して、文ごとに返る行を数える。文と文のあいだに、ほかの人の取り消しや売上を割り込ませる。
/// 分けて読むと、入れた売上の並びが、DBの読み方しだいになるので、請求書は、入れた売上を売上の Id の順にそろえて返す(1-4。1-3のレビューから)。
/// 分けるのを忘れた読み出しは、テストのとき(DBつき・筋書き)には、EF Core の知らせ(MultipleCollectionIncludeWarning)を例外にして見つける
/// (1-4。1-3のレビューから)。製品のアプリは、いままでどおり知らせのまま。
/// </summary>
public sealed class InvoiceReadTests : IAsyncLifetime
{
    private static readonly DateOnly January20 = new(2026, 1, 20);

    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "請求書の詳細の読み出しが返す行は、行・税率ごとの合計・入れた売上の数の足し算で、掛け算にならない(中身は欠けない)")]
    public async Task Detail_read_does_not_multiply_rows()
    {
        var issued = await IssueLargeClosingInvoiceAsync();

        var (detail, statements) = await _app.Sql.RecordAsync(() => _app.Invoices.FindAsync(issued.Id));

        // 請求書1 + 行12 + 税率ごとの合計2 + 入れた売上4 + 出し直しの履歴1(はじめの4つを1つの文で読むと、12 × 2 × 4 = 96 行が返る)。
        // 文は、その5つ(請求書そのもの・行・税率ごとの合計・入れた売上・出し直しの履歴)
        Assert.Equal(1 + 12 + 2 + 4 + 1, await RowsReturnedAsync(statements));
        Assert.Equal(5, statements.Count);

        Assert.NotNull(detail);
        Assert.Equal(Enumerable.Range(1, 12), detail.Lines.Select(line => line.LineNumber));
        Assert.Equal(4, detail.Lines.Select(line => line.SaleId).Distinct().Count());

        // 軽減8%は (89.50 × 2 + 128) × 4 = 1228、標準10%は 178 × 4 = 712。消費税額は、税率ごとに1回かけて切り捨て
        Assert.Equal(
            [
                new InvoiceDetailTax(TaxCategory.Standard, 10m, 712m, 71m),
                new InvoiceDetailTax(TaxCategory.Reduced, 8m, 1228m, 98m),
            ],
            detail.TaxSummaries);
        Assert.Equal(["IV-2601-0001"], detail.History.Select(entry => entry.Number));
    }

    [Fact(DisplayName = "作業のまとまりの請求書の読み出し(取り消し・出し直しで使う)が返す行も、足し算で、掛け算にならない(中身は欠けない)")]
    public async Task Unit_of_work_read_does_not_multiply_rows()
    {
        var issued = await IssueLargeClosingInvoiceAsync();
        await using var unitOfWork = _app.Get<IUnitOfWorkFactory>().Begin();

        var (invoice, statements) = await _app.Sql.RecordAsync(() => unitOfWork.Invoices.FindAsync(issued.Id));

        // 請求書1 + 行12 + 税率ごとの合計2 + 入れた売上4(1つの文で読むと、12 × 2 × 4 = 96 行が返る)。
        // 文は、その4つ(請求書そのもの・行・税率ごとの合計・入れた売上)
        Assert.Equal(1 + 12 + 2 + 4, await RowsReturnedAsync(statements));
        Assert.Equal(4, statements.Count);

        Assert.NotNull(invoice);
        Assert.Equal(Enumerable.Range(1, 12), invoice.Lines.Select(line => line.LineNumber));
        Assert.Equal(2, invoice.TaxSummaries.Count);
        Assert.Equal(4, invoice.Sales.Select(sale => sale.SaleId).Distinct().Count());
    }

    [Fact(DisplayName = "請求書の詳細を読み出している途中に、ほかの人が取り消しても、読み出した中身は、はじめの文の時点にそろう(出し直しの履歴も、発行済みのまま)")]
    public async Task Detail_read_sees_one_point_in_time()
    {
        var issued = await IssueSmallClosingInvoiceAsync();
        var opened = await _app.Invoices.FindAsync(issued.Id);

        // はじめの文(請求書そのもの)を読んだあと、2番めの文を打つ前に、ほかの人が取り消す
        var interrupted = false;
        _app.Sql.BeforeStatement(2, async () =>
        {
            await CancelAsync(issued.Id, opened!.Version);
            interrupted = true;
        });
        var (detail, statements) = await _app.Sql.RecordAsync(() => _app.Invoices.FindAsync(issued.Id));

        Assert.True(interrupted, "2番めの文の直前に、割り込めていません(詳細の読み出しが、文を2つ打っていない)。");
        Assert.NotNull(detail);
        Assert.Equal(InvoiceStatus.Issued, detail.Status);
        Assert.Null(detail.CancelledAt);
        var entry = Assert.Single(detail.History);
        Assert.Equal(InvoiceStatus.Issued, entry.Status);
        Assert.Null(entry.CancelledAt);
        AssertWatchedRepeatableRead(statements);

        // 割り込ませた取り消しは、通っている(読み直すと、請求書も履歴も取消)
        var reread = await _app.Invoices.FindAsync(issued.Id);
        Assert.NotNull(reread);
        Assert.Equal(InvoiceStatus.Cancelled, reread.Status);
        Assert.Equal(InvoiceStatus.Cancelled, Assert.Single(reread.History).Status);
    }

    [Fact(DisplayName = "作業のまとまりで請求書を読み出している途中に、ほかの人が取り消しても、読み出した中身は、はじめの文の時点にそろう(入れた売上も、取り消す前のまま)")]
    public async Task Unit_of_work_read_sees_one_point_in_time()
    {
        var issued = await IssueSmallClosingInvoiceAsync();
        var opened = await _app.Invoices.FindAsync(issued.Id);
        await using var unitOfWork = _app.Get<IUnitOfWorkFactory>().Begin();

        // はじめの文(請求書そのもの)を読んだあと、2番めの文(集まりを読む3つの文のはじめ)を打つ前に、ほかの人が取り消す
        var interrupted = false;
        _app.Sql.BeforeStatement(2, async () =>
        {
            await CancelAsync(issued.Id, opened!.Version);
            interrupted = true;
        });
        var (invoice, statements) = await _app.Sql.RecordAsync(() => unitOfWork.Invoices.FindAsync(issued.Id));

        Assert.True(interrupted, "2番めの文の直前に、割り込めていません(文を分けて読んでいない)。");
        Assert.NotNull(invoice);
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
        Assert.False(Assert.Single(invoice.Sales).IsCancelled);
        AssertWatchedRepeatableRead(statements);

        // 割り込ませた取り消しは、通っている(DBでは、入れた売上に、取り消しの印が付いている)
        Assert.Equal(["true"], await _app.QueryStringsAsync("SELECT is_cancelled::text FROM invoice_sales"));
    }

    [Fact(DisplayName = "行と売上の多い請求書も、取り消して出し直せる(分けて読んでも、入れた売上を全部戻して、全部入れ直す)")]
    public async Task Large_invoice_can_be_reissued()
    {
        var first = await IssueLargeClosingInvoiceAsync();
        _app.Clock.Advance(TimeSpan.FromHours(1));
        var opened = await _app.Invoices.FindAsync(first.Id);

        var reissued = await _app.Invoices.ReissueAsync(
            await _app.ReissueRequestAsync(first.Id, opened!.Version), TestApp.OfficeClerk);

        Assert.True(reissued.IsSuccess, reissued.Error?.Message);
        Assert.Equal(("IV-2601-0001", "IV-2601-0002"), (reissued.Value.Cancelled.Number, reissued.Value.Issued.Number));

        // 前の請求書の入れた売上4件は、どれも取り消しの印が付き、出し直した請求書に、4件とも入り直す
        Assert.Equal(
            ["IV-2601-0001:true:4", "IV-2601-0002:false:4"],
            await _app.QueryStringsAsync(
                """
                SELECT i.number || ':' || s.is_cancelled::text || ':' || count(*)
                FROM invoice_sales s JOIN invoices i ON i.id = s.invoice_id
                GROUP BY i.number, s.is_cancelled
                ORDER BY i.number
                """));
        var second = await _app.Invoices.FindAsync(reissued.Value.Issued.Id);
        Assert.NotNull(second);
        Assert.Equal((12, 2), (second.Lines.Count, second.TaxSummaries.Count));
        Assert.Equal(["IV-2601-0001:Cancelled", "IV-2601-0002:Issued"], second.History.Select(entry => $"{entry.Number}:{entry.Status}"));
    }

    [Fact(DisplayName = "入れた売上は、発行した時も、読み直した時も、売上の Id の順(DBの uuid の並び)。発行と取り消しの監査の記録も、同じ並びになる")]
    public async Task Sales_are_listed_in_sale_id_order_when_reread()
    {
        // 1/5 に売上A、1/8 に売上B を立て、そのあとで A の単価を赤黒で直す(赤と黒の売上の日は、元の売上の日の 1/5)。
        // 請求書の行は、売上の日・番号の順(A・赤・黒・B)に写すが、売上の Id は、立てた順(A・B・赤・黒)
        var saleA = await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(new DateOnly(2026, 1, 8));
        await _app.ShipNewAsync("C0001", ("P0008", 24));
        _app.Clock.Advance(TimeSpan.FromHours(1));
        var reversed = await _app.ReverseAsync(saleA, ("P0001", 85m));
        Assert.True(reversed.IsSuccess, reversed.Error?.Message);
        var issued = await IssueClosingAsync();

        var idOrder = await _app.QueryStringsAsync("SELECT sale_id::text FROM invoice_sales ORDER BY sale_id");
        var detail = await _app.Invoices.FindAsync(issued.Id);
        Assert.NotNull(detail);
        Assert.Equal(4, idOrder.Count);
        Assert.Equal(
            [idOrder[0], idOrder[2], idOrder[3], idOrder[1]],
            detail.Lines.Select(line => line.SaleId.ToString()).Distinct());

        // 発行の記録は、発行した時の請求書から、Id の順で残る
        Assert.Equal(idOrder, await AuditedSaleIdsAsync("Issue", "after"));

        // 作業のまとまりで読み直した請求書(取り消し・出し直しで使う)も、Id の順
        await using (var unitOfWork = _app.Get<IUnitOfWorkFactory>().Begin())
        {
            var invoice = await unitOfWork.Invoices.FindAsync(issued.Id);
            Assert.NotNull(invoice);
            Assert.Equal(idOrder, invoice.Sales.Select(sale => sale.SaleId.ToString()));
        }

        // 取り消しの記録(読み直した請求書から作る)の前と後も、発行の記録と同じ並び
        await CancelAsync(issued.Id, detail.Version);
        Assert.Equal(idOrder, await AuditedSaleIdsAsync("Cancel", "before"));
        Assert.Equal(idOrder, await AuditedSaleIdsAsync("Cancel", "after"));
    }

    [Fact(DisplayName = "無い請求書の詳細を読み出すと、何も返らない(このときも、見張りの対象のまま、REPEATABLE READ のトランザクションの中で読む)")]
    public async Task Detail_read_of_a_missing_invoice_returns_nothing()
    {
        var (detail, statements) = await _app.Sql.RecordAsync(() => _app.Invoices.FindAsync(Guid.CreateVersion7()));

        Assert.Null(detail);
        Assert.NotEmpty(statements);
        AssertWatchedRepeatableRead(statements);
    }

    [Fact(DisplayName = "出し直しで入る売上を読み出している途中(請求書を読んだあと)に、ほかの人がその期間の売上を立てても、並ぶ売上は、はじめの文の時点にそろう(どちらの文も、見張りの対象のまま、REPEATABLE READ のトランザクションの中で読む)")]
    public async Task Reissue_sales_read_sees_one_point_in_time()
    {
        var issued = await IssueSmallClosingInvoiceAsync();
        var listed = await _app.Invoices.ListReissueSalesAsync(issued.Id);

        // はじめの文(請求書)を読んだあと、2番めの文(売上)を打つ前に、ほかの人が、同じ締めの日(1/20)までの売上を立てる
        var interrupted = false;
        _app.Sql.BeforeStatement(2, async () =>
        {
            await _app.ShipNewAsync("C0001", ("P0008", 24));
            interrupted = true;
        });
        var (sales, statements) = await _app.Sql.RecordAsync(() => _app.Invoices.ListReissueSalesAsync(issued.Id));

        Assert.True(interrupted, "2番めの文の直前に、割り込めていません(請求書と売上を、2つの文で読んでいない)。");
        Assert.Equal(listed.Select(sale => sale.SaleId), sales.Select(sale => sale.SaleId));
        Assert.Equal(2, statements.Count);
        AssertWatchedRepeatableRead(statements);

        // 割り込ませた売上は、立っている(読み直すと、並ぶ)
        Assert.Equal(
            ["SA-2601-0001", "SA-2601-0002"],
            (await _app.Invoices.ListReissueSalesAsync(issued.Id)).Select(sale => sale.Number));
    }

    [Fact(DisplayName = "DBつきのテストでは、いくつもの集まりを、集まりごとに文を分けずに1つの文で読むと、例外になる(分けるのを忘れた読み出しを見つける。分けて読めば読める)")]
    public async Task Reading_several_collections_in_one_statement_throws_in_tests()
    {
        var issued = await IssueSmallClosingInvoiceAsync();
        await using var db = _app.CreateDbContext();

        // 請求書をそのまま読む(請求書の一部の、行・税率ごとの合計・入れた売上の3つの集まりを、いっしょに読む)
        AssertMultipleCollectionError(await Assert.ThrowsAsync<InvalidOperationException>(
            () => db.Invoices.AsNoTracking().ToListAsync()));

        // 2つの集まり(行と入れた売上)だけを選んで読む
        AssertMultipleCollectionError(await Assert.ThrowsAsync<InvalidOperationException>(
            () => db.Invoices.AsNoTracking().Select(invoice => new { invoice.Lines, invoice.Sales }).ToListAsync()));

        // 集まりごとに文を分ければ、読める
        var invoice = Assert.Single(await db.Invoices.AsNoTracking().AsSplitQuery().ToListAsync());
        Assert.Equal(issued.Id, invoice.Id);
        Assert.Single(invoice.Lines);
        Assert.Single(invoice.TaxSummaries);
        Assert.Single(invoice.Sales);
    }

    [Theory(DisplayName = "アプリと開発の道具は、構成の Database:ThrowOnMultipleCollectionInclude が true のときだけ、分けずに読む読み出しを例外にする(無いときと false のときは、製品のアプリのとおり知らせだけで、そのまま読める)")]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData(null, false)]
    public async Task Apps_throw_on_reading_several_collections_only_when_configured(string? setting, bool throws)
    {
        var issued = await IssueSmallClosingInvoiceAsync();

        // 3つのアプリと開発の道具と同じ登録(構成から読む形)。DBは、このテストのものにつなぐ
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = _app.ConnectionString,
            [FileStoreSettings.ConfigurationKey] = _app.FileStoreRoot,
        };
        if (setting is not null)
        {
            values[DatabaseSettings.ThrowOnMultipleCollectionIncludeKey] = setting;
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTonyaKitInfrastructure(
            new ConfigurationBuilder().AddInMemoryCollection(values).Build(), new FakeHostEnvironment("Development"));
        await using var provider = services.BuildServiceProvider();
        await using var db = await provider.GetRequiredService<IDbContextFactory<TonyaKitDbContext>>().CreateDbContextAsync();

        Func<Task<List<Invoice>>> readInOneStatement = () => db.Invoices.AsNoTracking().ToListAsync();
        if (throws)
        {
            AssertMultipleCollectionError(await Assert.ThrowsAsync<InvalidOperationException>(readInOneStatement));
        }
        else
        {
            var invoice = Assert.Single(await readInOneStatement());
            Assert.Equal(issued.Id, invoice.Id);
            Assert.Single(invoice.Lines);
        }
    }

    /// <summary>いくつもの集まりを、分けずに1つの文で読んだときの例外(EF Core の知らせ MultipleCollectionIncludeWarning を、例外にしたもの)。</summary>
    private static void AssertMultipleCollectionError(InvalidOperationException error) =>
        Assert.Contains(nameof(RelationalEventId.MultipleCollectionIncludeWarning), error.Message);

    /// <summary>
    /// どの文も、見張りの対象の DbContext(トランザクションの外で文が走ったら、その場で止まる)で、
    /// REPEATABLE READ のトランザクションの中で走っている。
    /// </summary>
    private static void AssertWatchedRepeatableRead(IReadOnlyList<RecordedStatement> statements)
    {
        Assert.All(statements, statement => Assert.True(statement.Watched, "見張りの対象ではない DbContext で、文が走りました。"));
        Assert.All(statements, statement => Assert.Equal(IsolationLevel.RepeatableRead, statement.IsolationLevel));
    }

    /// <summary>テストの時計を、日本時間のその日(時刻はそのまま)まで進める。</summary>
    private void AdvanceTo(DateOnly date)
    {
        var today = JapanCalendar.DateOf(_app.Clock.GetUtcNow());
        _app.Clock.Advance(TimeSpan.FromDays(date.DayNumber - today.DayNumber));
    }

    /// <summary>
    /// 得意先Aの、行と売上の多い締めの請求書を出す。売上4件(どれも、軽減の商品2つと標準の商品1つ)なので、
    /// 行は12・税率ごとの合計は2・入れた売上は4になる。
    /// </summary>
    private async Task<InvoiceIssued> IssueLargeClosingInvoiceAsync()
    {
        for (var count = 0; count < 4; count++)
        {
            await _app.ShipNewAsync("C0001", ("P0001", 2), ("P0003", 1), ("P0008", 1));
        }

        return await IssueClosingAsync();
    }

    /// <summary>得意先Aの、売上1件・行1つの締めの請求書を出す。</summary>
    private async Task<InvoiceIssued> IssueSmallClosingInvoiceAsync()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        return await IssueClosingAsync();
    }

    /// <summary>締めの日(1/20)まで時計を進めて、得意先Aの締めの請求書を、締めの見込みで見ていた売上のまま出す。</summary>
    private async Task<InvoiceIssued> IssueClosingAsync()
    {
        AdvanceTo(January20);
        var target = (await _app.Invoices.ListClosingTargetsAsync()).Single(candidate => candidate.CustomerCode == "C0001");
        var issued = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(target.CustomerId, target.ClosingDate, target.Sales.Select(sale => sale.SaleId).ToList()),
            TestApp.OfficeClerk);
        Assert.True(issued.IsSuccess, issued.Error?.Message);
        return issued.Value;
    }

    /// <summary>ほかの人が、請求書を取り消す(別の作業のまとまりで、保存まで終える)。</summary>
    private async Task CancelAsync(Guid invoiceId, RowVersion version)
    {
        var cancelled = await _app.Invoices.CancelAsync(new InvoiceCancelRequest(invoiceId, version), TestApp.OfficeClerk);
        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
    }

    /// <summary>請求書の監査の記録(その操作の1件)の、前か後の中身(JSON)に残った、入れた売上の Id(残った並びのまま)。</summary>
    private async Task<List<string>> AuditedSaleIdsAsync(string action, string column)
    {
        var json = Assert.Single(await _app.QueryStringsAsync(
            $"SELECT {column}::text FROM audit_logs WHERE target_type = 'Invoice' AND action = '{action}'"));
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("SaleIds").EnumerateArray().Select(id => id.GetString()!).ToList();
    }

    /// <summary>記録した文が返す行の合計(文ごとに、同じ値でもう一度打って数える)。</summary>
    private async Task<long> RowsReturnedAsync(IReadOnlyList<RecordedStatement> statements)
    {
        long rows = 0;
        foreach (var statement in statements)
        {
            rows += await _app.RowCountOfAsync(statement);
        }

        return rows;
    }
}
