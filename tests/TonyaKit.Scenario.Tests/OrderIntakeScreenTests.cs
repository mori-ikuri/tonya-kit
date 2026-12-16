using System.Text;
using System.Text.Json;
using Microsoft.Playwright;
using TonyaKit.Domain.Documents;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 注文書の取り込みの画面のうち、筋書き(S01・S18)の外で確かめるもの(期1-4の手順8)。
/// 原本を開く口の返し方(中身の種類・CSP・nosniff・no-store・ファイル名、無い取り込み、ログイン)。InputFile の既定の上限(500KB)を超える
/// ファイルも取り込めること。PDF でも画像でもないファイルは断ること。ファイルを選び直したときと、選んですぐ押したときも、選んだファイルを
/// 取り込むこと。得意先を選び直したあとの読み込みの途中に届いた「確定する」では確定しないこと(入金の登録の画面と同じ形)と、
/// 読み込みの間は押せないこと。2人が同じ取り込みを確定すると、あとの人には、ぶつかったと出ること。
/// 得意先を選び直すと、まだ直していない下書きの行だけ、商品の候補を、選び直した得意先の呼び名の表で出し直すこと(期1-4の直し)。
/// 読み込みの途中に続けて選び直しても、あとに選んだ得意先の候補で終わること。
/// 取り込むファイルは、得意先を選び直す筋書きのほかは、どれも見本の読み取り役が読めないもの(得意先も明細も、手で入れる)。
/// 確定する受注は、ほかの筋書きが使っていない得意先(C0008 洋食みなも軒)で、日付は、ほかの筋書きが使っていない 2027年6月。
/// 商品は、在庫の足りるもの(ビール 350ml 缶は、S01 の1ケースを引いても足りる。乾麺 そばは、ほかの筋書きが使っていない)。
/// 出荷しないので、売上も請求書も立たない。選ぶだけの得意先(C0005・C0007)では、何も確定しない。
/// 得意先を選び直す筋書きだけは、見本の注文書(得意先Aの画像)を、S01 と違うファイル名で取り込む(見本の読み取り役は、中身のハッシュで
/// 見分ける。S01 は、取り込みを、ファイル名で探す)。下書きの得意先は得意先A(C0001)だが、確定は C0008 だけでする
/// (C0001 の呼び名の表には、何も覚えさせない。S01 が、C0001 の呼び名の監査の記録を確かめるため)。C0008 の呼び名の表に覚えるのは、
/// この筋書きだけ。商品は、ほかの筋書きが使っていないもの(オレンジジュース 1L・赤ワイン 750ml・カップ麺 しょうゆ味・米みそ 1kg)。
/// 2行目(麦茶 2リットル)の、得意先A の候補は、S01 が先に走ったかどうかで変わるので、選び直す前は確かめず、確定の前に消す。
/// 続けて選び直す所は、同じ筋書きの終わりに置く(C0008 の呼び名の表に覚えさせたあとでないと、C0008 の候補が、下書きの候補と見分けられない。
/// 筋書きは、どの順で走っても通るように作るので、覚えさせる筋書きと、別の筋書きには分けない)。そこでは、はじめに出た明細を書き留めて比べ、確定はしない。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class OrderIntakeScreenTests(ScenarioFixture fixture)
{
    /// <summary>見本の読み取り役が、知らないファイルに返す、読めなかった所。</summary>
    private const string UnreadableMessage = "見本の読み取り役では、この書類を読めませんでした。原本を見ながら、手で入力してください。";

    /// <summary>得意先を選び直して、まだ直していない行の商品の候補を出し直したときの一言。</summary>
    private const string CandidatesRederived =
        "得意先を選び直したので、まだ直していない行の商品の候補を、この得意先の呼び名の表で出し直しました。原本と見比べて、明細を見直してください。";

    /// <summary>
    /// 見本の注文書の画像(得意先A・2027年1月4日付。明細は、お茶 500ペット 2ケース・麦茶 2リットル 3ケース・缶ビール 350 1ケース)。
    /// 見本の読み取り役は、中身のハッシュで見分けて、下書きを返す(ファイル名は見ない)。
    /// </summary>
    private static readonly string SampleOrderPng = Path.Combine(
        RepositoryLayout.Root, "src", "TonyaKit.Infrastructure", "SampleData", "OrderDocuments", "order-customer-a-2027-01-04.png");

    /// <summary>1×1 の白い PNG の画像(このテストのために作ったもの。見本の読み取り役の答えには無い)。</summary>
    private static readonly byte[] Png =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x01,
        0x00, 0x00, 0x00, 0x01, 0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53, 0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41,
        0x54, 0x78, 0xDA, 0x63, 0xF8, 0xFF, 0xFF, 0x3F, 0x00, 0x05, 0xFE, 0x02, 0xFE, 0x33, 0x12, 0x95, 0x14, 0x00, 0x00, 0x00,
        0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
    ];

    [Fact(DisplayName = "注文書の取り込みの原本を開く口:画像は img で画面の中に出る。中身は取り込んだ種類のまま返し、同じアプリの画面の中にだけ出せる CSP・nosniff・no-store が付き、ファイル名は filename* で渡す。無い取り込みは 404、ログインしていなければログインへ")]
    public Task Original_file_endpoint_returns_the_file_with_safe_headers() => fixture.RunAsync("order-intake-file", async (office, stranger) =>
    {
        const string fileName = "注文書(見本).png";
        await office.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await office.OpenOrderIntakeAsync(fixture.OfficeUrl);
        var intakeId = await office.ReadOrderDocumentAsync(new FilePayload { Name = fileName, MimeType = "image/png", Buffer = Png });
        var path = $"order-intake/{intakeId}/file";

        // 画面の中の原本(img)は、開く口から読めている。別の画面で開くリンクも、同じ口
        var image = office.GetByTestId("original-image");
        Assert.Equal(path, await image.GetAttributeAsync("src"));
        await office.WaitForFunctionAsync(
            "() => { const image = document.querySelector('[data-testid=original-image]'); return image.complete && image.naturalWidth > 0; }");
        var link = office.GetByTestId("open-original");
        Assert.Equal(path, await link.GetAttributeAsync("href"));
        Assert.Equal("_blank", await link.GetAttributeAsync("target"));

        // 開く口:中身は取り込んだもの(種類は、中身で決めた PNG)
        var opened = await office.Context.APIRequest.GetAsync($"{fixture.OfficeUrl}/{path}");
        Assert.Equal(200, opened.Status);
        Assert.Equal("image/png", opened.Headers["content-type"]);
        Assert.Equal("frame-ancestors 'self'", opened.Headers["content-security-policy"]);
        Assert.Equal("nosniff", opened.Headers["x-content-type-options"]);
        Assert.Equal("no-store", opened.Headers["cache-control"]);
        Assert.Equal(("inline", fileName), Disposition(opened));
        Assert.Equal(Png, await opened.BodyAsync());

        // 無い取り込みは 404
        Assert.Equal(404, (await office.Context.APIRequest.GetAsync($"{fixture.OfficeUrl}/order-intake/{Guid.NewGuid()}/file")).Status);

        // ログインしていなければ、中身を返さずに、ログインの画面へ回す
        var refused = await stranger.Context.APIRequest.GetAsync($"{fixture.OfficeUrl}/{path}", new() { MaxRedirects = 0 });
        Assert.Equal(302, refused.Status);
        Assert.Contains("/login", refused.Headers["location"], StringComparison.Ordinal);
    });

    [Fact(DisplayName = "注文書の取り込みの画面で、InputFile の既定の上限(500KB)より大きいファイルも取り込め、一覧に読み取り済みで出る。PDF でも画像でもないファイル(名前と種類を PDF と偽った文字)は、理由を出して断る。ファイルを選ばずに押すと、選ぶよう知らせる")]
    public Task Large_files_are_read_and_unsupported_files_are_refused() => fixture.RunAsync("order-intake-read", async page =>
    {
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);

        // ファイルを選ばずに押すと、選ぶよう知らせる
        await page.GetByTestId("read").ClickAsync();
        Assert.Equal("取り込む注文書のファイルを選んでください。", await page.GetByTestId("error").InnerTextAsync());

        // 名前と種類を PDF と偽った文字は、中身で見分けて断る(取り込まない。画面も移らない)
        await page.GetByTestId("intake-file").SetInputFilesAsync(
            new FilePayload { Name = "chumonsho-text.pdf", MimeType = "application/pdf", Buffer = Encoding.UTF8.GetBytes("注文書(見本)") });
        await page.GetByTestId("intake-file-info").Filter(new() { HasText = "chumonsho-text.pdf" }).WaitForAsync();
        await page.GetByTestId("read").ClickAsync();
        await page.GetByTestId("error").Filter(new() { HasText = "PDFか画像(PNG・JPEG)を選んでください。" }).WaitForAsync();
        Assert.EndsWith("/order-intake", page.Url, StringComparison.Ordinal);
        Assert.Equal(0, await page.GetByTestId("intake-row").Filter(new() { HasText = "chumonsho-text.pdf" }).CountAsync());

        // 600KB の PDF(InputFile の既定の上限より大きい)も取り込める。中身は、そのまま残る
        var large = LargePdf(600 * 1024);
        var intakeId = await page.ReadOrderDocumentAsync(
            new FilePayload { Name = "chumonsho-large.pdf", MimeType = "application/pdf", Buffer = large });
        Assert.Equal([UnreadableMessage], await page.GetByTestId("unreadable-part").AllInnerTextsAsync());
        var opened = await page.Context.APIRequest.GetAsync($"{fixture.OfficeUrl}/order-intake/{intakeId}/file");
        Assert.Equal("application/pdf", opened.Headers["content-type"]);
        Assert.Equal(large, await opened.BodyAsync());

        // 一覧:読み取り済み。得意先(候補)も受注も、まだ無い
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        var row = page.GetByTestId("intake-row").Filter(new() { HasText = "chumonsho-large.pdf" });
        Assert.Equal("読み取り済み", await row.GetByTestId("intake-status").InnerTextAsync());
        Assert.Equal("—", await row.GetByTestId("intake-customer").InnerTextAsync());
        Assert.Equal("—", await row.GetByTestId("intake-order-number").InnerTextAsync());
    });

    [Fact(DisplayName = "注文書の取り込みの画面で、大きいファイルを選び、読み終わる前に小さいファイルに選び直すと、前のファイルの読み込みがあとから終わっても、選び直したファイルが残り、それを取り込む。ファイルを選んで、読み終わるのを待たずに「取り込む」を押しても、読み終わるのを待って、選んだファイルを取り込む。大きすぎるファイルを選んで押すと、大きすぎるという知らせのまま(「ファイルを選んでください」に変えない)、取り込まない")]
    public Task Read_uses_the_file_chosen_last() => fixture.RunAsync("order-intake-reselect", async page =>
    {
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        var fileInput = page.GetByTestId("intake-file");
        var reading = page.GetByTestId("intake-file-reading");
        var read = page.GetByTestId("read");

        // 大きいファイル(16MB)を選び、読み始めたら(「読み込んでいます」が出たら)、読み終わる前に、小さいファイル(PNG)に選び直す。
        // 前のファイルの読み込みも終わる(「読み込んでいます」が消える)まで待ってから見ても、選び直したファイルが残っている
        var large = LargePdf(16 * 1024 * 1024);
        await fileInput.SetInputFilesAsync(new FilePayload { Name = "intake-reselect-scan.pdf", MimeType = "application/pdf", Buffer = large });
        await reading.WaitForAsync();
        await fileInput.SetInputFilesAsync(new FilePayload { Name = "intake-reselect.png", MimeType = "image/png", Buffer = Png });
        await page.GetByTestId("intake-file-info").Filter(new() { HasText = "intake-reselect.png" }).WaitForAsync();
        await reading.WaitForAsync(new() { State = WaitForSelectorState.Detached });
        Assert.Equal("intake-reselect.png(69バイト)", await page.GetByTestId("intake-file-info").InnerTextAsync());

        // 取り込むと、選び直した小さいファイルの取り込みになる(原本も、そのファイル)
        await read.ClickAsync();
        await page.Heading("注文書の取り込み intake-reselect.png").WaitForAsync();
        Assert.Equal(Png, await OriginalOfOpenIntakeAsync(page));

        // ファイルを選んで、読み終わるのを待たずに押しても、読み終わるのを待ってから、選んだファイルを取り込む
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        await fileInput.SetInputFilesAsync(new FilePayload { Name = "intake-pressed-at-once.pdf", MimeType = "application/pdf", Buffer = large });
        await read.ClickAsync();
        await page.Locator("[data-testid=error], h1:has-text('intake-pressed-at-once.pdf')").First.WaitForAsync();
        Assert.Equal(0, await page.GetByTestId("error").CountAsync());
        await page.Heading("注文書の取り込み intake-pressed-at-once.pdf").WaitForAsync();
        Assert.Equal(large, await OriginalOfOpenIntakeAsync(page));

        // 大きすぎるファイル(20MB を1バイト超える)は、選ぶと知らせる。そのまま押しても、知らせを変えず、取り込まない。
        // 押したことが画面に届いたかは、そのあとに選んだファイルの名前が出たことで分かる(画面は、届いた順に扱う)。
        // 知らせの移り変わり(知らせが無いときは空)は、選ぶ前から書き留めておく(押して、同じ知らせのままなら、画面は変わらないため)
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        await page.EvaluateAsync(
            """
            () => {
                const errorText = () => document.querySelector('[data-testid=error]')?.textContent.trim() ?? '';
                window.tonyakitErrors = [errorText()];
                new MutationObserver(() => {
                    if (window.tonyakitErrors.at(-1) !== errorText()) {
                        window.tonyakitErrors.push(errorText());
                    }
                }).observe(document.body, { childList: true, subtree: true, characterData: true });
            }
            """);
        await fileInput.SetInputFilesAsync(new FilePayload
        {
            Name = "intake-huge.pdf",
            MimeType = "application/pdf",
            Buffer = LargePdf(StoredDocumentVersion.MaxContentLength + 1),
        });
        Assert.Equal("ファイルが大きすぎます(20MBまで)。", await page.GetByTestId("error").InnerTextAsync());
        await read.ClickAsync();
        await fileInput.SetInputFilesAsync(new FilePayload { Name = "intake-after-huge.png", MimeType = "image/png", Buffer = Png });
        await page.GetByTestId("intake-file-info").Filter(new() { HasText = "intake-after-huge.png" }).WaitForAsync();
        Assert.Equal(["", "ファイルが大きすぎます(20MBまで)。", ""], await page.EvaluateAsync<string[]>("() => window.tonyakitErrors"));
        Assert.EndsWith("/order-intake", page.Url, StringComparison.Ordinal);
        Assert.Equal(0, await page.GetByTestId("intake-row").Filter(new() { HasText = "intake-huge.pdf" }).CountAsync());
    });

    [Fact(DisplayName = "注文書の取り込みの画面で、得意先を選び直してすぐ「確定する」を押し、ボタンが押せなくなる前に、読み込みの途中のサーバーに届いても、確定せず、選び直した得意先の納品先と単価を出して、確かめて押し直すよう知らせる。押し直すと、その中身で確定する")]
    public Task Press_that_arrives_while_loading_confirms_nothing() => fixture.RunAsync("order-intake-early", async page =>
    {
        fixture.Clock.Set(new DateTimeOffset(2027, 6, 1, 9, 0, 0, TimeSpan.FromHours(9)));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        await page.ReadOrderDocumentAsync(new FilePayload { Name = "intake-early-press.png", MimeType = "image/png", Buffer = Png });

        // はじめに、得意先を選ばずに押すと、理由が出る(何も確定しない)。この知らせは、あとの押し下げがサーバーで扱われたことを見るのに使う
        // (押し下げを扱うと、画面は、まず前の知らせを消してから、読み込みが終わるのを待つ)
        await ConfirmButton(page).ClickAsync();
        Assert.Equal("得意先を選んでください。", await page.GetByTestId("error").InnerTextAsync());

        // 明細を1行(ビール 1ケース)足し、得意先 C0005(ビールの得意先ごとの単価 188円がある)を選んで読み終え、納品先も選ぶ
        // (C0005 の納品先は2つあるので、選ぶまで空)。確定を押せる。知らせは出たまま。
        // 数量は、欄を離れたときに画面に入る(受注の画面と同じ)。あとの押し下げは欄を離れないので、ここで離れておく
        // (押し下げを、読み込みを待たずに送ってしまう作りなら、この中身のまま確定に進む。数量や納品先が空で、すぐに断られることがないように)
        await page.GetByRole(AriaRole.Button, new() { Name = "行を足す" }).ClickAsync();
        var line = page.GetByTestId("intake-line");
        await line.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = "P0023 ビール 350ml 缶" });
        await line.GetByLabel("数量").FillAsync("1");
        await line.GetByLabel("数量").BlurAsync();
        await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = "C0005 居酒屋みなも浜" });
        await line.GetByTestId("line-unit-price").Filter(new() { HasText = "188円" }).WaitForAsync();
        await page.GetByLabel("納品先").SelectOptionAsync(new SelectOptionValue { Label = "本店(〒000-0000 架空県みなも市浜町5-10)" });
        Assert.True(await ConfirmButton(page).IsEnabledAsync());
        Assert.Equal("得意先を選んでください。", await page.GetByTestId("error").InnerTextAsync());

        // 得意先を選び直すのと、確定を押すのを、ブラウザの同じひと続きの処理で行う。押し下げは、ボタンが押せなくなる前
        // (サーバーが読み込みを始めたことが画面に届く前)に送られる(通信の遅い所で、すぐ押したときと同じ)。
        // サーバーは、届いた順に扱う(選び直しで読み込みを始め、DBを待つ間に、押し下げを扱う)が、読み込みは短く、押し下げを扱う前に終わることがある。
        // そこで、読み込みが読む納品先の表に鍵をかけておき、読み込みが鍵を待ち始め、押し下げが前の知らせを消した(読み込みの途中に扱われた)のを
        // 見届けてから、鍵を放す(時間に頼らずに、押し下げを、いつも読み込みの途中に扱わせる)
        await using (var shipTos = await fixture.LockTableAsync("ship_tos"))
        {
            await page.EvaluateAsync(
                """
                customer => {
                    const select = document.getElementById('intake-customer');
                    select.value = [...select.options].find(option => option.text === customer).value;
                    select.dispatchEvent(new Event('change', { bubbles: true }));
                    document.querySelector('[data-testid=confirm]').click();
                }
                """,
                "C0008 洋食みなも軒");
            await shipTos.WaitUntilBlockingAsync();
            await page.GetByTestId("error").WaitForAsync(new() { State = WaitForSelectorState.Detached });
        }

        // 読み込んだあとの中身(C0008 の納品先と単価)は、使う人がまだ見ていないので、確定しない。
        // 同じ画面に、その中身を出して、確かめて押し直すよう知らせる
        await page.Locator("[data-testid=notice], [data-testid=error]").First.WaitForAsync();
        Assert.Equal(0, await page.GetByTestId("notice").CountAsync());
        Assert.Equal(
            "得意先の納品先と単価を読み込んでいる途中だったので、確定していません。納品先と明細を確かめてから、もう一度「確定する」を押してください。",
            await page.GetByTestId("error").InnerTextAsync());
        Assert.Equal("読み取り済み", await page.GetByTestId("intake-status").InnerTextAsync());
        Assert.Equal("C0008 洋食みなも軒", await page.GetByLabel("得意先").SelectedOptionAsync());
        Assert.Equal("本店(〒000-0000 架空県みなも市本町8-6)", await page.GetByLabel("納品先").SelectedOptionAsync());
        Assert.Equal("198円", await line.GetByTestId("line-unit-price").InnerTextAsync());

        // 確かめて押し直すと、その中身で確定する(さきの押し下げは確定していないので、開いたときの版のままで確定できる)
        await ConfirmButton(page).ClickAsync();
        await page.GetByTestId("notice").WaitForAsync();
        Assert.Equal("確定", await page.GetByTestId("intake-status").InnerTextAsync());
        Assert.Equal(
            [("—", "得意先", "—", "C0008 洋食みなも軒"), ("1行目", "行を足した", "—", "P0023 ビール 350ml 缶 1ケース")],
            await page.AmendmentsAsync());

        // 受注は、C0008 の納品先と単価(標準の 198円)で確定した
        await page.GetByTestId("intake-order-link").ClickAsync();
        await page.GetByTestId("order-status").WaitForAsync();
        Assert.Equal("確定", await page.GetByTestId("order-status").InnerTextAsync());
        Assert.Equal("本店", await page.GetByTestId("order-ship-to").InnerTextAsync());
        Assert.Contains("198円", await page.GetByTestId("order-line").InnerTextAsync());
    });

    [Fact(DisplayName = "注文書の取り込みの画面で、得意先を選ぶと、納品先と単価を読み終わるまで、「確定する」を押せない")]
    public Task Confirm_button_is_disabled_while_the_customer_loads() => fixture.RunAsync("order-intake-disabled", async page =>
    {
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        await page.ReadOrderDocumentAsync(new FilePayload { Name = "intake-disabled.png", MimeType = "image/png", Buffer = Png });
        Assert.True(await ConfirmButton(page).IsEnabledAsync());

        // 画面は、得意先を選んだ処理(納品先と単価の読み込み)がその場で終わらなかったときだけ、終わる前に一度描いて、押せない形を出す。
        // 読み込みは短く、DBの返事がもう届いているとその場で終わり、押せない形を一度も出さない(待つものが無いので、それでよい)。
        // 押せなくなったボタンを書き留める形では、そのために時間しだいで落ちた(負荷をかけると、多くの回でその場で終わった)。
        // そこで、読み込みがはじめに読む納品先の表に鍵をかけておき、得意先を選んで、読み込みが鍵を待ち始めたのを見届けてから、
        // 押せない形がブラウザに届くのを待つ(鍵の間は、読み込みが終わらないので、時間に頼らずに、読み込みの途中を見られる)
        await using (var shipTos = await fixture.LockTableAsync("ship_tos"))
        {
            await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = "C0007 みなも南町ストア" });
            await shipTos.WaitUntilBlockingAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "確定する", Exact = true, Disabled = true }).WaitForAsync();
        }

        // 鍵を放すと、読み終わって、納品先が入る。そのときには、また押せる(納品先が入るのと、押せるに戻るのは、同じ描き直し)
        await page.WaitForFunctionAsync("() => !!document.getElementById('intake-ship-to')?.value");
        Assert.True(await ConfirmButton(page).IsEnabledAsync());
    });

    [Fact(DisplayName = "注文書の取り込みの画面で、2人が同じ取り込みを開いて、あとから確定した人には、ぶつかったと出て、何も変わらない。読み込み直すと、確定した取り込みが、読むだけで出る")]
    public Task Second_confirmation_of_the_same_intake_conflicts() => fixture.RunAsync("order-intake-conflict", async (first, second) =>
    {
        fixture.Clock.Set(new DateTimeOffset(2027, 6, 2, 9, 0, 0, TimeSpan.FromHours(9)));
        await first.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await second.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);

        // 1人めが取り込み、2人めも、同じ取り込みの画面を開く。2人とも、得意先と明細を手で入れる
        await first.OpenOrderIntakeAsync(fixture.OfficeUrl);
        await first.ReadOrderDocumentAsync(new FilePayload { Name = "intake-conflict.png", MimeType = "image/png", Buffer = Png });
        await second.GotoAsync(first.Url);
        await second.Heading("注文書の取り込み intake-conflict.png").WaitForAsync();
        foreach (var page in new[] { first, second })
        {
            await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = "C0008 洋食みなも軒" });
            await page.WaitForFunctionAsync("() => !!document.getElementById('intake-ship-to')?.value");
            await page.GetByRole(AriaRole.Button, new() { Name = "行を足す" }).ClickAsync();
            var line = page.GetByTestId("intake-line");
            await line.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = "P0017 乾麺 そば 500g" });
            await line.GetByLabel("数量").FillAsync("1");
            await line.GetByTestId("line-unit-price").Filter(new() { HasText = "248円" }).WaitForAsync();
        }

        // 1人めが確定する
        await ConfirmButton(first).ClickAsync();
        await first.GetByTestId("notice").WaitForAsync();
        var orderNumber = await first.GetByTestId("intake-order-link").InnerTextAsync();

        // 2人めが確定すると、ぶつかったと出て、何も変わらない(受注は1つだけ)
        await ConfirmButton(second).ClickAsync();
        Assert.Equal(
            "ほかの人が先に更新しました。画面を読み込み直して、もう一度試してください。",
            await second.GetByTestId("error").InnerTextAsync());
        Assert.Equal("読み取り済み", await second.GetByTestId("intake-status").InnerTextAsync());

        // 読み込み直すと、1人めの確定が、読むだけで出る
        await second.ReloadAsync();
        await second.GetByTestId("intake-order-link").WaitForAsync();
        Assert.Equal(orderNumber, await second.GetByTestId("intake-order-link").InnerTextAsync());
        Assert.Equal(0, await second.GetByTestId("confirm").CountAsync());
        Assert.Equal(
            [("—", "得意先", "—", "C0008 洋食みなも軒"), ("1行目", "行を足した", "—", "P0017 乾麺 そば 500g 1ケース")],
            await second.AmendmentsAsync());
        await second.OpenOrderIntakeAsync(fixture.OfficeUrl);
        var row = second.GetByTestId("intake-row").Filter(new() { HasText = "intake-conflict.png" });
        Assert.Equal(orderNumber, await row.GetByTestId("intake-order-number").InnerTextAsync());
    });

    [Fact(DisplayName = "注文書の取り込みの画面で、得意先を選び直すと、まだ直していない下書きの行だけ、商品の候補・出どころ・単価が、選び直した得意先の呼び名の表(表に無ければ、読み取り役の候補)で出し直され、見直すよう一言が出る。人が商品を直した行と、手で足した行の商品は変わらず(人が直した行の出どころは、選び直した得意先の候補のものになる)、人が直した数量と単位も変わらない。下書きの得意先に選び戻すと、下書きの候補に戻る。出し直した候補のまま(見直さずに)確定しても、前の得意先の候補を、選び直した得意先の呼び名の表に覚えず、人が直した行だけを覚える。読み込みの途中に続けて選び直すと、前の得意先の候補の読み込みがあとから終わっても、あとに選んだ得意先の候補で終わり、それまで「確定する」を押せない")]
    public Task Reselecting_the_customer_rederives_untouched_lines() => fixture.RunAsync("order-intake-candidates", async page =>
    {
        const string draftCustomer = "C0001 みなも東町ストア";
        const string otherCustomer = "C0008 洋食みなも軒";
        var png = await File.ReadAllBytesAsync(SampleOrderPng);
        fixture.Clock.Set(new DateTimeOffset(2027, 6, 3, 9, 0, 0, TimeSpan.FromHours(9)));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);

        // 前半(C0008 の呼び名の表に、2つ覚えさせる):見本の注文書を取り込む。下書きの得意先は、得意先A。まだ、一言は出ていない
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        await page.ReadOrderDocumentAsync(new FilePayload { Name = "intake-candidates-1.png", MimeType = "image/png", Buffer = png });
        Assert.Equal(draftCustomer, await page.GetByLabel("得意先").SelectedOptionAsync());
        Assert.Equal(new IntakeLine("1行目", "P0001 緑茶 500ml", "読み取り役", "ケース", "2", "89.5円"), await LineAsync(Line(page, "1行目")));
        Assert.Equal(new IntakeLine("3行目", "P0023 ビール 350ml 缶", "読み取り役", "ケース", "1", "198円"), await LineAsync(Line(page, "3行目")));
        Assert.Equal(0, await page.GetByTestId("candidate-notice").CountAsync());

        // 得意先を C0008 に選び直すと、読み終わったところで、一言が出る(納品先・単価・商品の候補は、同じ描き直しで出る)。
        // C0008 の呼び名の表には、まだ何も無いので、3行とも、読み取り役の候補(2行目は、得意先A の呼び名の表にあっても、当てない)
        await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = otherCustomer });
        await page.GetByTestId("candidate-notice").WaitForAsync();
        Assert.Equal(CandidatesRederived, await page.GetByTestId("candidate-notice").InnerTextAsync());
        Assert.Equal("本店(〒000-0000 架空県みなも市本町8-6)", await page.GetByLabel("納品先").SelectedOptionAsync());
        Assert.Equal(
            [
                new IntakeLine("1行目", "P0001 緑茶 500ml", "読み取り役", "ケース", "2", "89.5円"),
                new IntakeLine("2行目", "P0011 ほうじ茶 2L", "読み取り役", "ケース", "3", "168円"),
                new IntakeLine("3行目", "P0023 ビール 350ml 缶", "読み取り役", "ケース", "1", "198円"),
            ],
            await LinesAsync(page));

        // 1行目の商品を「P0014 オレンジジュース 1L」に、3行目の商品を「P0025 赤ワイン 750ml」に、人が直す。
        // 2行目は消し、日付を6月に直して(受注日より前の納期は断られる)、確定する
        var first = Line(page, "1行目");
        await first.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = "P0014 オレンジジュース 1L" });
        await first.GetByTestId("line-unit-price").Filter(new() { HasText = "238円" }).WaitForAsync();
        var orangeJuiceId = Guid.Parse(await first.GetByLabel("商品").InputValueAsync());
        var third = Line(page, "3行目");
        await third.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = "P0025 赤ワイン 750ml" });
        await third.GetByTestId("line-unit-price").Filter(new() { HasText = "980円" }).WaitForAsync();
        var redWineId = Guid.Parse(await third.GetByLabel("商品").InputValueAsync());
        await RemoveLineAsync(page, "2行目");
        await page.GetByLabel("注文書の日付").FillAsync("2027-06-03");
        await page.GetByLabel("希望の納期").FillAsync("2027-06-04");
        await ConfirmSuccessfullyAsync(page);
        Assert.Equal(
            [
                ("—", "得意先", draftCustomer, otherCustomer),
                ("—", "注文書の日付", "2027/01/04", "2027/06/03"),
                ("—", "希望の納期", "2027/01/05", "2027/06/04"),
                ("1行目", "商品", "P0001 緑茶 500ml", "P0014 オレンジジュース 1L"),
                ("2行目", "行を消した", "麦茶 2リットル 3ケース", "—"),
                ("3行目", "商品", "P0023 ビール 350ml 缶", "P0025 赤ワイン 750ml"),
            ],
            await page.AmendmentsAsync());

        // 選び直したあとに人が直した行は、選び直した得意先(C0008)の呼び名の表に覚える(作成の2件)
        var learnedFirst = await fixture.AuditRecordsOfAsync("C0008");
        Assert.Equal(["Create", "Create"], learnedFirst.Select(record => record.Action));
        AssertLearned(learnedFirst, "お茶 500ペット", orangeJuiceId);
        AssertLearned(learnedFirst, "缶ビール 350", redWineId);

        // 後半:同じ注文書を、もう一度取り込む。下書きの得意先は、また得意先A で、1行目と3行目の候補は、読み取り役のもの
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        await page.ReadOrderDocumentAsync(new FilePayload { Name = "intake-candidates-2.png", MimeType = "image/png", Buffer = png });
        Assert.Equal(draftCustomer, await page.GetByLabel("得意先").SelectedOptionAsync());
        Assert.Equal(new IntakeLine("1行目", "P0001 緑茶 500ml", "読み取り役", "ケース", "2", "89.5円"), await LineAsync(first));
        Assert.Equal(new IntakeLine("3行目", "P0023 ビール 350ml 缶", "読み取り役", "ケース", "1", "198円"), await LineAsync(third));
        Assert.Equal(0, await page.GetByTestId("candidate-notice").CountAsync());

        // 得意先を選び直す前に、人が直す。1行目は、商品には触らずに(まだ商品を直していない行のまま)、数量と単位だけを「5・バラ」に直す。
        // 3行目は、商品を「P0020 米みそ 1kg」に、数量を「2」に直す(この行の候補は、得意先A では読み取り役の「P0023 ビール 350ml 缶」、
        // C0008 では、前半で覚えた呼び名の表の「P0025 赤ワイン 750ml」。人が直した行の候補が、得意先で変わる形にしておく)。
        // 行を足して「P0018 カップ麺 しょうゆ味」を1ケース入れる
        var amendedFirst = new IntakeLine("1行目", "P0001 緑茶 500ml", "読み取り役", "バラ", "5", "89.5円");
        await first.GetByLabel("数量").FillAsync("5");
        await first.GetByLabel("数量").BlurAsync();
        await first.GetByLabel("単位").SelectOptionAsync(new SelectOptionValue { Label = "バラ" });
        await third.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = "P0020 米みそ 1kg" });
        await third.GetByTestId("line-unit-price").Filter(new() { HasText = "358円" }).WaitForAsync();
        var misoId = Guid.Parse(await third.GetByLabel("商品").InputValueAsync());
        await third.GetByLabel("数量").FillAsync("2");
        await third.GetByLabel("数量").BlurAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "行を足す" }).ClickAsync();
        var added = Line(page, "足した行");
        await added.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = "P0018 カップ麺 しょうゆ味" });
        await added.GetByLabel("数量").FillAsync("1");
        await added.GetByLabel("数量").BlurAsync();
        await added.GetByTestId("line-unit-price").Filter(new() { HasText = "128円" }).WaitForAsync();
        Assert.Equal(amendedFirst, await LineAsync(first));

        // 得意先を C0008 に選び直すと、一言が出て、まだ直していない行だけ、C0008 で出した候補に変わる:
        // 1行目は、前半で覚えた呼び名の表の「P0014 オレンジジュース 1L」(商品・出どころ・単価が変わる。人が直した数量と単位は、そのまま。
        // 取り込んだときの「2・ケース」に戻らない)。2行目は、表に無いので、読み取り役の候補。
        // 人が直した3行目の商品と数量、手で足した行は、変わらない。3行目の出どころは、C0008 で出した候補(呼び名の表)のものになる
        // (確定が比べる相手と、同じものを見せる。確定に送る候補も、これに合わせる)。単位と数量は、どの行も変わらない
        IntakeLine[] reselected =
        [
            new("1行目", "P0014 オレンジジュース 1L", "呼び名の表", "バラ", "5", "238円"),
            new("2行目", "P0011 ほうじ茶 2L", "読み取り役", "ケース", "3", "168円"),
            new("3行目", "P0020 米みそ 1kg", "呼び名の表", "ケース", "2", "358円"),
            new("足した行", "P0018 カップ麺 しょうゆ味", "手で足した", "ケース", "1", "128円"),
        ];
        await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = otherCustomer });
        await page.GetByTestId("candidate-notice").WaitForAsync();
        Assert.Equal(CandidatesRederived, await page.GetByTestId("candidate-notice").InnerTextAsync());
        Assert.Equal(reselected, await LinesAsync(page));

        // 下書きの得意先(得意先A)に選び戻すと、まだ直していない1行目の商品は、取り込んだときの下書きの候補に戻る(一言は出たまま。
        // 人が直した数量と単位は、そのまま)。人が直した3行目の商品と数量、手で足した行は、変わらない(3行目の出どころは、下書きの候補のものに戻る)。
        // もう一度 C0008 に選び直すと、また C0008 の候補になる
        await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = draftCustomer });
        await first.GetByTestId("line-unit-price").Filter(new() { HasText = "89.5円" }).WaitForAsync();
        Assert.Equal(amendedFirst, await LineAsync(first));
        Assert.Equal(reselected[2] with { Source = "読み取り役" }, await LineAsync(third));
        Assert.Equal(reselected[3], await LineAsync(added));
        Assert.Equal(CandidatesRederived, await page.GetByTestId("candidate-notice").InnerTextAsync());
        await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = otherCustomer });
        await first.GetByTestId("line-unit-price").Filter(new() { HasText = "238円" }).WaitForAsync();
        Assert.Equal(reselected, await LinesAsync(page));

        // 2行目を消し、日付を6月に直して、出し直された1行目の商品には触らずに(見直さずに)確定する。
        // 人が直した3行目の、確定に送る候補が、C0008 のものになっていなければ、ここで「ぶつかった」と断られる
        await RemoveLineAsync(page, "2行目");
        await page.GetByLabel("注文書の日付").FillAsync("2027-06-03");
        await page.GetByLabel("希望の納期").FillAsync("2027-06-04");
        await ConfirmSuccessfullyAsync(page);

        // 直した所は、取り込んだときの下書き(得意先A)と比べたもの。出し直された1行目の商品も、ここに残る
        Assert.Equal(
            [
                ("—", "得意先", draftCustomer, otherCustomer),
                ("—", "注文書の日付", "2027/01/04", "2027/06/03"),
                ("—", "希望の納期", "2027/01/05", "2027/06/04"),
                ("1行目", "商品", "P0001 緑茶 500ml", "P0014 オレンジジュース 1L"),
                ("1行目", "数量", "2ケース", "5バラ"),
                ("2行目", "行を消した", "麦茶 2リットル 3ケース", "—"),
                ("3行目", "商品", "P0023 ビール 350ml 缶", "P0020 米みそ 1kg"),
                ("3行目", "数量", "1ケース", "2ケース"),
                ("4行目", "行を足した", "—", "P0018 カップ麺 しょうゆ味 1ケース"),
            ],
            await page.AmendmentsAsync());

        // 受注には、C0008 で出した候補(1行目。数量は、人が直したバラ5つのまま)と、人が入れた商品が入る(3行目の数量は、人が直した2ケースのまま)
        // (商品・バラの数量・単価。空白は、1つにそろえて比べる)
        await page.GetByTestId("intake-order-link").ClickAsync();
        await page.GetByTestId("order-status").WaitForAsync();
        var orderLines = (await page.GetByTestId("order-line").AllInnerTextsAsync())
            .Select(text => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .ToList();
        Assert.Equal(3, orderLines.Count);
        Assert.StartsWith("P0014 オレンジジュース 1L 5 238円 ", orderLines[0], StringComparison.Ordinal);
        Assert.StartsWith("P0020 米みそ 1kg 16 358円 ", orderLines[1], StringComparison.Ordinal);
        Assert.StartsWith("P0018 カップ麺 しょうゆ味 12 128円 ", orderLines[2], StringComparison.Ordinal);

        // C0008 の呼び名の表の記録は、前半の作成の2件(「お茶 500ペット」と「缶ビール 350」)と、後半の変更の1件だけ。
        // 変更は、後半で人が直した3行目の「缶ビール 350」(前半で覚えた「P0025 赤ワイン 750ml」を、「P0020 米みそ 1kg」に変えた)。
        // 「お茶 500ペット」の変更が無い = 見直さずに確定した1行目で、前の得意先(得意先A)の候補「P0001 緑茶 500ml」を、C0008 の表に覚えていない
        var learned = await fixture.AuditRecordsOfAsync("C0008");
        Assert.Equal(["Create", "Create", "Update"], learned.Select(record => record.Action));
        AssertLearned(learned.Take(2), "お茶 500ペット", orangeJuiceId);
        AssertLearned(learned.Take(2), "缶ビール 350", redWineId);
        AssertLearned(learned.Skip(2), "缶ビール 350", misoId);

        // 下書きの得意先(得意先A)の呼び名の表には、何も覚えていない
        Assert.DoesNotContain(
            await fixture.AuditRecordsOfAsync("C0001"),
            record => record.After?.Contains("お茶 500ペット", StringComparison.Ordinal) == true
                || record.After?.Contains("缶ビール 350", StringComparison.Ordinal) == true);

        // 終わりに(読み込みの途中に、続けて選び直したとき):同じ注文書を、もう一度取り込み、はじめに出た明細(下書きの得意先A の候補)を書き留める。
        // C0008 で出す候補は、ここまでに覚えた呼び名の表で、1行目も3行目も、下書きの候補と違う(「P0014 オレンジジュース 1L」と「P0020 米みそ 1kg」)
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        await page.ReadOrderDocumentAsync(new FilePayload { Name = "intake-candidates-3.png", MimeType = "image/png", Buffer = png });
        Assert.Equal(draftCustomer, await page.GetByLabel("得意先").SelectedOptionAsync());
        var shown = await LinesAsync(page);
        Assert.Equal(3, shown.Count);
        Assert.Equal(new IntakeLine("1行目", "P0001 緑茶 500ml", "読み取り役", "ケース", "2", "89.5円"), shown[0]);
        Assert.Equal(new IntakeLine("3行目", "P0023 ビール 350ml 缶", "読み取り役", "ケース", "1", "198円"), shown[2]);
        Assert.Equal(0, await page.GetByTestId("candidate-notice").CountAsync());

        // 得意先を C0008 に選び、その読み込みが終わる前に、下書きの得意先(得意先A)に選び戻す。前の読み込み(C0008)が、あとの読み込み(得意先A)より
        // あとに終わっても、終わりは、あとに選んだ得意先A の候補になる(画面は、前の読み込みが終わってから、次を読む)。
        // 読み込みは短いので、C0008 の商品の候補の読み出しが読む呼び名の表に、鍵をかけておく(時間に頼らずに、前の読み込みを、終わらせずにおく)。
        // 下書きの得意先の候補は、見せた下書きのままで、呼び名の表を読まないので、この鍵では止まらない。前の読み込みを待たずに読む作りなら、
        // 鍵の間に読み終わって押せるに戻り、鍵を放したあとに届いた C0008 の候補が、得意先A の明細に入ってしまう
        await using (var aliases = await fixture.LockTableAsync("customer_product_aliases"))
        {
            // 納品先と単価は読み終え、商品の候補の読み出しが鍵を待っている間も、押せない
            await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = otherCustomer });
            await aliases.WaitUntilBlockingAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "確定する", Exact = true, Disabled = true }).WaitForAsync();

            // 選び戻したことを、サーバーが扱い終えた印に、行を足して消す(どちらもサーバーを通り、DBは読まない。画面は、届いた操作を、届いた順に扱う)。
            // そのあとも、まだ押せず、何も出し直していない(一言も出ていない。あとの読み込みは、前の読み込みが終わるのを待っている)
            await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = draftCustomer });
            await page.GetByRole(AriaRole.Button, new() { Name = "行を足す" }).ClickAsync();
            await RemoveLineAsync(page, "足した行");
            Assert.True(await ConfirmButton(page).IsDisabledAsync());
            Assert.Equal(0, await page.GetByTestId("candidate-notice").CountAsync());
        }

        // 鍵を放すと、C0008 を読み終わり、続けて得意先A を読む。押せるに戻ったときには、得意先・納品先・明細とも、あとに選んだ得意先A のもの
        // (明細は、はじめに出た下書きの候補のまま。C0008 の候補では終わらない)。確定はしない(C0001 では、何も確定しない)
        await page.Locator("[data-testid=confirm]:not([disabled])").WaitForAsync();
        Assert.Equal(draftCustomer, await page.GetByLabel("得意先").SelectedOptionAsync());
        Assert.Equal("本店(〒000-0000 架空県みなも市東町1-1)", await page.GetByLabel("納品先").SelectedOptionAsync());
        Assert.Equal(shown, await LinesAsync(page));
        Assert.Equal(CandidatesRederived, await page.GetByTestId("candidate-notice").InnerTextAsync());
    });

    private static ILocator ConfirmButton(IPage page) => page.GetByRole(AriaRole.Button, new() { Name = "確定する", Exact = true });

    /// <summary>「確定する」を押して、確定できたこと(確定の知らせが出て、失敗の知らせは無い)を確かめる。</summary>
    private static async Task ConfirmSuccessfullyAsync(IPage page)
    {
        await ConfirmButton(page).ClickAsync();
        await page.Locator("[data-testid=notice], [data-testid=error]").First.WaitForAsync();
        Assert.Equal([], await page.GetByTestId("error").AllInnerTextsAsync());
        Assert.Equal("確定", await page.GetByTestId("intake-status").InnerTextAsync());
    }

    /// <summary>下書きの明細の行(行の番号の文字「1行目」「足した行」などで探す)。</summary>
    private static ILocator Line(IPage page, string lineNumber) =>
        page.GetByTestId("intake-line").Filter(new() { Has = page.GetByTestId("line-number").Filter(new() { HasText = lineNumber }) });

    /// <summary>明細の行を消して、消えるまで待つ。</summary>
    private static async Task RemoveLineAsync(IPage page, string lineNumber)
    {
        var line = Line(page, lineNumber);
        await line.GetByRole(AriaRole.Button, new() { Name = "行を消す" }).ClickAsync();
        await line.WaitForAsync(new() { State = WaitForSelectorState.Detached });
    }

    /// <summary>下書きの明細の行(画面に出たまま。商品と単位は、選ばれている選び肢の文字。数量は、欄の値)。</summary>
    private static async Task<IntakeLine> LineAsync(ILocator line) => new(
        await line.GetByTestId("line-number").InnerTextAsync(),
        await line.GetByLabel("商品").SelectedOptionAsync(),
        await line.GetByTestId("line-source").InnerTextAsync(),
        await line.GetByLabel("単位").SelectedOptionAsync(),
        await line.GetByLabel("数量").InputValueAsync(),
        await line.GetByTestId("line-unit-price").InnerTextAsync());

    private static async Task<IReadOnlyList<IntakeLine>> LinesAsync(IPage page)
    {
        var lines = new List<IntakeLine>();
        foreach (var line in await page.GetByTestId("intake-line").AllAsync())
        {
            lines.Add(await LineAsync(line));
        }

        return lines;
    }

    /// <summary>
    /// 渡した呼び名の表の監査の記録の中に、その書き方を、その商品で覚えた記録が、ただ1つあることを確かめる。
    /// </summary>
    private static void AssertLearned(IEnumerable<AuditRecord> records, string writtenName, Guid productId)
    {
        var record = Assert.Single(records, record => record.After?.Contains(writtenName, StringComparison.Ordinal) == true);
        Assert.Equal("事務(見本)", record.ActorName);
        using var learned = JsonDocument.Parse(record.After!);
        Assert.Equal(writtenName, learned.RootElement.GetProperty("WrittenName").GetString());
        Assert.Equal(productId, learned.RootElement.GetProperty("ProductId").GetGuid());
    }

    /// <summary>開いている取り込みの画面の、原本を開く口から読んだ中身。</summary>
    private async Task<byte[]> OriginalOfOpenIntakeAsync(IPage page)
    {
        var intakeId = Guid.Parse(new Uri(page.Url).Segments[^1]);
        var opened = await page.Context.APIRequest.GetAsync($"{fixture.OfficeUrl}/order-intake/{intakeId}/file");
        Assert.Equal(200, opened.Status);
        return await opened.BodyAsync();
    }

    /// <summary>PDF の印(%PDF-)で始まる、決まった大きさの中身(見本の読み取り役の答えには無い)。</summary>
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

    /// <summary>Content-Disposition の、開き方(inline か attachment)と、filename* のファイル名(UTF-8 を戻したもの)。</summary>
    private static (string Type, string FileName) Disposition(IAPIResponse response)
    {
        var parts = response.Headers["content-disposition"].Split("; ");
        Assert.Equal(2, parts.Length);
        const string prefix = "filename*=UTF-8''";
        Assert.StartsWith(prefix, parts[1], StringComparison.Ordinal);
        return (parts[0], Uri.UnescapeDataString(parts[1][prefix.Length..]));
    }

    /// <summary>下書きの明細の1行(行・商品・出どころ・単位・数量・単価)。</summary>
    private sealed record IntakeLine(string LineNumber, string Product, string Source, string Unit, string Quantity, string UnitPrice);
}
