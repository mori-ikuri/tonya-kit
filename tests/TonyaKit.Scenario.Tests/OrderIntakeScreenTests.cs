using System.Text;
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
/// 取り込むファイルは、どれも見本の読み取り役が読めないもの(得意先も明細も、手で入れる)。
/// 確定する受注は、ほかの筋書きが使っていない得意先(C0008 洋食みなも軒)で、日付は、ほかの筋書きが使っていない 2027年6月。
/// 商品は、在庫の足りるもの(ビール 350ml 缶は、S01 の1ケースを引いても足りる。乾麺 そばは、ほかの筋書きが使っていない)。
/// 出荷しないので、売上も請求書も立たない。選ぶだけの得意先(C0005・C0007)では、何も確定しない。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class OrderIntakeScreenTests(ScenarioFixture fixture)
{
    /// <summary>見本の読み取り役が、知らないファイルに返す、読めなかった所。</summary>
    private const string UnreadableMessage = "見本の読み取り役では、この書類を読めませんでした。原本を見ながら、手で入力してください。";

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

        // 読み込みは短いので、終わってから見ても分からない。選ぶ前から、押せなくなったボタンを書き留めておく
        await page.EvaluateAsync(
            """
            () => {
                window.tonyakitDisabledButtons = [];
                const observer = new MutationObserver(records => records
                    .filter(record => record.oldValue === null)
                    .forEach(record => window.tonyakitDisabledButtons.push(record.target.textContent.trim())));
                document.querySelectorAll('button').forEach(button =>
                    observer.observe(button, { attributeFilter: ['disabled'], attributeOldValue: true }));
            }
            """);
        await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = "C0007 みなも南町ストア" });
        await page.WaitForFunctionAsync("() => !!document.getElementById('intake-ship-to')?.value");

        var disabled = await page.EvaluateAsync<string[]>("() => window.tonyakitDisabledButtons");
        Assert.Contains("確定する", disabled);

        // 読み終わったら、また押せる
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

    private static ILocator ConfirmButton(IPage page) => page.GetByRole(AriaRole.Button, new() { Name = "確定する", Exact = true });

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
}
