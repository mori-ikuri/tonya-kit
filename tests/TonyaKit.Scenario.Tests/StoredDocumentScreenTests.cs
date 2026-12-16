using System.Text;
using Microsoft.Playwright;
using TonyaKit.Application.Documents;
using TonyaKit.Domain.Documents;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 保存した書類の画面のうち、受け取った書類(注文書)で確かめるもの(期1-4の手順5)。ファイルを開く口の、中身の種類ごとの返し方と、
/// 差し替えの欄の出し分け・差し替え・ぶつかり・ファイルの選び直し。画面から注文書が入る入口(注文書の取り込み。手順8)は、PDF と画像しか受け取らず、
/// 確定するまで保存した書類にならないので、ここでは、書類を、書類の保存のユースケースで置く(<see cref="ScenarioFixture.StoreDocumentAsync"/>。
/// HTML・文字・SVG の返し方も確かめるため)。取り込みから入った注文書の差し替えの履歴は、S18 の後半で確かめる。
/// 書類の取引の年月日は、ほかの筋書きが使っていない 2027年5月、取引先は、ほかの筋書きが探さない「みなも北町マート」。
/// 時計は決めない(本物の時計のまま)。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class StoredDocumentScreenTests(ScenarioFixture fixture)
{
    private const string Counterparty = "みなも北町マート";

    /// <summary>HTML を開くときの CSP(スクリプトも外の読み込みも動かさない。請求書の写しを開く口と同じ)。</summary>
    private const string HtmlContentSecurityPolicy =
        "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    /// <summary>
    /// PDF と画像を開くときの CSP(よそのサイトの画面の枠の中には出させない。注文書の取り込みの原本を開く口と同じ)。
    /// 中身の読み込みは止めない(ブラウザの PDF の表示を止めないため)。
    /// </summary>
    private const string FramedContentSecurityPolicy = "frame-ancestors 'self'";

    /// <summary>1×1 の白い PNG の画像(このテストのために作ったもの)。</summary>
    private static readonly byte[] Png =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x01,
        0x00, 0x00, 0x00, 0x01, 0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53, 0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41,
        0x54, 0x78, 0xDA, 0x63, 0xF8, 0xFF, 0xFF, 0x3F, 0x00, 0x05, 0xFE, 0x02, 0xFE, 0x33, 0x12, 0x95, 0x14, 0x00, 0x00, 0x00,
        0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
    ];

    /// <summary>
    /// JPEG の頭の印(FF D8 FF E0 と JFIF)で始まり、終わりの印(FF D9)で終わる中身(このテストのために作ったもの。絵は入っていない。
    /// 開く口の返し方だけを見るので、ブラウザで絵として出さない)。
    /// </summary>
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0xFF, 0xD9];

    [Fact(DisplayName = "保存した書類のファイルを開く口:PDF・JPEG・HTML はそのまま開き、PDF と JPEG には、よそのサイトの画面の枠の中に出させない CSP(frame-ancestors 'self')が、HTML には書類の種類によらず、スクリプトも外の読み込みも動かさない CSP が付く(スクリプトは動かない)。許していない種類(文字・SVG)は application/octet-stream の添付になる。どれも nosniff・no-store。無い書類・無い版は 404、ログインしていなければログインへ")]
    public async Task File_endpoint_returns_files_by_content_type()
    {
        var pdf = Pdf("注文書(見本)");
        var pdfId = await StoreAsync("注文書(見本).pdf", "application/pdf", pdf);
        var jpegId = await StoreAsync("注文書(見本).jpg", "image/jpeg", Jpeg);
        var htmlId = await StoreAsync(
            "注文書(見本).html",
            "text/html; charset=utf-8",
            Encoding.UTF8.GetBytes(
                "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>注文書(見本)</title></head>"
                + "<body><p>注文書</p><script>document.title = 'スクリプトが動いた';</script></body></html>"));
        var textId = await StoreAsync("注文書の控え.txt", "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("注文書の控え(見本)"));
        var svgId = await StoreAsync(
            "注文書の図.svg",
            "image/svg+xml",
            Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"));

        await fixture.RunAsync("保存した書類のファイルを開く口", async (office, stranger) =>
        {
            await office.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);

            // PDF:そのまま開く(inline)。ファイル名は、日本語でも filename* で渡す。
            // よそのサイトの画面の枠の中には出させない(frame-ancestors 'self'。中身の読み込みは止めない)
            var opened = await GetAsync(office, pdfId, 1);
            Assert.Equal(200, opened.Status);
            Assert.Equal("application/pdf", opened.Headers["content-type"]);
            Assert.Equal(FramedContentSecurityPolicy, opened.Headers["content-security-policy"]);
            AssertNoSniffAndNoStore(opened);
            Assert.Equal(("inline", "注文書(見本).pdf"), Disposition(opened));
            Assert.Equal(pdf, await opened.BodyAsync());

            // JPEG:PDF と同じく、そのまま開き、よそのサイトの画面の枠の中には出させない CSP が付く
            // (PNG は、差し替えの筋書きで確かめる。ブラウザの中で開く種類の、どれにも付くことを見る)
            opened = await GetAsync(office, jpegId, 1);
            Assert.Equal(200, opened.Status);
            Assert.Equal("image/jpeg", opened.Headers["content-type"]);
            Assert.Equal(FramedContentSecurityPolicy, opened.Headers["content-security-policy"]);
            AssertNoSniffAndNoStore(opened);
            Assert.Equal(("inline", "注文書(見本).jpg"), Disposition(opened));
            Assert.Equal(Jpeg, await opened.BodyAsync());

            // HTML:受け取った書類(注文書)でも、自社の写しと同じ CSP を付けて開く。ブラウザで開いても、スクリプトは動かない
            opened = await GetAsync(office, htmlId, 1);
            Assert.Equal("text/html; charset=utf-8", opened.Headers["content-type"]);
            Assert.Equal(HtmlContentSecurityPolicy, opened.Headers["content-security-policy"]);
            AssertNoSniffAndNoStore(opened);
            Assert.Equal(("inline", "注文書(見本).html"), Disposition(opened));
            await office.GotoAsync($"{fixture.OfficeUrl}/{FilePath(htmlId, 1)}");
            Assert.Equal("注文書(見本)", await office.TitleAsync());
            Assert.Equal("注文書", await office.Locator("p").InnerTextAsync());

            // 許していない種類(文字・SVG):中身の種類は application/octet-stream にし、添付(attachment)で返す(ブラウザの中では開かない)
            foreach (var (id, fileName, content) in new[]
            {
                (textId, "注文書の控え.txt", "注文書の控え(見本)"),
                (svgId, "注文書の図.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"),
            })
            {
                opened = await GetAsync(office, id, 1);
                Assert.Equal(200, opened.Status);
                Assert.Equal("application/octet-stream", opened.Headers["content-type"]);
                Assert.False(opened.Headers.ContainsKey("content-security-policy"));
                AssertNoSniffAndNoStore(opened);
                Assert.Equal(("attachment", fileName), Disposition(opened));
                Assert.Equal(content, await opened.TextAsync());
            }

            // 無い版・無い書類は 404
            Assert.Equal(404, (await GetAsync(office, pdfId, 2)).Status);
            Assert.Equal(404, (await GetAsync(office, Guid.NewGuid(), 1)).Status);

            // ログインしていなければ、中身を返さずに、ログインの画面へ回す
            var refused = await stranger.Context.APIRequest.GetAsync(
                $"{fixture.OfficeUrl}/{FilePath(pdfId, 1)}", new() { MaxRedirects = 0 });
            Assert.Equal(302, refused.Status);
            Assert.Contains("/login", refused.Headers["location"], StringComparison.Ordinal);
        });
    }

    [Fact(DisplayName = "受け取った書類(注文書)の差し替え:事務には欄が無く一言が出る。管理者には欄が出て、今の版の値が入っている。PDF でも画像でもないファイル(名前と種類を画像と偽った HTML)は断られる。差し替えると、同じ画面に版2と理由が出る。開いたあとに、ほかの人が差し替えていたら、ぶつかったと出る")]
    public async Task Order_document_can_be_replaced_by_admin()
    {
        var first = Pdf("注文書 5/10(見本)");
        var documentId = await fixture.StoreDocumentAsync(new StoredDocumentUpload(
            StoredDocumentType.OrderDocument, new DateOnly(2027, 5, 10), 54_000m, Counterparty, "chumonsho-0510.pdf", "application/pdf", first));
        var documentPath = $"{fixture.OfficeUrl}/documents/{documentId}";

        await fixture.RunAsync("保存した書類の差し替え", async (page, other) =>
        {
            // 事務には、差し替えの欄を出さず、だれができるかを一言出す
            await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
            await page.GotoAsync(documentPath);
            // (画面は、書類を読み終えてから全部を一度に出す。見出しを待ってあれば、欄の有る無しも決まっている)
            await page.Heading("保存した書類 chumonsho-0510.pdf").WaitForAsync();
            Assert.Equal("注文書", await page.GetByTestId("document-type").InnerTextAsync());
            Assert.Equal(0, await page.GetByTestId("replace-form").CountAsync());
            Assert.Equal(0, await page.Locator("input[type=file]").CountAsync());
            Assert.Equal(0, await page.GetByTestId("own-copy-note").CountAsync());
            Assert.Equal("差し替えは、経理と管理者だけができます。", await page.GetByTestId("replace-not-allowed").InnerTextAsync());

            // 管理者には、差し替えの欄が出る。取引の年月日・金額・取引先は、今の版の値。開いたときの版は1
            await page.SignOutAsync();
            await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Admin);
            await page.GotoAsync(documentPath);
            await page.GetByTestId("replace-form").WaitForAsync();
            Assert.Equal("2027-05-10", await page.GetByLabel("取引の年月日", new() { Exact = true }).InputValueAsync());
            Assert.Equal("54000", await page.GetByLabel("金額(円)").InputValueAsync());
            Assert.Equal(Counterparty, await page.GetByLabel("取引先", new() { Exact = true }).InputValueAsync());
            Assert.Equal("", await page.GetByLabel("差し替えの理由(1行)").InputValueAsync());
            Assert.Equal("200", await page.GetByLabel("差し替えの理由(1行)").GetAttributeAsync("maxlength"));
            Assert.Equal("1", await page.GetByTestId("expected-version").InnerTextAsync());

            // もう1人の管理者も、同じ書類(版1)を開いておく
            await other.SignInAsync(fixture.OfficeUrl, SampleAccounts.Admin);
            await other.GotoAsync(documentPath);
            await other.GetByTestId("replace-form").WaitForAsync();

            // 名前と種類を画像と偽った HTML は、中身で見分けて断る。版は増えない
            await ChooseFileAsync(page, "scan.png", "image/png", Encoding.UTF8.GetBytes("<html><body><script>alert(1)</script></body></html>"));
            await page.GetByLabel("差し替えの理由(1行)").FillAsync("得意先から、数量を直した注文書が届いたため");
            await page.GetByRole(AriaRole.Button, new() { Name = "差し替える" }).ClickAsync();
            Assert.Equal("PDFか画像(PNG・JPEG)を選んでください。", await page.GetByTestId("error").InnerTextAsync());
            Assert.Equal(1, await page.GetByTestId("version-row").CountAsync());

            // 画像(PNG)で差し替える。取引の年月日と金額も直す。同じ画面に、版2と理由が出る(版1も、そのまま残る)
            await ChooseFileAsync(page, "chumonsho-0512.png", "image/png", Png);
            await page.GetByLabel("取引の年月日", new() { Exact = true }).FillAsync("2027-05-12");
            await page.GetByLabel("金額(円)").FillAsync("55000");
            await page.GetByRole(AriaRole.Button, new() { Name = "差し替える" }).ClickAsync();
            Assert.Equal("差し替えました(版2)。", await page.GetByTestId("notice").InnerTextAsync());
            Assert.Equal(0, await page.GetByTestId("error").CountAsync());
            Assert.Equal("2", await page.GetByTestId("latest-version").InnerTextAsync());
            Assert.Equal("2027/05/12", await page.GetByTestId("transaction-date").InnerTextAsync());
            Assert.Equal("55,000円", await page.GetByTestId("amount").InnerTextAsync());
            var versions = page.GetByTestId("version-row");
            Assert.Equal(["1", "2"], await versions.GetByTestId("version-number").AllInnerTextsAsync());
            Assert.Equal(["2027/05/10", "2027/05/12"], await versions.GetByTestId("version-transaction-date").AllInnerTextsAsync());
            Assert.Equal(["54,000円", "55,000円"], await versions.GetByTestId("version-amount").AllInnerTextsAsync());
            Assert.Equal(["chumonsho-0510.pdf", "chumonsho-0512.png"], await versions.GetByTestId("version-file-name").AllInnerTextsAsync());
            Assert.Equal(["事務(見本)", "管理者(見本)"], await versions.GetByTestId("version-stored-by").AllInnerTextsAsync());
            Assert.Equal(
                ["—", "得意先から、数量を直した注文書が届いたため"],
                await versions.GetByTestId("version-reason").AllInnerTextsAsync());

            // 差し替えの欄は、新しい版の値に戻る(理由は空)。開いたときの版は2
            Assert.Equal("2", await page.GetByTestId("expected-version").InnerTextAsync());
            Assert.Equal("55000", await page.GetByLabel("金額(円)").InputValueAsync());
            Assert.Equal("", await page.GetByLabel("差し替えの理由(1行)").InputValueAsync());

            // 版2のファイルは、中身で決めた種類(PNG)で開く。版1(PDF)も、そのまま開ける。
            // 画像にも PDF にも、よそのサイトの画面の枠の中には出させない CSP が付く
            var opened = await GetAsync(page, documentId, 2);
            Assert.Equal("image/png", opened.Headers["content-type"]);
            Assert.Equal(FramedContentSecurityPolicy, opened.Headers["content-security-policy"]);
            AssertNoSniffAndNoStore(opened);
            Assert.Equal(("inline", "chumonsho-0512.png"), Disposition(opened));
            Assert.Equal(Png, await opened.BodyAsync());
            opened = await GetAsync(page, documentId, 1);
            Assert.Equal("application/pdf", opened.Headers["content-type"]);
            Assert.Equal(FramedContentSecurityPolicy, opened.Headers["content-security-policy"]);
            Assert.Equal(first, await opened.BodyAsync());

            // 版1を開いたままの、もう1人の管理者が差し替えると、ぶつかったと出て、何も足さない。読み込み直すと、版2が出る
            await ChooseFileAsync(other, "chumonsho-0513.pdf", "application/pdf", Pdf("注文書 5/13(見本)"));
            await other.GetByLabel("差し替えの理由(1行)").FillAsync("得意先から、もう一度直した注文書が届いたため");
            await other.GetByRole(AriaRole.Button, new() { Name = "差し替える" }).ClickAsync();
            Assert.Equal(
                "ほかの人が先に更新しました。画面を読み込み直して、もう一度試してください。",
                await other.GetByTestId("error").InnerTextAsync());
            await other.ReloadAsync();
            await other.GetByTestId("replace-form").WaitForAsync();
            Assert.Equal(["1", "2"], await other.GetByTestId("version-row").GetByTestId("version-number").AllInnerTextsAsync());
            Assert.Equal("2", await other.GetByTestId("expected-version").InnerTextAsync());
        });
    }

    [Fact(DisplayName = "差し替えの欄で、大きいファイルを選び、読み終わる前に小さいファイルに選び直すと、前のファイルの読み込みがあとから終わっても、選び直したファイルが残り、それで差し替える。ファイルを選んで、読み終わるのを待たずに「差し替える」を押しても、読み終わるのを待って、選んだファイルで差し替える。大きすぎるファイルを選んで押すと、大きすぎることを出して、差し替えない")]
    public async Task Replacement_uses_the_file_chosen_last()
    {
        var documentId = await fixture.StoreDocumentAsync(new StoredDocumentUpload(
            StoredDocumentType.OrderDocument, new DateOnly(2027, 5, 20), 21_600m, Counterparty, "chumonsho-0520.pdf", "application/pdf",
            Pdf("注文書 5/20(見本)")));

        await fixture.RunAsync("差し替えのファイルの選び直し", async page =>
        {
            await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Admin);
            await page.GotoAsync($"{fixture.OfficeUrl}/documents/{documentId}");
            await page.GetByTestId("replace-form").WaitForAsync();
            var fileInput = page.GetByTestId("replace-file");
            var reading = page.GetByTestId("replace-file-reading");
            var replace = page.GetByRole(AriaRole.Button, new() { Name = "差し替える" });
            var reason = page.GetByLabel("差し替えの理由(1行)");

            // 大きいファイル(16MB)を選び、読み始めたら(「読み込んでいます」が出たら)、読み終わる前に、小さいファイル(PNG)に選び直す。
            // 前のファイルの読み込みも終わる(「読み込んでいます」が消える)まで待ってから見ても、選び直したファイルが残っている
            var large = LargePdf(16 * 1024 * 1024);
            await fileInput.SetInputFilesAsync(new FilePayload { Name = "chumonsho-0520-scan.pdf", MimeType = "application/pdf", Buffer = large });
            await reading.WaitForAsync();
            await fileInput.SetInputFilesAsync(new FilePayload { Name = "chumonsho-0520.png", MimeType = "image/png", Buffer = Png });
            await page.GetByTestId("replace-file-info").Filter(new() { HasText = "chumonsho-0520.png" }).WaitForAsync();
            await reading.WaitForAsync(new() { State = WaitForSelectorState.Detached });
            Assert.Equal("chumonsho-0520.png(69バイト)", await page.GetByTestId("replace-file-info").InnerTextAsync());

            // 差し替えると、版2は、選び直した小さいファイル
            await reason.FillAsync("得意先から、ファックスの注文書を画像で送り直してもらったため");
            await replace.ClickAsync();
            Assert.Equal("差し替えました(版2)。", await page.GetByTestId("notice").InnerTextAsync());
            var versions = page.GetByTestId("version-row");
            Assert.Equal(["chumonsho-0520.pdf", "chumonsho-0520.png"], await versions.GetByTestId("version-file-name").AllInnerTextsAsync());
            Assert.Equal(Png, await (await GetAsync(page, documentId, 2)).BodyAsync());

            // ファイルを選んで、読み終わるのを待たずに押しても、読み終わるのを待ってから、選んだファイルで差し替える
            await reason.FillAsync("得意先から、読みやすい注文書(PDF)を送り直してもらったため");
            await fileInput.SetInputFilesAsync(new FilePayload { Name = "chumonsho-0520-resend.pdf", MimeType = "application/pdf", Buffer = large });
            await replace.ClickAsync();
            await page.Locator("[data-testid=error], [data-testid=notice]:has-text('版3')").First.WaitForAsync();
            Assert.Equal(0, await page.GetByTestId("error").CountAsync());
            Assert.Equal("差し替えました(版3)。", await page.GetByTestId("notice").InnerTextAsync());
            Assert.Equal(
                ["chumonsho-0520.pdf", "chumonsho-0520.png", "chumonsho-0520-resend.pdf"],
                await versions.GetByTestId("version-file-name").AllInnerTextsAsync());
            Assert.Equal("16,777,216バイト", await versions.Nth(2).GetByTestId("version-size").InnerTextAsync());
            Assert.Equal(large, await (await GetAsync(page, documentId, 3)).BodyAsync());

            // 大きすぎるファイル(20MB を1バイト超える)は、選ぶと知らせる。そのまま押しても、大きすぎることを出し(ほかの理由に変えない)、差し替えない。
            // (押すと、前の知らせ(版3)が消える。消えたら、押したことが画面に届いている)
            await reason.FillAsync("得意先から、もう一度直した注文書が届いたため");
            await fileInput.SetInputFilesAsync(new FilePayload
            {
                Name = "chumonsho-0520-huge.pdf",
                MimeType = "application/pdf",
                Buffer = LargePdf(StoredDocumentVersion.MaxContentLength + 1),
            });
            Assert.Equal("ファイルが大きすぎます(20MBまで)。", await page.GetByTestId("error").InnerTextAsync());
            await replace.ClickAsync();
            await page.GetByTestId("notice").WaitForAsync(new() { State = WaitForSelectorState.Detached });
            Assert.Equal("ファイルが大きすぎます(20MBまで)。", await page.GetByTestId("error").InnerTextAsync());
            Assert.Equal(3, await versions.CountAsync());
            Assert.Equal("3", await page.GetByTestId("latest-version").InnerTextAsync());
        });
    }

    private Task<Guid> StoreAsync(string fileName, string contentType, byte[] content) =>
        fixture.StoreDocumentAsync(new StoredDocumentUpload(
            StoredDocumentType.OrderDocument, new DateOnly(2027, 5, 6), 32_400m, Counterparty, fileName, contentType, content));

    /// <summary>差し替えの欄で、ファイルを選ぶ(名前と、ブラウザが言う種類も渡す)。読み終わって、選んだファイルの名前が出るまで待つ。</summary>
    private static async Task ChooseFileAsync(IPage page, string fileName, string mimeType, byte[] content)
    {
        await page.GetByTestId("replace-file").SetInputFilesAsync(new FilePayload { Name = fileName, MimeType = mimeType, Buffer = content });
        await page.GetByTestId("replace-file-info").Filter(new() { HasText = fileName }).WaitForAsync();
    }

    private Task<IAPIResponse> GetAsync(IPage page, Guid documentId, int version) =>
        page.Context.APIRequest.GetAsync($"{fixture.OfficeUrl}/{FilePath(documentId, version)}");

    private static string FilePath(Guid documentId, int version) => $"documents/{documentId}/versions/{version}/file";

    private static void AssertNoSniffAndNoStore(IAPIResponse response)
    {
        Assert.Equal("nosniff", response.Headers["x-content-type-options"]);
        Assert.Equal("no-store", response.Headers["cache-control"]);
    }

    /// <summary>Content-Disposition の、開き方(inline か attachment)と、filename* のファイル名(UTF-8 を戻したもの)。</summary>
    private static (string Type, string FileName) Disposition(IAPIResponse response)
    {
        var parts = response.Headers["content-disposition"].Split("; ");
        Assert.Equal(2, parts.Length);
        const string prefix = "filename*=UTF-8''";
        Assert.StartsWith(prefix, parts[1], StringComparison.Ordinal);
        return (parts[0], Uri.UnescapeDataString(parts[1][prefix.Length..]));
    }

    /// <summary>PDF の印(%PDF-)で始まる中身。</summary>
    private static byte[] Pdf(string text) => Encoding.UTF8.GetBytes($"%PDF-1.7\n%{text}\n%%EOF\n");

    /// <summary>PDF の印(%PDF-)で始まる、決まった大きさの中身。</summary>
    private static byte[] LargePdf(int size)
    {
        var head = Encoding.ASCII.GetBytes("%PDF-1.7\n%");
        var tail = Encoding.ASCII.GetBytes("\n%%EOF\n");
        var content = new byte[size];
        Array.Fill(content, (byte)'x');
        head.CopyTo(content, 0);
        tail.CopyTo(content, size - tail.Length);
        return content;
    }
}
