using System.Text;
using Microsoft.Playwright;
using TonyaKit.Application.Documents;
using TonyaKit.Domain.Documents;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 保存した書類のうち、受け取った書類(注文書)で確かめるもの(期1-4の手順5)。ファイルを開く口の、中身の種類ごとの返し方。
/// いまは画面から注文書を保存する入口が無い(手順8の取り込みから入る)ので、
/// 書類は、書類の保存のユースケースで置く(<see cref="ScenarioFixture.StoreDocumentAsync"/>)。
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

    [Fact(DisplayName = "保存した書類のファイルを開く口:PDF・HTML はそのまま開き、HTML には書類の種類によらず CSP が付く(スクリプトは動かない)。許していない種類(文字・SVG)は application/octet-stream の添付になる。どれも nosniff・no-store。無い書類・無い版は 404、ログインしていなければログインへ")]
    public async Task File_endpoint_returns_files_by_content_type()
    {
        var pdf = Pdf("注文書(見本)");
        var pdfId = await StoreAsync("注文書(見本).pdf", "application/pdf", pdf);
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

            // PDF:そのまま開く(inline)。ファイル名は、日本語でも filename* で渡す
            var opened = await GetAsync(office, pdfId, 1);
            Assert.Equal(200, opened.Status);
            Assert.Equal("application/pdf", opened.Headers["content-type"]);
            AssertNoSniffAndNoStore(opened);
            Assert.Equal(("inline", "注文書(見本).pdf"), Disposition(opened));
            Assert.Equal(pdf, await opened.BodyAsync());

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

    private Task<Guid> StoreAsync(string fileName, string contentType, byte[] content) =>
        fixture.StoreDocumentAsync(new StoredDocumentUpload(
            StoredDocumentType.OrderDocument, new DateOnly(2027, 5, 6), 32_400m, Counterparty, fileName, contentType, content));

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
}
