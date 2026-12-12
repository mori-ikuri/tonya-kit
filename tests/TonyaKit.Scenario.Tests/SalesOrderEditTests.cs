using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 受注の画面:得意先を選んだあとの読み込み(納品先と単価)が終わるまで、保存と確定を押せない(期1-4。1-3のレビューから)。
/// 押せなくなる前に届いた押し下げも、読み込みが終わるのを待ってから送る(納品先の空の下書きにしない)。
/// 保存するものは、得意先Bの下書きだけ(下書きは、引当も出荷待ちも作らないので、ほかの筋書きに響かない)。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class SalesOrderEditTests(ScenarioFixture fixture)
{
    private const string Customer = "C0002 食堂みなも亭";

    [Fact(DisplayName = "受注の画面で、得意先を選んで、待たずにすぐ「下書きで保存」を押しても、納品先と得意先の単価の入った下書きになる")]
    public Task Saving_right_after_choosing_a_customer_keeps_the_ship_to() => fixture.RunAsync("order-edit", async page =>
    {
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        var line = await OpenNewOrderWithLineAsync(page);

        // 得意先Bを選び、納品先が入るのを待たずに、すぐ押す(Playwright の click は、押せるようになるまで待つ)
        await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = Customer });
        await page.GetByRole(AriaRole.Button, new() { Name = "下書きで保存" }).ClickAsync();

        await AssertSavedWithShipToAsync(page, line);
    });

    [Fact(DisplayName = "受注の画面で、ボタンが押せなくなる前に、読み込みの途中のサーバーに「下書きで保存」が届いても、得意先の読み込みが終わるのを待ってから、納品先の入った下書きを保存する")]
    public Task Press_that_arrives_while_loading_waits_for_the_customer() => fixture.RunAsync("order-edit-early", async page =>
    {
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        var line = await OpenNewOrderWithLineAsync(page);

        // はじめに、得意先を選ばずに押すと、理由が出る(何も保存しない)。この知らせは、あとの押し下げがサーバーで扱われたことを見るのに使う
        // (押し下げを扱うと、画面は、まず前の知らせを消してから、読み込みが終わるのを待つ)
        await page.GetByRole(AriaRole.Button, new() { Name = "下書きで保存" }).ClickAsync();
        Assert.Equal("得意先を選んでください。", await page.GetByTestId("error").InnerTextAsync());

        // 得意先を選ぶのと、ボタンを押すのを、ブラウザの同じひと続きの処理で行う。押し下げは、ボタンが押せなくなる前
        // (サーバーが読み込みを始めたことが画面に届く前)に送られる(通信の遅い所で、すぐ押したときと同じ)。
        // サーバーは、届いた順に扱う(選んで読み込みを始め、DBを待つ間に、押し下げを扱う)が、読み込みは短く、押し下げを扱う前に終わることがある
        // (そのときは、待たずに送っても、同じ下書きになるので、待つ道を確かめられない)。
        // そこで、読み込みが読む納品先の表に鍵をかけておき、読み込みが鍵を待ち始め、押し下げが前の知らせを消した(読み込みの途中に扱われた)のを
        // 見届けてから、鍵を放す(時間に頼らずに、押し下げを、いつも読み込みの途中に扱わせる)
        await using (var shipTos = await fixture.LockTableAsync("ship_tos"))
        {
            await page.EvaluateAsync(
                """
                customer => {
                    const select = document.getElementById('order-customer');
                    select.value = [...select.options].find(option => option.text === customer).value;
                    select.dispatchEvent(new Event('change', { bubbles: true }));
                    [...document.querySelectorAll('button')].find(button => button.textContent.trim() === '下書きで保存').click();
                }
                """,
                Customer);
            await shipTos.WaitUntilBlockingAsync();
            await page.GetByTestId("error").WaitForAsync(new() { State = WaitForSelectorState.Detached });
        }

        await AssertSavedWithShipToAsync(page, line);
    });

    [Fact(DisplayName = "受注の画面で、得意先を選ぶと、納品先と単価を読み終わるまで、「下書きで保存」と「確定する」を押せない")]
    public Task Buttons_are_disabled_while_the_customer_loads() => fixture.RunAsync("order-edit-disabled", async page =>
    {
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await OpenNewOrderWithLineAsync(page);
        Assert.True(await page.GetByRole(AriaRole.Button, new() { Name = "下書きで保存" }).IsEnabledAsync());
        Assert.True(await page.GetByRole(AriaRole.Button, new() { Name = "確定する" }).IsEnabledAsync());

        // 画面は、得意先を選んだ処理(納品先と単価の読み込み)がその場で終わらなかったときだけ、終わる前に一度描いて、押せない形を出す。
        // 読み込みは短く、DBの返事がもう届いているとその場で終わり、押せない形を一度も出さない(待つものが無いので、それでよい)。
        // 押せなくなったボタンを書き留める形では、そのために時間しだいで落ちた(負荷をかけると、多くの回でその場で終わった)。
        // そこで、読み込みがはじめに読む納品先の表に鍵をかけておき、得意先を選んで、読み込みが鍵を待ち始めたのを見届けてから、
        // 押せない形がブラウザに届くのを待つ(鍵の間は、読み込みが終わらないので、時間に頼らずに、読み込みの途中を見られる)
        await using (var shipTos = await fixture.LockTableAsync("ship_tos"))
        {
            await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = Customer });
            await shipTos.WaitUntilBlockingAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "下書きで保存", Disabled = true }).WaitForAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "確定する", Disabled = true }).WaitForAsync();
        }

        // 鍵を放すと、読み終わって、納品先が入る。そのときには、また押せる(納品先が入るのと、押せるに戻るのは、同じ描き直し)
        await page.WaitForFunctionAsync("() => !!document.getElementById('order-ship-to')?.value");
        Assert.True(await page.GetByRole(AriaRole.Button, new() { Name = "下書きで保存" }).IsEnabledAsync());
        Assert.True(await page.GetByRole(AriaRole.Button, new() { Name = "確定する" }).IsEnabledAsync());
    });

    /// <summary>受注の登録の画面を開き、明細を1行入れておく(得意先を選ぶ前なので、単価はまだ空)。</summary>
    private async Task<ILocator> OpenNewOrderWithLineAsync(IPage page)
    {
        await page.GotoAsync(fixture.OfficeUrl + "/sales-orders/new");
        await page.Heading("受注の登録").WaitForAsync();
        var line = page.GetByTestId("order-line").Nth(0);
        await line.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = "P0006 サラダ油 1kg" });
        Assert.Equal("", await line.GetByLabel("単価").InputValueAsync());
        return line;
    }

    /// <summary>
    /// 下書きで保存できたことを待ち、ブラウザで読み込み直した下書き(DBに保存した中身)に、得意先Bの納品先(1つだけ)と、
    /// 得意先Bの単価(標準の398円ではなく378円)が入っていることを確かめる。保存したあとの画面のままでは見ない
    /// (読み込みを待たずに送る作りだと、保存のあとに終わった読み込みが、画面の納品先だけを入れることがあり、保存した中身と違ってしまう)。
    /// </summary>
    private static async Task AssertSavedWithShipToAsync(IPage page, ILocator line)
    {
        await page.GetByText("下書きで保存しました").WaitForAsync();
        await page.WaitForURLAsync(new Regex("/sales-orders/[0-9a-f-]{36}$"));
        await page.ReloadAsync();
        await page.GetByTestId("order-status").Filter(new() { HasText = "下書き" }).WaitForAsync();
        Assert.Equal("本店(〒000-0000 架空県みなも市港町2-5)", await page.Locator("#order-ship-to option:checked").InnerTextAsync());
        Assert.Equal(378m, decimal.Parse(await line.GetByLabel("単価").InputValueAsync(), CultureInfo.InvariantCulture));
    }
}
