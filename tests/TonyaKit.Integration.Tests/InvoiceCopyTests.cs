using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.Billing;
using TonyaKit.Application.Documents;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Documents;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 請求書の写し(docs/phase-1.md 1-3 の手順9)。発行と同じ作業のまとまりで、印刷できる見た目のHTMLを描き出し、
/// 書類の保存(1-1の口。種類は請求書)に入れる。HTMLは1つのファイルで完結させ、外の字体・画像・スクリプトを読まない。
/// 写しは、どの請求書にもある(写しの列は必須。1-4。1-3のレビューから)。
/// テストの時計の初めは、日本時間の 2026/01/05。得意先A(C0001)は20日締め・翌月末。
/// </summary>
public sealed class InvoiceCopyTests : IAsyncLifetime
{
    private static readonly DateOnly January20 = new(2026, 1, 20);

    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "請求書を出すと、写しが書類の保存に、種類「請求書」で入る。取引の年月日は請求の日、金額は請求の金額、取引先は宛名")]
    public async Task Issuing_stores_the_copy_as_an_invoice_document()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24), ("P0008", 24));
        AdvanceTo(January20);

        var issued = await IssueClosingAsync();

        var invoice = await _app.Invoices.FindAsync(issued.Id);
        Assert.NotEqual(Guid.Empty, invoice!.CopyDocumentId);
        var document = await _app.Documents.FindAsync(invoice.CopyDocumentId);
        Assert.NotNull(document);
        Assert.Equal(StoredDocumentType.Invoice, document.DocumentType);
        var version = Assert.Single(document.Versions);
        Assert.Equal(
            (January20, 7018m, "みなも東町ストア", "IV-2601-0001.html", "text/html; charset=utf-8"),
            (version.TransactionDate, version.Amount, version.CounterpartyName, version.FileName, version.ContentType));
        Assert.Equal((TestApp.OfficeClerk.UserId, _app.Clock.GetUtcNow()), (version.StoredByUserId, version.StoredAt));

        // 取引先・金額・取引の年月日で探せる(電子取引データの保存の決まり)
        var found = await _app.Documents.SearchAsync(
            new StoredDocumentSearch(TransactionDateFrom: January20, TransactionDateTo: January20, AmountFrom: 7018m, AmountTo: 7018m, Counterparty: "東町"));
        Assert.True(found.IsSuccess, found.Error?.Message);
        Assert.Equal([document.Id], found.Value.Select(summary => summary.Id));

        // 保存は、監査の記録に「保存」として残る。請求書の発行の記録には、写しの書類の Id が残る
        await using var db = _app.CreateDbContext();
        var stored = await db.AuditLogs.AsNoTracking()
            .SingleAsync(log => log.TargetType == AuditTargetType.StoredDocument);
        Assert.Equal((AuditAction.Store, document.Id, TestApp.OfficeClerk.UserId), (stored.Action, stored.TargetId, stored.ActorUserId));
        var issue = await db.AuditLogs.AsNoTracking()
            .SingleAsync(log => log.TargetType == AuditTargetType.Invoice);
        Assert.Contains($"\"CopyDocumentId\": \"{document.Id}\"", issue.After);
    }

    [Fact(DisplayName = "写しには、6つ(発行元と登録番号・取引の日・内容と軽減税率の印・税率ごとの合計と税率・税率ごとの消費税額・宛名)と、期間と期日が載る")]
    public async Task Copy_shows_what_a_qualified_invoice_needs()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24), ("P0008", 24));
        AdvanceTo(January20);
        var issued = await IssueClosingAsync();

        var html = await CopyOfAsync(issued.Id);

        Assert.StartsWith("<!DOCTYPE html>\n<html lang=\"ja\">", html);
        string[] expected =
        [
            "<title>請求書 IV-2601-0001</title>",
            "<h1>請求書</h1>",
            "みなも東町ストア 御中",
            "〒000-0000 架空県みなも市東町1-1",
            "<tr><th>番号</th><td>IV-2601-0001</td></tr>",
            "<tr><th>請求日</th><td>2026/01/20</td></tr>",
            "<tr><th>締めの日</th><td>2026/01/20</td></tr>",
            "<tr><th>期間</th><td>2025/12/21〜2026/01/20</td></tr>",
            "<tr><th>お支払いの期日</th><td>2026/02/28</td></tr>",
            "株式会社みなも商会<br>〒000-0000 架空県みなも市港町1-2-3<br>電話 000-0000-0000<br>登録番号 T0000000000001",
            "ご請求金額 <strong>7,018円</strong>(税込)",
            "<tr><td>2026/01/05</td><td>売上 SA-2601-0001</td><td>P0001 緑茶 500ml ※</td>"
                + "<td class=\"number\">24</td><td class=\"number\">89.5円</td><td class=\"number\">2,148円</td><td class=\"number\">8%</td></tr>",
            "<tr><td>2026/01/05</td><td>売上 SA-2601-0001</td><td>P0008 食器用洗剤 詰替</td>"
                + "<td class=\"number\">24</td><td class=\"number\">178円</td><td class=\"number\">4,272円</td><td class=\"number\">10%</td></tr>",
            "<tr><td>10%</td><td class=\"number\">4,272円</td><td class=\"number\">427円</td></tr>",
            "<tr><td>8%(軽減税率)</td><td class=\"number\">2,148円</td><td class=\"number\">171円</td></tr>",
            "<tr><th>合計</th><td class=\"number\">6,420円</td><td class=\"number\">598円</td></tr>",
            "※は軽減税率(8%)の対象です。",
            "消費税額は、税率ごとの合計に1回だけかけて、端数を切り捨てています。",
        ];
        Assert.All(expected, text => Assert.Contains(text, html));

        // マイナスの行が無ければ、マイナスの行の説明は出さない
        Assert.DoesNotContain("マイナスの金額", html);
    }

    [Fact(DisplayName = "写しには、返品・赤・黒の行が、マイナスとプラスの金額で、元の売上の日と番号つきで載る")]
    public async Task Copy_shows_returns_and_corrections_with_their_original_sales()
    {
        // 1/5 に緑茶、1/8 に食器用洗剤を出荷。1/8 に緑茶を2本返品し、食器用洗剤の単価を赤黒で 178 → 168 に直す
        var greenTea = await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(new DateOnly(2026, 1, 8));
        var detergent = await _app.ShipNewAsync("C0001", ("P0008", 24));
        Assert.True((await _app.ReturnAsync(greenTea, ("P0001", 2))).IsSuccess);
        Assert.True((await _app.ReverseAsync(detergent, ("P0008", 168m))).IsSuccess);
        AdvanceTo(January20);
        var issued = await IssueClosingAsync();

        var html = await CopyOfAsync(issued.Id);

        string[] expected =
        [
            "<td>返品 SA-2601-0003<br><small>元の売上 2026/01/05 SA-2601-0001</small></td><td>P0001 緑茶 500ml ※</td>"
                + "<td class=\"number\">-2</td><td class=\"number\">89.5円</td><td class=\"number\">-179円</td>",
            "<td>赤(取り消し) SA-2601-0004<br><small>元の売上 2026/01/08 SA-2601-0002</small></td><td>P0008 食器用洗剤 詰替</td>"
                + "<td class=\"number\">-24</td><td class=\"number\">178円</td><td class=\"number\">-4,272円</td>",
            "<td>黒(正しい伝票) SA-2601-0005<br><small>元の売上 2026/01/08 SA-2601-0002</small></td><td>P0008 食器用洗剤 詰替</td>"
                + "<td class=\"number\">24</td><td class=\"number\">168円</td><td class=\"number\">4,032円</td>",

            // 8%:2148 - 179 = 1969 → 157.52 → 157/10%:4272 - 4272 + 4032 = 4032 → 403.2 → 403
            "<tr><td>10%</td><td class=\"number\">4,032円</td><td class=\"number\">403円</td></tr>",
            "<tr><td>8%(軽減税率)</td><td class=\"number\">1,969円</td><td class=\"number\">157円</td></tr>",
            "返品と赤(取り消し)の行は、マイナスの金額です。税率ごとの合計は、それを差し引いた額です。",
        ];
        Assert.All(expected, text => Assert.Contains(text, html));
    }

    [Fact(DisplayName = "写しの中の値は、HTMLの決まりで書き換えて入れる(宛名に < や & があってもタグにならない)。外の字体・画像・スクリプトは読まない")]
    public async Task Copy_is_self_contained_and_escapes_values()
    {
        await _app.ExecuteAsync("UPDATE customers SET name = 'みなも<script>alert(1)</script>&東町' WHERE code = 'C0001'");
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var issued = await IssueClosingAsync();

        var html = await CopyOfAsync(issued.Id);

        Assert.Contains("みなも&lt;script&gt;alert(1)&lt;/script&gt;&amp;東町 御中", html);
        string[] external = ["<script", "<link", "<img", "<iframe", "src=", "href=", "url(", "@import", "http:", "https:"];
        Assert.All(external, text => Assert.DoesNotContain(text, html, StringComparison.OrdinalIgnoreCase));
    }

    [Fact(DisplayName = "写しは、同じ請求書からは同じ中身になる(保存したハッシュ値と、描き出し直した中身のハッシュ値が合う)")]
    public async Task Copy_is_the_same_for_the_same_invoice()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var issued = await IssueClosingAsync();
        var copyId = (await _app.Invoices.FindAsync(issued.Id))!.CopyDocumentId;
        var stored = (await _app.Documents.FindAsync(copyId))!.Latest;

        // 時刻を進めてから、DBから読み直した請求書を、もう一度描き出す(集まりごとに文を分けて読む。分けないと、テストでは例外になる)
        _app.Clock.Advance(TimeSpan.FromDays(3));
        await using var db = _app.CreateDbContext();
        var invoice = await db.Invoices.AsNoTracking().AsSplitQuery().SingleAsync();
        var renderer = _app.Get<IInvoiceRenderer>();
        var first = renderer.Render(invoice);
        var second = renderer.Render(invoice);

        Assert.Equal(first.Content.ToArray(), second.Content.ToArray());
        Assert.Equal(stored.Sha256, Convert.ToHexStringLower(SHA256.HashData(first.Content.Span)));
        Assert.Equal((stored.FileName, stored.ContentType), (first.FileName, first.ContentType));
    }

    [Fact(DisplayName = "出し直すと、出し直した請求書にも新しい写しが入る。取り消した請求書の写しは、そのまま残る")]
    public async Task Reissued_invoice_gets_its_own_copy()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var first = await IssueClosingAsync();
        var firstCopy = (await _app.Invoices.FindAsync(first.Id))!.CopyDocumentId;
        var before = (await _app.Documents.FindAsync(firstCopy))!.Versions;
        Assert.True((await _app.ReverseAsync(saleId, ("P0001", 85m))).IsSuccess);
        _app.Clock.Advance(TimeSpan.FromHours(1));
        var opened = await _app.Invoices.FindAsync(first.Id);

        var reissued = await _app.Invoices.ReissueAsync(
            await _app.ReissueRequestAsync(first.Id, opened!.Version), TestApp.OfficeClerk);

        Assert.True(reissued.IsSuccess, reissued.Error?.Message);
        var cancelled = await _app.Invoices.FindAsync(first.Id);
        var invoice = await _app.Invoices.FindAsync(reissued.Value.Issued.Id);
        Assert.Equal(firstCopy, cancelled!.CopyDocumentId);
        Assert.Equal(before, (await _app.Documents.FindAsync(firstCopy))!.Versions);
        Assert.NotEqual(firstCopy, invoice!.CopyDocumentId);
        var copy = (await _app.Documents.FindAsync(invoice.CopyDocumentId))!.Latest;
        Assert.Equal(("IV-2601-0002.html", 2203m), (copy.FileName, copy.Amount));
        Assert.Contains("黒(正しい伝票) SA-2601-0003", await CopyOfAsync(invoice.Id));
    }

    [Fact(DisplayName = "出し直した請求書の写しには、どの請求書を取り消して出し直したものかが1行載る(すぐ前の請求書の番号)。最初の請求書の写しには載らない")]
    public async Task Reissued_copy_names_the_cancelled_invoice()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var first = await IssueClosingAsync();
        Assert.True((await _app.ReverseAsync(saleId, ("P0001", 85m))).IsSuccess);
        _app.Clock.Advance(TimeSpan.FromHours(1));
        var second = await ReissueAsync(first.Id);

        // 出し直した請求書を、もう一度出し直す。載るのは、すぐ前(2枚目)の番号
        _app.Clock.Advance(TimeSpan.FromHours(1));
        var third = await ReissueAsync(second.Id);

        Assert.Equal(("IV-2601-0001", "IV-2601-0002", "IV-2601-0003"), (first.Number, second.Number, third.Number));
        Assert.DoesNotContain("取り消して出し直した", await CopyOfAsync(first.Id));
        Assert.Contains("<p>この請求書は、IV-2601-0001 を取り消して出し直したものです。</p>", await CopyOfAsync(second.Id));
        Assert.Contains("<p>この請求書は、IV-2601-0002 を取り消して出し直したものです。</p>", await CopyOfAsync(third.Id));

        // 前の請求書の番号は、発行した時に写して持つ(画面にも、同じ1行を出す)。発行の監査の記録にも残る
        List<string?> numbers = [];
        foreach (var id in new[] { first.Id, second.Id, third.Id })
        {
            numbers.Add((await _app.Invoices.FindAsync(id))!.ReplacesInvoiceNumber);
        }

        Assert.Equal([null, "IV-2601-0001", "IV-2601-0002"], numbers);
        Assert.Equal(
            ["IV-2601-0001:", "IV-2601-0002:IV-2601-0001", "IV-2601-0003:IV-2601-0002"],
            await _app.QueryStringsAsync("SELECT number || ':' || coalesce(replaces_invoice_number, '') FROM invoices ORDER BY number"));
        Assert.Equal(
            ["\"IV-2601-0001\""],
            await _app.QueryStringsAsync(
                "SELECT (after -> 'ReplacesInvoiceNumber')::text FROM audit_logs WHERE action = 'Issue' AND target_number = 'IV-2601-0002'"));
    }

    [Fact(DisplayName = "請求書を出せなかったとき(ぶつかった)は、写しも書類の保存に入らない")]
    public async Task Failed_issue_stores_no_copy()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var request = new ClosingInvoiceRequest(await _app.CustomerIdAsync("C0001"), January20, [saleId]);
        _app.Interruptions.BeforeNextSave(async () =>
        {
            var other = await _app.Invoices.IssueClosingAsync(request, TestApp.OfficeClerk);
            Assert.True(other.IsSuccess, other.Error?.Message);
        });

        var result = await _app.Invoices.IssueClosingAsync(request, TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, result.Error);
        Assert.Single(await _app.QueryStringsAsync("SELECT id::text FROM stored_documents"));
        Assert.Single(await _app.QueryStringsAsync("SELECT id::text FROM audit_logs WHERE target_type = 'StoredDocument'"));
    }

    [Fact(DisplayName = "写しの列は必須で、既定の値も無い:DBに直接つないでも、写しの無い請求書は入らない(NOT NULL で断られる)")]
    public async Task Database_refuses_an_invoice_without_a_copy()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        await IssueClosingAsync();

        Assert.Equal(["NO:"], await InvoiceColumnAsync("copy_document_id"));

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => _app.ExecuteAsync(InsertNextMonthInvoiceSql(copyDocumentId: null)));

        Assert.Equal((PostgresErrorCodes.NotNullViolation, "copy_document_id"), (exception.SqlState, exception.ColumnName));
        Assert.Single(await _app.QueryStringsAsync("SELECT id::text FROM invoices"));
    }

    [Fact(DisplayName = "写しを付け忘れた請求書(写しの Id が空の Id)も入らない(写しの列は、書類の保存の書類を指すので、外部キーで断られる)")]
    public async Task Database_refuses_an_invoice_whose_copy_was_not_attached()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        await IssueClosingAsync();

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => _app.ExecuteAsync(InsertNextMonthInvoiceSql(copyDocumentId: Guid.Empty)));

        Assert.Equal(
            (PostgresErrorCodes.ForeignKeyViolation, "fk_invoices_stored_documents_copy_document_id"),
            (exception.SqlState, exception.ConstraintName));
        Assert.Single(await _app.QueryStringsAsync("SELECT id::text FROM invoices"));
    }

    [Fact(DisplayName = "写しを必須にするマイグレーションは、写しのある請求書が入ったDBにも当たる。戻すと空を許す列に戻り、当て直すと必須に戻る")]
    public async Task Copy_required_migration_can_be_rolled_back_and_reapplied()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var issued = await IssueClosingAsync();
        var copyId = (await _app.Invoices.FindAsync(issued.Id))!.CopyDocumentId;

        await using (var db = _app.CreateDbContext())
        {
            var migrations = db.Database.GetMigrations().ToList();
            var previous = migrations[
                migrations.FindIndex(name => name.EndsWith("_MakeInvoiceCopyRequired", StringComparison.Ordinal)) - 1];
            await db.GetService<IMigrator>().MigrateAsync(previous);
        }

        Assert.Equal(["YES:"], await InvoiceColumnAsync("copy_document_id"));

        var prepared = await _app.PrepareDatabaseAsync();

        Assert.Contains(prepared.AppliedMigrations, name => name.EndsWith("_MakeInvoiceCopyRequired", StringComparison.Ordinal));
        Assert.Equal(["NO:"], await InvoiceColumnAsync("copy_document_id"));
        Assert.Equal(copyId, (await _app.Invoices.FindAsync(issued.Id))!.CopyDocumentId);
    }

    [Fact(DisplayName = "前の請求書の番号の列を足すマイグレーションは、前からある行を埋めない。戻すと列が消え、当て直すと、空を許す列で戻る")]
    public async Task Replaces_number_migration_leaves_existing_rows_empty()
    {
        var saleId = await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var first = await IssueClosingAsync();
        Assert.True((await _app.ReverseAsync(saleId, ("P0001", 85m))).IsSuccess);
        _app.Clock.Advance(TimeSpan.FromHours(1));
        var second = await ReissueAsync(first.Id);

        await using (var db = _app.CreateDbContext())
        {
            var migrations = db.Database.GetMigrations().ToList();
            var previous = migrations[
                migrations.FindIndex(name => name.EndsWith("_AddInvoiceReplacesNumber", StringComparison.Ordinal)) - 1];
            await db.GetService<IMigrator>().MigrateAsync(previous);
        }

        Assert.Empty(await InvoiceColumnAsync("replaces_invoice_number"));

        var prepared = await _app.PrepareDatabaseAsync();

        // 当て直した列は、空を許し、既定の値も無い。前からある出し直しの行は、埋めない(前の請求書は、Id で分かる)
        Assert.Contains(prepared.AppliedMigrations, name => name.EndsWith("_AddInvoiceReplacesNumber", StringComparison.Ordinal));
        Assert.Equal(["YES:"], await InvoiceColumnAsync("replaces_invoice_number"));
        var invoice = await _app.Invoices.FindAsync(second.Id);
        Assert.Null(invoice!.ReplacesInvoiceNumber);
        Assert.Equal("IV-2601-0001", invoice.History.Single(entry => entry.Id == second.Id).ReplacesNumber);
    }

    /// <summary>テストの時計を、日本時間のその日(時刻はそのまま)まで進める。</summary>
    private void AdvanceTo(DateOnly date)
    {
        var today = JapanCalendar.DateOf(_app.Clock.GetUtcNow());
        _app.Clock.Advance(TimeSpan.FromDays(date.DayNumber - today.DayNumber));
    }

    /// <summary>得意先Aの、いちばん新しい締めの請求書を、締めの見込みで見ていた売上のまま出す。</summary>
    private async Task<InvoiceIssued> IssueClosingAsync()
    {
        var target = (await _app.Invoices.ListClosingTargetsAsync()).Single(candidate => candidate.CustomerCode == "C0001");
        var issued = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(target.CustomerId, target.ClosingDate, target.Sales.Select(sale => sale.SaleId).ToList()),
            TestApp.OfficeClerk);
        Assert.True(issued.IsSuccess, issued.Error?.Message);
        return issued.Value;
    }

    /// <summary>請求書の表の列が、空を許すか(YES・NO)と、既定の値(無ければ空)。列が無ければ、空の一覧。</summary>
    private Task<List<string>> InvoiceColumnAsync(string column) => _app.QueryStringsAsync(
        $"""
        SELECT is_nullable || ':' || coalesce(column_default, '')
        FROM information_schema.columns
        WHERE table_name = 'invoices' AND column_name = '{column}'
        """);

    /// <summary>
    /// 発行した請求書の行を写して、日付を1か月(31日)あとにずらした請求書を、DBにじかに入れる SQL(Id と番号は新しくする)。
    /// 写しの列は、<paramref name="copyDocumentId"/> が null なら書かない(既定の値があれば、それが入る)。写しのほかは、入れられる中身。
    /// </summary>
    private static string InsertNextMonthInvoiceSql(Guid? copyDocumentId)
    {
        var (column, value) = copyDocumentId is { } id ? (", copy_document_id", $", '{id}'") : ("", "");
        return $"""
            INSERT INTO invoices (
                id, number, status, billing_method, customer_id, issue_date, closing_date, period_start, due_date,
                issuer_name, registration_number, customer_name, rounding_mode, issued_at{column})
            SELECT gen_random_uuid(), 'IV-2602-9999', status, billing_method, customer_id, issue_date + 31, closing_date + 31,
                period_start + 31, due_date + 31, issuer_name, registration_number, customer_name, rounding_mode, issued_at{value}
            FROM invoices
            """;
    }

    /// <summary>
    /// 請求書の画面の「取り消して出し直す」と同じことをする:請求書を開き、その版と、確かめの欄に並ぶ売上のまま、取り消して出し直す。
    /// </summary>
    private async Task<InvoiceIssued> ReissueAsync(Guid invoiceId)
    {
        var opened = await _app.Invoices.FindAsync(invoiceId);
        var reissued = await _app.Invoices.ReissueAsync(
            await _app.ReissueRequestAsync(invoiceId, opened!.Version), TestApp.OfficeClerk);
        Assert.True(reissued.IsSuccess, reissued.Error?.Message);
        return reissued.Value.Issued;
    }

    /// <summary>請求書の写しを、書類の保存の口で開いて(ハッシュ値を確かめて)、文字にする。</summary>
    private async Task<string> CopyOfAsync(Guid invoiceId)
    {
        var copyId = (await _app.Invoices.FindAsync(invoiceId))!.CopyDocumentId;
        var opened = await _app.Documents.OpenAsync(copyId, 1);
        Assert.True(opened.IsSuccess, opened.Error?.Message);
        return Encoding.UTF8.GetString(opened.Value.Content);
    }
}
