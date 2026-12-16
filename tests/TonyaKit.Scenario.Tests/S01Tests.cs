using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// S01(docs/04-scenario.md):1/4(月)、メールで届いた得意先Aの注文書(PDF)を取り込む。読み取り役の下書きを事務が確かめ、1か所直して確定する。
/// 下書きに8%の商品2つと10%の商品1つが入る。直した所が記録される。在庫が引き当たる。原本が保存される。
/// 注文書は、リポジトリの見本(src/TonyaKit.Infrastructure/SampleData/OrderDocuments/)。見本の読み取り役は、中身のハッシュで見分けて、
/// 決まった答えを返す。2行目の候補は、わざと違う(読み取り役は「P0011 ほうじ茶 2L」と読む。正しくは「P0002 麦茶 2L」)。
/// 直して確定すると、呼び名の表に覚え、同じ注文書をもう一度(PNG で)取り込むと、2行目の候補は呼び名の表から P0002 になる(2回めは確定しない)。
/// 確定した受注は、出荷も取り消しもしない。ほかの筋書きと、どの順で走ってもぶつからないため:
/// 出荷しないので売上が立たず、S11 の得意先Aの締めの請求書には入らない。在庫は、ほかの筋書きの分を引いても足りる
/// (麦茶 2L は在庫60本に、この筋書きの18本と、S07・ClockTests の18本。緑茶とビールは、在庫240本ずつ)。
/// ほかの筋書きは、受注を番号で探す。受注の番号は、ほかの筋書きの受注しだいで変わるので、形だけを確かめる。
/// 知らないファイル(このテストで作る小さな PNG)は、「読めませんでした」の下書きになる(手で入れて確定するのは、S18 の後半で確かめる)。
/// 監査の記録(取り込み・確定・呼び名の表)も、ここで確かめる。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed partial class S01Tests(ScenarioFixture fixture)
{
    private const string Customer = "C0001 みなも東町ストア";
    private const string PdfName = "order-customer-a-2027-01-04.pdf";
    private const string PngName = "order-customer-a-2027-01-04.png";
    private const string UnknownName = "s01-unknown-order.png";

    /// <summary>見本の読み取り役が、知らないファイルに返す、読めなかった所。</summary>
    private const string UnreadableMessage = "見本の読み取り役では、この書類を読めませんでした。原本を見ながら、手で入力してください。";

    /// <summary>1×1 の白い PNG の画像(このテストのために作ったもの。見本の読み取り役の答えには無い)。</summary>
    private static readonly byte[] UnknownPng =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x01,
        0x00, 0x00, 0x00, 0x01, 0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53, 0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41,
        0x54, 0x78, 0xDA, 0x63, 0xF8, 0xFF, 0xFF, 0x3F, 0x00, 0x05, 0xFE, 0x02, 0xFE, 0x33, 0x12, 0x95, 0x14, 0x00, 0x00, 0x00,
        0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
    ];

    private static readonly string SampleDirectory =
        Path.Combine(RepositoryLayout.Root, "src", "TonyaKit.Infrastructure", "SampleData", "OrderDocuments");

    [Fact(DisplayName = "S01 1/4 得意先Aの注文書(PDF)を取り込むと、見本の読み取り役の下書きに8%の商品2つと10%の商品1つが入る。2行目の候補(読み取り役)を直して確定すると、受注が確定し、直した所が残り、在庫が引き当たり、原本が保存した書類になる(開くと同じハッシュ)。もう一度(PNG で)取り込むと、2行目は呼び名の表の候補になる。知らないファイルは「読めませんでした」の下書きになる。取り込み・確定・呼び名の表は、監査の記録に残る")]
    public Task Order_document_is_read_amended_and_confirmed() => fixture.RunAsync("S01", async page =>
    {
        var pdf = await File.ReadAllBytesAsync(Path.Combine(SampleDirectory, PdfName));
        var png = await File.ReadAllBytesAsync(Path.Combine(SampleDirectory, PngName));
        var pdfSha256 = Convert.ToHexStringLower(SHA256.HashData(pdf));

        // 1/4(月)の朝。時計を決めてからログインし、事務のホームのリンクから、注文書の取り込みの画面を開く
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(9)));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.OpenOfficeHomeAsync(fixture.OfficeUrl);
        await page.GetByRole(AriaRole.Link, new() { Name = "注文書の取り込み", Exact = true }).ClickAsync();
        await page.Heading("注文書の取り込み").WaitForAsync();

        // メールで届いた注文書(PDF)を取り込むと、その取り込みの画面(原本と下書き)が出る
        var intakeId = await page.ReadOrderDocumentAsync(new FilePayload { Name = PdfName, MimeType = "application/pdf", Buffer = pdf });
        Assert.Equal("読み取り済み", await page.GetByTestId("intake-status").InnerTextAsync());
        Assert.Equal("見本の読み取り役", await page.GetByTestId("reader-name").InnerTextAsync());
        Assert.StartsWith("事務(見本) 2027/01/04 ", await page.GetByTestId("read-by").InnerTextAsync(), StringComparison.Ordinal);
        Assert.Equal(1, await page.GetByTestId("no-unreadable-parts").CountAsync());

        // 原本:PDF は、画面の中に開く口から出す。SHA-256 は、取り込んだファイルのもの
        Assert.Equal($"order-intake/{intakeId}/file", await page.GetByTestId("original-frame").GetAttributeAsync("src"));
        Assert.Equal(pdfSha256, await page.GetByTestId("original-sha256").InnerTextAsync());
        await AssertOriginalAsync(page, intakeId, "application/pdf", PdfName, pdf);

        // 下書き:得意先は候補の得意先A(納品先は1つだけなので、それが入る)。注文書の日付と希望の納期は、読み取りのまま
        Assert.Equal(Customer, await page.GetByLabel("得意先").SelectedOptionAsync());
        Assert.Equal("みなも東町ストア", await page.GetByTestId("customer-written-name").InnerTextAsync());
        Assert.Equal("本店(〒000-0000 架空県みなも市東町1-1)", await page.GetByLabel("納品先").SelectedOptionAsync());
        Assert.Equal("2027-01-04", await page.GetByLabel("注文書の日付").InputValueAsync());
        Assert.Equal("2027-01-05", await page.GetByLabel("希望の納期").InputValueAsync());

        // 明細は3行:8%(軽減税率)の商品2つと、10%(標準税率)の商品1つ。税率の区分は、商品から。
        // 2行目の候補は、読み取り役の「P0011 ほうじ茶 2L」(書き方は「麦茶 2リットル」。正しくは麦茶)
        Assert.Equal(
            [
                new DraftLine("1行目", "お茶 500ペット", "P0001 緑茶 500ml", "読み取り役", "軽減税率", "ケース", "2", "89.5円"),
                new DraftLine("2行目", "麦茶 2リットル", "P0011 ほうじ茶 2L", "読み取り役", "軽減税率", "ケース", "3", "168円"),
                new DraftLine("3行目", "缶ビール 350", "P0023 ビール 350ml 缶", "読み取り役", "標準税率", "ケース", "1", "198円"),
            ],
            await DraftLinesAsync(page));

        // 原本を見て、2行目の商品を「P0002 麦茶 2L」に直す。単価は、得意先Aの麦茶の単価(150円)になる
        var second = page.GetByTestId("intake-line").Nth(1);
        await second.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = "P0002 麦茶 2L" });
        await second.GetByTestId("line-unit-price").Filter(new() { HasText = "150円" }).WaitForAsync();
        Assert.Equal("軽減税率", await second.GetByTestId("line-tax-category").InnerTextAsync());
        var barleyTeaId = Guid.Parse(await second.GetByLabel("商品").InputValueAsync());

        // 確定すると、受注ができ、同じ画面に、受注の番号・保存した書類へのリンク・直した所が出る
        await page.GetByTestId("confirm").ClickAsync();
        var notice = page.GetByTestId("notice");
        await notice.WaitForAsync();
        var orderNumber = ConfirmedNotice().Match(await notice.InnerTextAsync()) is { Success: true } match
            ? match.Groups["number"].Value
            : throw new InvalidOperationException($"確定の知らせが、思った形ではありません:{await notice.InnerTextAsync()}");
        Assert.Equal(0, await page.GetByTestId("error").CountAsync());
        Assert.Equal("確定", await page.GetByTestId("intake-status").InnerTextAsync());
        Assert.Equal(orderNumber, await page.GetByTestId("intake-order-link").InnerTextAsync());
        Assert.StartsWith("事務(見本) 2027/01/04 ", await page.GetByTestId("confirmed-by").InnerTextAsync(), StringComparison.Ordinal);

        // 直した所は、2行目の商品だけ(下書き:読み取り役の候補、確定:直した商品)
        Assert.Equal([("2行目", "商品", "P0011 ほうじ茶 2L", "P0002 麦茶 2L")], await page.AmendmentsAsync());

        // 確定した取り込みは、読むだけで出す(読み込み直しても、確定の欄は無い)
        await page.ReloadAsync();
        await page.GetByTestId("amendment").WaitForAsync();
        Assert.Equal(0, await page.GetByTestId("confirm").CountAsync());
        Assert.Equal(0, await page.Locator("select").CountAsync());
        Assert.Equal("確定", await page.GetByTestId("intake-status").InnerTextAsync());

        // 取り込みの一覧:確定・得意先A・受注の番号
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        var row = page.GetByTestId("intake-row").Filter(new() { HasText = PdfName });
        Assert.Equal("確定", await row.GetByTestId("intake-status").InnerTextAsync());
        Assert.Equal("みなも東町ストア", await row.GetByTestId("intake-customer").InnerTextAsync());
        Assert.Equal(orderNumber, await row.GetByTestId("intake-order-number").InnerTextAsync());
        Assert.StartsWith("2027/01/04 ", await row.GetByTestId("intake-read-at").InnerTextAsync(), StringComparison.Ordinal);

        // 受注:確定。明細は、ケースを入数でバラにした数(緑茶 2×24・麦茶 3×6・ビール 1×24)で、在庫を全部引き当てた。単価は得意先Aのもの
        await row.GetByTestId("intake-link").ClickAsync();
        await page.GetByTestId("intake-order-link").ClickAsync();
        await page.Heading($"受注 {orderNumber}").WaitForAsync();
        Assert.Equal("確定", await page.GetByTestId("order-status").InnerTextAsync());
        Assert.Equal("本店", await page.GetByTestId("order-ship-to").InnerTextAsync());
        Assert.Equal("2027/01/05", await page.GetByTestId("order-requested-delivery-date").InnerTextAsync());
        var orderLines = page.GetByTestId("order-line");
        Assert.Equal(
            [
                "P0001 緑茶 500ml 48 89.5円 48 0 0",
                "P0002 麦茶 2L 18 150円 18 0 0",
                "P0023 ビール 350ml 缶 24 198円 24 0 0",
            ],
            (await orderLines.AllInnerTextsAsync()).Select(Normalize));

        // 出荷の状況:引き当てた分が、出荷待ちに出る
        await page.GotoAsync(fixture.OfficeUrl + "/shipments");
        await page.Heading("出荷の状況").WaitForAsync();
        var pending = await page.GetByTestId("pending-shipment").Filter(new() { HasText = orderNumber }).InnerTextAsync();
        Assert.Contains("P0001 緑茶 500ml × 48", pending);
        Assert.Contains("P0002 麦茶 2L × 18", pending);
        Assert.Contains("P0023 ビール 350ml 缶 × 24", pending);

        // 原本は、保存した書類(注文書)になった。取引の年月日は注文書の日付、金額は受注の明細の金額の合計(税抜。4,296円 + 2,700円 + 4,752円)、
        // 取引先は得意先の名前。版1のファイルを開くと、取り込んだ PDF と同じハッシュ
        await page.GotoAsync($"{fixture.OfficeUrl}/order-intake/{intakeId}");
        await page.GetByTestId("intake-document-link").ClickAsync();
        await page.Heading($"保存した書類 {PdfName}").WaitForAsync();
        Assert.Equal("注文書", await page.GetByTestId("document-type").InnerTextAsync());
        Assert.Equal("2027/01/04", await page.GetByTestId("transaction-date").InnerTextAsync());
        Assert.Equal("11,748円", await page.GetByTestId("amount").InnerTextAsync());
        Assert.Equal("みなも東町ストア", await page.GetByTestId("counterparty").InnerTextAsync());
        var version = Assert.Single(await page.GetByTestId("version-row").AllAsync());
        Assert.Equal(pdfSha256, await version.GetByTestId("version-sha256").InnerTextAsync());
        Assert.Equal("事務(見本)", await version.GetByTestId("version-stored-by").InnerTextAsync());
        var stored = await page.Context.APIRequest.GetAsync(
            $"{fixture.OfficeUrl}/{await version.GetByTestId("open-file").GetAttributeAsync("href")}");
        Assert.Equal(200, stored.Status);
        Assert.Equal("application/pdf", stored.Headers["content-type"]);
        Assert.Equal("frame-ancestors 'self'", stored.Headers["content-security-policy"]);
        Assert.Equal(pdfSha256, Convert.ToHexStringLower(SHA256.HashData(await stored.BodyAsync())));

        // 同じ注文書を、もう一度(PNG で)取り込むと、2行目の候補は、確定で覚えた呼び名の表から「P0002 麦茶 2L」になる。
        // ほかの行は、読み取り役の候補のまま。原本は、画像なので img で出す(確定はしない)
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        var pngIntakeId = await page.ReadOrderDocumentAsync(new FilePayload { Name = PngName, MimeType = "image/png", Buffer = png });
        Assert.Equal("読み取り済み", await page.GetByTestId("intake-status").InnerTextAsync());
        Assert.Equal(
            [
                new DraftLine("1行目", "お茶 500ペット", "P0001 緑茶 500ml", "読み取り役", "軽減税率", "ケース", "2", "89.5円"),
                new DraftLine("2行目", "麦茶 2リットル", "P0002 麦茶 2L", "呼び名の表", "軽減税率", "ケース", "3", "150円"),
                new DraftLine("3行目", "缶ビール 350", "P0023 ビール 350ml 缶", "読み取り役", "標準税率", "ケース", "1", "198円"),
            ],
            await DraftLinesAsync(page));
        var image = page.GetByTestId("original-image");
        Assert.Equal($"order-intake/{pngIntakeId}/file", await image.GetAttributeAsync("src"));
        await page.WaitForFunctionAsync(
            "() => { const image = document.querySelector('[data-testid=original-image]'); return image.complete && image.naturalWidth > 0; }");
        Assert.Equal(0, await page.GetByTestId("original-frame").CountAsync());

        // 知らないファイル(見本の読み取り役の答えに無い PNG)は、「読めませんでした」の下書きになる:得意先も明細も空で、
        // 注文書の日付は取り込んだ日(今日)。原本を見ながら、手で入れる
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        await page.ReadOrderDocumentAsync(new FilePayload { Name = UnknownName, MimeType = "image/png", Buffer = UnknownPng });
        Assert.Equal([UnreadableMessage], await page.GetByTestId("unreadable-part").AllInnerTextsAsync());
        Assert.Equal("見本の読み取り役", await page.GetByTestId("reader-name").InnerTextAsync());
        Assert.Equal("(選んでください)", await page.GetByLabel("得意先").SelectedOptionAsync());
        Assert.Equal("—", await page.GetByTestId("customer-written-name").InnerTextAsync());
        Assert.Equal("2027-01-04", await page.GetByLabel("注文書の日付").InputValueAsync());
        Assert.Equal("", await page.GetByLabel("希望の納期").InputValueAsync());
        Assert.Equal(0, await page.GetByTestId("intake-line").CountAsync());

        // 監査の記録:取り込み(作成)と確定は、ファイル名を対象の番号にして残る。確定には、直した所が入る
        var records = await fixture.AuditRecordsOfAsync(PdfName);
        Assert.Equal(["Create", "Confirm"], records.Select(record => record.Action));
        Assert.All(records, record => Assert.Equal("事務(見本)", record.ActorName));
        using (var confirmed = JsonDocument.Parse(records[1].After!))
        {
            Assert.Equal("Confirmed", confirmed.RootElement.GetProperty("Status").GetString());
            var recorded = Assert.Single(confirmed.RootElement.GetProperty("Amendments").EnumerateArray().ToList());
            Assert.Equal("Product", recorded.GetProperty("Kind").GetString());
            Assert.Equal(2, recorded.GetProperty("LineNumber").GetInt32());
            Assert.Equal("P0011 ほうじ茶 2L", recorded.GetProperty("Before").GetString());
            Assert.Equal("P0002 麦茶 2L", recorded.GetProperty("After").GetString());
        }

        Assert.Equal(["Create"], (await fixture.AuditRecordsOfAsync(PngName)).Select(record => record.Action));

        // 呼び名の表を覚えたこと(マスタの変更)も、得意先のコードを対象の番号にして残る(書き方 → 確定した商品)
        var alias = Assert.Single(
            await fixture.AuditRecordsOfAsync("C0001"),
            record => record.After?.Contains("麦茶 2リットル", StringComparison.Ordinal) == true);
        Assert.Equal("Create", alias.Action);
        Assert.Equal("事務(見本)", alias.ActorName);
        using var learned = JsonDocument.Parse(alias.After!);
        Assert.Equal("麦茶 2リットル", learned.RootElement.GetProperty("WrittenName").GetString());
        Assert.Equal(barleyTeaId, learned.RootElement.GetProperty("ProductId").GetGuid());
    });

    /// <summary>
    /// 原本を開く口:中身はそのまま(ブラウザの中で開く)。種類を推し量らせない・手元に残させない。この画面の中(同じアプリ)にだけ出せる CSP。
    /// ファイル名は filename* で渡す。
    /// </summary>
    private async Task AssertOriginalAsync(IPage page, Guid intakeId, string contentType, string fileName, byte[] content)
    {
        var opened = await page.Context.APIRequest.GetAsync($"{fixture.OfficeUrl}/order-intake/{intakeId}/file");
        Assert.Equal(200, opened.Status);
        Assert.Equal(contentType, opened.Headers["content-type"]);
        Assert.Equal("frame-ancestors 'self'", opened.Headers["content-security-policy"]);
        Assert.Equal("nosniff", opened.Headers["x-content-type-options"]);
        Assert.Equal("no-store", opened.Headers["cache-control"]);
        Assert.Equal($"inline; filename*=UTF-8''{fileName}", opened.Headers["content-disposition"]);
        Assert.Equal(content, await opened.BodyAsync());
    }

    /// <summary>下書きの明細の行(画面に出たまま。商品と単位は、選ばれている選び肢の文字。数量は、欄の値)。</summary>
    private static async Task<IReadOnlyList<DraftLine>> DraftLinesAsync(IPage page)
    {
        var lines = new List<DraftLine>();
        foreach (var line in await page.GetByTestId("intake-line").AllAsync())
        {
            lines.Add(new DraftLine(
                await line.GetByTestId("line-number").InnerTextAsync(),
                await line.GetByTestId("line-written-name").InnerTextAsync(),
                await line.GetByLabel("商品").SelectedOptionAsync(),
                await line.GetByTestId("line-source").InnerTextAsync(),
                await line.GetByTestId("line-tax-category").InnerTextAsync(),
                await line.GetByLabel("単位").SelectedOptionAsync(),
                await line.GetByLabel("数量").InputValueAsync(),
                await line.GetByTestId("line-unit-price").InnerTextAsync()));
        }

        return lines;
    }

    private static string Normalize(string text) => Whitespace().Replace(text, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^確定しました。受注 (?<number>SO-2701-\d{4}) を作り、原本を保存した書類にしました。")]
    private static partial Regex ConfirmedNotice();

    /// <summary>下書きの明細の1行(行・得意先の書き方・商品・出どころ・税率の区分・単位・数量・単価)。</summary>
    private sealed record DraftLine(
        string LineNumber,
        string WrittenName,
        string Product,
        string Source,
        string TaxCategory,
        string Unit,
        string Quantity,
        string UnitPrice);
}
