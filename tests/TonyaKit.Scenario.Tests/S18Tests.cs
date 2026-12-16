using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// S18(docs/04-scenario.md):保存した書類を、取引の年月日・金額・取引先で探せる(範囲と、条件の組み合わせ)。差し替えの履歴が見える。消せない。
/// 前半:版の履歴が見え、ファイルを開ける。消す操作は無い。自社の写しは、管理者でも差し替えられない。
/// 得意先C(都度請求)に請求書を3枚出して、その写しを探す。
/// 日付は、ほかの筋書きが使っていない 2027年3月(3/2(火)・3/9(火)・3/15(月))。商品も、ほかの筋書きが使っていないもの
/// (ハンドソープ 詰替・ごみ袋 45L・マヨネーズ・焼酎。在庫は足りる)。金額は、消費税に端数が出ない額にしてある(端数処理の設定によらない)。
/// ほかの筋書きの書類も同じDBにあるので、範囲だけで探したときは、この筋書きの書類が出る・出ないことと、出た行が条件に合うことを確かめ、
/// 得意先Cの3月の書類だけが当たる組み合わせでは、出る書類をそのまま確かめる。
/// 得意先Cの請求書は、S13 が、残りのある全部に入金を当てる(増えても崩れない)。
/// 後半(差し替えの履歴):注文書を取り込んで確定し(原本が保存した書類になる)、管理者が新しいファイルと理由で差し替えると、
/// 版2と理由が履歴に出て、版1・版2とも開ける。事務には差し替えの欄が無い。理由が無いと断られる。
/// 注文書は、S01 と分けて、2027年4月(ほかの筋書きが使っていない)に、得意先 C0007 みなも南町ストア(ほかの筋書きが使っていない)から届いた、
/// 見本の読み取り役が読めないファイルにする(原本を見ながら、手で入れて確定する)。商品も、ほかの筋書きが使っていないキッチンペーパー。
/// 受注は出荷しないので、売上も請求書も立たない(前半の探す条件(3月・西口)にも当たらない)。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class S18Tests(ScenarioFixture fixture)
{
    private const string Customer = "C0003 みなも西口商店";

    /// <summary>後半で取り込む注文書のファイル名(見本の読み取り役の答えに無いファイル)。</summary>
    private const string OrderFileName = "s18-chumonsho-minamimachi-0405.png";

    /// <summary>後半で差し替える、新しい注文書のファイル名。</summary>
    private const string ReplacementFileName = "s18-chumonsho-minamimachi-0405.pdf";

    private const string ReplaceReason = "得意先から、読みやすい注文書(PDF)を送り直してもらったため";

    /// <summary>1×1 の白い PNG の画像(このテストのために作ったもの。見本の読み取り役の答えには無い)。</summary>
    private static readonly byte[] OrderPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x01,
        0x00, 0x00, 0x00, 0x01, 0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53, 0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41,
        0x54, 0x78, 0xDA, 0x63, 0xF8, 0xFF, 0xFF, 0x3F, 0x00, 0x05, 0xFE, 0x02, 0xFE, 0x33, 0x12, 0x95, 0x14, 0x00, 0x00, 0x00,
        0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
    ];

    /// <summary>HTML を開くときの CSP(スクリプトも外の読み込みも動かさない。請求書の写しを開く口と同じ)。</summary>
    private const string HtmlContentSecurityPolicy =
        "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    [Fact(DisplayName = "S18 保存した書類(請求書の写し)を、取引の年月日・金額・取引先の範囲と、その組み合わせで探せ、版の履歴とファイルが見える。消す操作は無く、自社の写しは管理者でも差し替えられない")]
    public Task Stored_documents_can_be_searched_and_their_history_viewed() => fixture.RunAsync("S18", async (office, admin) =>
    {
        // 3/2(火):得意先Cに、ハンドソープ 詰替(10%)を出荷して、都度請求の請求書を出す。248円×10 = 2,480円、消費税 248円で 2,728円
        fixture.Clock.Set(new DateTimeOffset(2027, 3, 2, 9, 0, 0, TimeSpan.FromHours(9)));
        await office.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await office.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        var (a, _) = await IssueAsync(office, "2,728円", ("P0029 ハンドソープ 詰替", 10));

        // 3/9(火):ごみ袋(10%)とマヨネーズ(8%)。298円×20 = 5,960円(消費税 596円)と、268円×25 = 6,700円(消費税 536円)で 13,792円
        fixture.Clock.Set(new DateTimeOffset(2027, 3, 9, 9, 0, 0, TimeSpan.FromHours(9)));
        var (b, bInvoiceUrl) = await IssueAsync(office, "13,792円", ("P0028 ごみ袋 45L 50枚", 20), ("P0021 マヨネーズ 450g", 25));

        // 3/15(月):焼酎(10%)。1,680円×12 = 20,160円、消費税 2,016円で 22,176円(ログインは、3/2から14日の期限の内)
        fixture.Clock.Set(new DateTimeOffset(2027, 3, 15, 9, 0, 0, TimeSpan.FromHours(9)));
        var (c, _) = await IssueAsync(office, "22,176円", ("P0024 焼酎 25度 1.8L", 12));

        // 写しのファイル名は、請求書の番号.html
        var (aFile, bFile, cFile) = ($"{a}.html", $"{b}.html", $"{c}.html");

        // 事務のホームのリンクから、保存した書類の画面を開く。はじめは、条件なしで、全部の書類が出る
        await office.OpenOfficeHomeAsync(fixture.OfficeUrl);
        await office.GetByRole(AriaRole.Link, new() { Name = "保存した書類", Exact = true }).ClickAsync();
        await office.Heading("保存した書類").WaitForAsync();
        await office.GetByTestId("search-results").And(office.Locator("[data-search='1']"))
            .WaitForAsync(new() { State = WaitForSelectorState.Attached });
        var all = await RowsAsync(office);
        Assert.Superset(new HashSet<string> { aFile, bFile, cFile }, all.Select(row => row.FileName).ToHashSet());
        await AssertNoDeleteOperationAsync(office);

        // 取引の年月日の範囲(両端の日も含む):3/3〜3/15 は、3/9 と 3/15 の写し。3/2 の写しは出ない
        var found = await SearchAsync(office, new(DateFrom: "2027-03-03", DateTo: "2027-03-15"));
        AssertIncluded(found, [bFile, cFile], [aFile]);
        Assert.All(found, row => Assert.InRange(row.Date, new DateOnly(2027, 3, 3), new DateOnly(2027, 3, 15)));

        // 3/2〜3/9 は、3/2 と 3/9 の写し
        found = await SearchAsync(office, new(DateFrom: "2027-03-02", DateTo: "2027-03-09"));
        AssertIncluded(found, [aFile, bFile], [cFile]);
        Assert.All(found, row => Assert.InRange(row.Date, new DateOnly(2027, 3, 2), new DateOnly(2027, 3, 9)));

        // 金額の範囲(両端の額も含む):2,729円〜22,175円 は、13,792円の写しだけ(2,728円と 22,176円は、1円ずつ外れる)
        found = await SearchAsync(office, new(AmountFrom: "2729", AmountTo: "22175"));
        AssertIncluded(found, [bFile], [aFile, cFile]);
        Assert.All(found, row => Assert.InRange(row.Amount, 2_729m, 22_175m));

        // 2,728円〜13,792円 は、2,728円と 13,792円の写し
        found = await SearchAsync(office, new(AmountFrom: "2728", AmountTo: "13792"));
        AssertIncluded(found, [aFile, bFile], [cFile]);
        Assert.All(found, row => Assert.InRange(row.Amount, 2_728m, 13_792m));

        // 取引先(名前の一部):「西口」は、得意先Cの写しの全部
        found = await SearchAsync(office, new(Counterparty: "西口"));
        AssertIncluded(found, [aFile, bFile, cFile], []);
        Assert.All(found, row => Assert.Contains("西口", row.Counterparty, StringComparison.Ordinal));

        // 組み合わせ:3月・10,000円から・「西口」は、3/9 と 3/15 の写しだけ(取引の年月日の順)
        found = await SearchAsync(office, new(DateFrom: "2027-03-01", DateTo: "2027-03-31", AmountFrom: "10000", Counterparty: "西口"));
        Assert.Equal(
            [
                new DocumentRow("請求書", new DateOnly(2027, 3, 9), 13_792m, "みなも西口商店", "1", bFile),
                new DocumentRow("請求書", new DateOnly(2027, 3, 15), 22_176m, "みなも西口商店", "1", cFile),
            ],
            found);

        // 組み合わせ:種類(請求書)・3月・13,792円まで・「西口」は、3/2 と 3/9 の写しだけ。種類が注文書なら、当たる書類は無い
        found = await SearchAsync(
            office, new(DateFrom: "2027-03-01", DateTo: "2027-03-31", AmountTo: "13792", Counterparty: "西口", DocumentType: "請求書"));
        Assert.Equal([aFile, bFile], found.Select(row => row.FileName));
        found = await SearchAsync(
            office, new(DateFrom: "2027-03-01", DateTo: "2027-03-31", AmountTo: "13792", Counterparty: "西口", DocumentType: "注文書"));
        Assert.Empty(found);
        Assert.Equal("当たる書類は、ありません。", await office.GetByTestId("no-documents").InnerTextAsync());

        // 範囲の始まりが終わりより後なら、探さずに、入力のまちがいを出す(ほかの画面と同じ形)
        await SearchAsync(office, new(DateFrom: "2027-03-15", DateTo: "2027-03-02"));
        Assert.Equal(
            "取引の年月日の範囲は、始まりの日を、終わりの日より後にはできません。",
            await office.GetByTestId("error").InnerTextAsync());
        Assert.Equal(0, await office.GetByTestId("document-row").CountAsync());
        await SearchAsync(office, new(AmountFrom: "13792", AmountTo: "2728"));
        Assert.Equal("金額の範囲は、下限を、上限より大きくはできません。", await office.GetByTestId("error").InnerTextAsync());

        // 結果の行から、3/9 の写しの画面(詳しく)を開く
        await SearchAsync(office, new(DateFrom: "2027-03-09", DateTo: "2027-03-09", Counterparty: "西口"));
        await office.GetByTestId("document-link").Filter(new() { HasText = bFile }).ClickAsync();
        await office.Heading($"保存した書類 {bFile}").WaitForAsync();
        var documentUrl = office.Url;
        Assert.Equal("請求書", await office.GetByTestId("document-type").InnerTextAsync());
        Assert.Equal("2027/03/09", await office.GetByTestId("transaction-date").InnerTextAsync());
        Assert.Equal("13,792円", await office.GetByTestId("amount").InnerTextAsync());
        Assert.Equal("みなも西口商店", await office.GetByTestId("counterparty").InnerTextAsync());
        Assert.Equal("1", await office.GetByTestId("latest-version").InnerTextAsync());

        // 版の履歴:版1だけ。保存したのは、請求書を出した事務。差し替えの理由は無い
        var version = Assert.Single(await office.GetByTestId("version-row").AllAsync());
        Assert.Equal("1", await version.GetByTestId("version-number").InnerTextAsync());
        Assert.Equal("2027/03/09", await version.GetByTestId("version-transaction-date").InnerTextAsync());
        Assert.Equal("13,792円", await version.GetByTestId("version-amount").InnerTextAsync());
        Assert.Equal("みなも西口商店", await version.GetByTestId("version-counterparty").InnerTextAsync());
        Assert.Equal(bFile, await version.GetByTestId("version-file-name").InnerTextAsync());
        Assert.Equal("事務(見本)", await version.GetByTestId("version-stored-by").InnerTextAsync());
        Assert.StartsWith("2027/03/09 ", await version.GetByTestId("version-stored-at").InnerTextAsync(), StringComparison.Ordinal);
        Assert.Equal("—", await version.GetByTestId("version-reason").InnerTextAsync());

        // 開くリンク:写し(発行した時の HTML)が開く。大きさと SHA-256 は、開いたファイルのものと合う。
        // HTML には、スクリプトも外の読み込みも動かさない CSP。種類を推し量らせない・手元に残させない。ファイル名は filename* で渡す
        var link = version.GetByTestId("open-file");
        var file = await office.Context.APIRequest.GetAsync($"{fixture.OfficeUrl}/{await link.GetAttributeAsync("href")}");
        Assert.Equal(200, file.Status);
        Assert.Equal("text/html; charset=utf-8", file.Headers["content-type"]);
        Assert.Equal(HtmlContentSecurityPolicy, file.Headers["content-security-policy"]);
        Assert.Equal("nosniff", file.Headers["x-content-type-options"]);
        Assert.Equal("no-store", file.Headers["cache-control"]);
        Assert.Equal($"inline; filename*=UTF-8''{bFile}", file.Headers["content-disposition"]);
        var body = await file.BodyAsync();
        Assert.Equal(
            Convert.ToHexStringLower(SHA256.HashData(body)),
            await version.GetByTestId("version-sha256").InnerTextAsync());
        Assert.Equal(
            body.Length.ToString("#,0", CultureInfo.InvariantCulture) + "バイト",
            await version.GetByTestId("version-size").InnerTextAsync());
        var html = await file.TextAsync();
        Assert.Contains($"<title>請求書 {b}</title>", html);
        Assert.Contains("<p class=\"customer\">みなも西口商店 御中</p>", html);

        // 画面のリンクを押すと、別の画面で写しが開く
        var popup = await office.RunAndWaitForPopupAsync(() => link.ClickAsync());
        await popup.WaitForLoadStateAsync();
        Assert.Equal($"請求書 {b}", await popup.TitleAsync());
        await popup.CloseAsync();

        // 消す操作は、どこにも無い。自社の写しには、差し替えの欄の代わりに、一言が出る
        await AssertNoDeleteOperationAsync(office);
        await AssertOwnCopyIsNotReplaceableAsync(office);

        // 管理者でも、自社の写しには、差し替えの欄が無い
        await admin.SignInAsync(fixture.OfficeUrl, SampleAccounts.Admin);
        await admin.GotoAsync(documentUrl);
        await admin.Heading($"保存した書類 {bFile}").WaitForAsync();
        await AssertOwnCopyIsNotReplaceableAsync(admin);
        await AssertNoDeleteOperationAsync(admin);

        // 請求書の画面からも、写しの保存した書類の画面へ行ける
        await office.GotoAsync(bInvoiceUrl);
        await office.GetByTestId("invoice-number").Filter(new() { HasText = b }).WaitForAsync();
        await office.GetByTestId("copy-document-link").ClickAsync();
        await office.Heading($"保存した書類 {bFile}").WaitForAsync();
        Assert.Equal(documentUrl, office.Url);
    });

    [Fact(DisplayName = "S18 注文書を取り込んで確定すると、原本が保存した書類(注文書)になる。管理者は、新しいファイルと理由1行で差し替えられ、版の履歴に版2と理由が出て、版1・版2とも開ける。事務には差し替えの欄が無い。理由が無いと断られる")]
    public Task Order_document_replacement_history_is_visible() => fixture.RunAsync("S18-replace", async (office, admin) =>
    {
        // 4/6(火):得意先(みなも南町ストア)から届いた注文書を取り込む。見本の読み取り役は読めないので、原本を見ながら手で入れる
        fixture.Clock.Set(new DateTimeOffset(2027, 4, 6, 9, 0, 0, TimeSpan.FromHours(9)));
        await office.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await office.OpenOrderIntakeAsync(fixture.OfficeUrl);
        await office.ReadOrderDocumentAsync(new FilePayload { Name = OrderFileName, MimeType = "image/png", Buffer = OrderPng });
        Assert.Single(await office.GetByTestId("unreadable-part").AllInnerTextsAsync());
        await office.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = "C0007 みなも南町ストア" });
        await office.WaitForFunctionAsync("() => !!document.getElementById('intake-ship-to')?.value");
        await office.GetByLabel("注文書の日付").FillAsync("2027-04-05");
        await office.GetByRole(AriaRole.Button, new() { Name = "行を足す" }).ClickAsync();
        var line = office.GetByTestId("intake-line");
        Assert.Equal("足した行", await line.GetByTestId("line-number").InnerTextAsync());
        Assert.Equal("手で足した", await line.GetByTestId("line-source").InnerTextAsync());
        await line.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = "P0027 キッチンペーパー 2ロール" });
        await line.GetByLabel("数量").FillAsync("2");
        await line.GetByTestId("line-unit-price").Filter(new() { HasText = "228円" }).WaitForAsync();
        Assert.Equal("ケース", await line.GetByLabel("単位").SelectedOptionAsync());

        // 確定すると、手で入れた所が、直した所として残る(得意先・注文書の日付・足した行)
        await office.GetByTestId("confirm").ClickAsync();
        await office.GetByTestId("notice").WaitForAsync();
        Assert.Equal(
            [
                ("—", "得意先", "—", "C0007 みなも南町ストア"),
                ("—", "注文書の日付", "2027/04/06", "2027/04/05"),
                ("1行目", "行を足した", "—", "P0027 キッチンペーパー 2ロール 2ケース"),
            ],
            await office.AmendmentsAsync());

        // 原本は、保存した書類(注文書)になった。金額は、受注の明細の金額(228円 × 48 = 10,944円。税抜)
        await office.GetByTestId("intake-document-link").ClickAsync();
        await office.Heading($"保存した書類 {OrderFileName}").WaitForAsync();
        var documentUrl = office.Url;
        Assert.Equal("注文書", await office.GetByTestId("document-type").InnerTextAsync());
        Assert.Equal("2027/04/05", await office.GetByTestId("transaction-date").InnerTextAsync());
        Assert.Equal("10,944円", await office.GetByTestId("amount").InnerTextAsync());
        Assert.Equal("みなも南町ストア", await office.GetByTestId("counterparty").InnerTextAsync());

        // 事務には、差し替えの欄が無い(だれができるかを一言出す)。消す操作も無い
        Assert.Equal(0, await office.GetByTestId("replace-form").CountAsync());
        Assert.Equal(0, await office.Locator("input[type=file]").CountAsync());
        Assert.Equal("差し替えは、経理と管理者だけができます。", await office.GetByTestId("replace-not-allowed").InnerTextAsync());
        await AssertNoDeleteOperationAsync(office);

        // 管理者が、新しいファイル(PDF)で差し替える。理由が無いと断られ、版は増えない
        await admin.SignInAsync(fixture.OfficeUrl, SampleAccounts.Admin);
        await admin.GotoAsync(documentUrl);
        await admin.GetByTestId("replace-form").WaitForAsync();
        var replacement = Encoding.UTF8.GetBytes("%PDF-1.7\n%注文書 4/5 みなも南町ストア(見本)\n%%EOF\n");
        await admin.GetByTestId("replace-file").SetInputFilesAsync(
            new FilePayload { Name = ReplacementFileName, MimeType = "application/pdf", Buffer = replacement });
        await admin.GetByTestId("replace-file-info").Filter(new() { HasText = ReplacementFileName }).WaitForAsync();
        await admin.GetByRole(AriaRole.Button, new() { Name = "差し替える" }).ClickAsync();
        Assert.Equal("差し替えの理由を入れてください。", await admin.GetByTestId("error").InnerTextAsync());
        Assert.Equal(1, await admin.GetByTestId("version-row").CountAsync());

        // 理由を1行書いて差し替えると、版2と理由が、版の履歴に出る(版1も、そのまま残る)
        await admin.GetByLabel("差し替えの理由(1行)").FillAsync(ReplaceReason);
        await admin.GetByRole(AriaRole.Button, new() { Name = "差し替える" }).ClickAsync();
        Assert.Equal("差し替えました(版2)。", await admin.GetByTestId("notice").InnerTextAsync());
        await AssertReplacementHistoryAsync(admin);
        await AssertNoDeleteOperationAsync(admin);

        // 事務が読み込み直しても、版2と理由が見える(差し替えの欄は無いまま)。版1(PNG)・版2(PDF)とも、開ける
        await office.ReloadAsync();
        await office.Heading($"保存した書類 {ReplacementFileName}").WaitForAsync();
        await AssertReplacementHistoryAsync(office);
        Assert.Equal(0, await office.GetByTestId("replace-form").CountAsync());
        var versions = office.GetByTestId("version-row");
        foreach (var (index, contentType, content) in new[] { (0, "image/png", OrderPng), (1, "application/pdf", replacement) })
        {
            var version = versions.Nth(index);
            var opened = await office.Context.APIRequest.GetAsync(
                $"{fixture.OfficeUrl}/{await version.GetByTestId("open-file").GetAttributeAsync("href")}");
            Assert.Equal(200, opened.Status);
            Assert.Equal(contentType, opened.Headers["content-type"]);
            Assert.Equal("frame-ancestors 'self'", opened.Headers["content-security-policy"]);
            var body = await opened.BodyAsync();
            Assert.Equal(content, body);
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(body)), await version.GetByTestId("version-sha256").InnerTextAsync());
        }
    });

    /// <summary>差し替えのあとの版の履歴:版1(取り込んだ原本。事務)と版2(差し替え。管理者。理由つき)。</summary>
    private static async Task AssertReplacementHistoryAsync(IPage page)
    {
        Assert.Equal("2", await page.GetByTestId("latest-version").InnerTextAsync());
        var versions = page.GetByTestId("version-row");
        Assert.Equal(["1", "2"], await versions.GetByTestId("version-number").AllInnerTextsAsync());
        Assert.Equal([OrderFileName, ReplacementFileName], await versions.GetByTestId("version-file-name").AllInnerTextsAsync());
        Assert.Equal(["事務(見本)", "管理者(見本)"], await versions.GetByTestId("version-stored-by").AllInnerTextsAsync());
        Assert.Equal(["—", ReplaceReason], await versions.GetByTestId("version-reason").AllInnerTextsAsync());
        Assert.Equal(["2027/04/05", "2027/04/05"], await versions.GetByTestId("version-transaction-date").AllInnerTextsAsync());
    }

    /// <summary>
    /// 事務のアプリで、得意先Cに出荷して都度請求の請求書を出し、請求の金額を確かめる(事務と倉庫に、ログインしておく)。
    /// 請求書の番号と、請求書の画面の場所を返す。
    /// </summary>
    private async Task<(string InvoiceNumber, string InvoiceUrl)> IssueAsync(
        IPage page, string expectedTotal, params (string Product, int Quantity)[] lines)
    {
        var (_, shipment) = await page.OrderAndShipAsync(fixture.OfficeUrl, fixture.WarehouseUrl, Customer, lines);
        var invoiceNumber = await page.IssuePerSaleInvoiceAsync(fixture.OfficeUrl, shipment);
        Assert.Equal(expectedTotal, await page.GetByTestId("invoice-total").InnerTextAsync());
        return (invoiceNumber, page.Url);
    }

    /// <summary>
    /// 保存した書類の画面で、条件を入れ直して探し、出た行を返す(入れない条件は、空にする)。
    /// 探し終えるのを、結果の欄の印(探し終えた回数)が1つ進むことで待つ(前の結果を読まないように)。
    /// </summary>
    private static async Task<IReadOnlyList<DocumentRow>> SearchAsync(IPage page, Conditions conditions)
    {
        await page.GetByLabel("取引の年月日(この日から)").FillAsync(conditions.DateFrom ?? "");
        await page.GetByLabel("取引の年月日(この日まで)").FillAsync(conditions.DateTo ?? "");
        await page.GetByLabel("金額(この額から)").FillAsync(conditions.AmountFrom ?? "");
        await page.GetByLabel("金額(この額まで)").FillAsync(conditions.AmountTo ?? "");
        await page.GetByLabel("取引先(名前の一部)").FillAsync(conditions.Counterparty ?? "");
        await page.GetByLabel("種類").SelectOptionAsync(new SelectOptionValue { Label = conditions.DocumentType ?? "(どの種類も)" });

        var results = page.GetByTestId("search-results");
        var searched = int.Parse(await results.GetAttributeAsync("data-search") ?? "0", CultureInfo.InvariantCulture);
        await page.GetByTestId("search").ClickAsync();
        // 入力のまちがいのときは、結果の欄が空(見えない)なので、欄があることだけを待つ
        await results.And(page.Locator($"[data-search='{searched + 1}']"))
            .WaitForAsync(new() { State = WaitForSelectorState.Attached });
        return await RowsAsync(page);
    }

    /// <summary>結果の表の行(画面に出たまま)。</summary>
    private static async Task<IReadOnlyList<DocumentRow>> RowsAsync(IPage page)
    {
        var rows = page.GetByTestId("document-row");
        var types = await rows.GetByTestId("document-type").AllInnerTextsAsync();
        var dates = await rows.GetByTestId("transaction-date").AllInnerTextsAsync();
        var amounts = await rows.GetByTestId("amount").AllInnerTextsAsync();
        var counterparties = await rows.GetByTestId("counterparty").AllInnerTextsAsync();
        var versions = await rows.GetByTestId("latest-version").AllInnerTextsAsync();
        var fileNames = await rows.GetByTestId("document-link").AllInnerTextsAsync();
        return Enumerable.Range(0, types.Count)
            .Select(i => new DocumentRow(
                types[i],
                DateOnly.ParseExact(dates[i], "yyyy/MM/dd", CultureInfo.InvariantCulture),
                PageExtensions.ParseYen(amounts[i]),
                counterparties[i],
                versions[i],
                fileNames[i]))
            .ToList();
    }

    /// <summary>この筋書きの書類のうち、出るはずのものが出て、出ないはずのものが出ないこと(ほかの筋書きの書類は問わない)。</summary>
    private static void AssertIncluded(IReadOnlyList<DocumentRow> found, string[] included, string[] excluded)
    {
        var names = found.Select(row => row.FileName).ToHashSet();
        Assert.Superset(included.ToHashSet(), names);
        Assert.Empty(names.Intersect(excluded));
    }

    /// <summary>画面に、消す操作(「消」か「削除」を含むボタンとリンク)が無いこと。</summary>
    private static async Task AssertNoDeleteOperationAsync(IPage page)
    {
        var controls = (await page.GetByRole(AriaRole.Button).AllInnerTextsAsync())
            .Concat(await page.GetByRole(AriaRole.Link).AllInnerTextsAsync());
        Assert.DoesNotContain(controls, text => text.Contains('消', StringComparison.Ordinal) || text.Contains("削除", StringComparison.Ordinal));
    }

    /// <summary>自社の写しの画面:差し替えの欄(ファイルを選ぶ欄とボタン)が無く、差し替えないことの一言が出る。</summary>
    private static async Task AssertOwnCopyIsNotReplaceableAsync(IPage page)
    {
        // 画面は、書類を読み終えてから全部を一度に出す(見出しを待ってあれば、欄の有る無しも決まっている)
        Assert.Equal(0, await page.GetByTestId("replace-form").CountAsync());
        Assert.Equal(0, await page.GetByTestId("replace-not-allowed").CountAsync());
        Assert.Equal(0, await page.Locator("input[type=file]").CountAsync());
        Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "差し替える" }).CountAsync());
        Assert.Equal(
            "自社の写しは差し替えません。直すときは、伝票を取り消して出し直します。",
            await page.GetByTestId("own-copy-note").InnerTextAsync());
    }

    /// <summary>探す条件(画面に入れる文字のまま。null の条件は、空にする)。</summary>
    private sealed record Conditions(
        string? DateFrom = null,
        string? DateTo = null,
        string? AmountFrom = null,
        string? AmountTo = null,
        string? Counterparty = null,
        string? DocumentType = null);

    /// <summary>結果の表の1行(種類・取引の年月日・金額・取引先・最新の版・ファイル名)。</summary>
    private sealed record DocumentRow(
        string Type, DateOnly Date, decimal Amount, string Counterparty, string Version, string FileName);
}
