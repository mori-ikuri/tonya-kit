using System.Globalization;
using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>筋書きの中で何度も出てくる操作。</summary>
internal static class PageExtensions
{
    /// <summary>ログインの画面で、利用者名とパスワードを入れて送る(結果は待たない)。</summary>
    public static async Task SubmitSignInAsync(this IPage page, string userName, string password = SampleAccounts.Password)
    {
        await page.GetByLabel("利用者名").FillAsync(userName);
        await page.GetByLabel("パスワード").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "ログインする" }).ClickAsync();
    }

    /// <summary>見本の利用者でログインする。ログインできるまで待つ。</summary>
    public static async Task SignInAsync(this IPage page, string baseUrl, string userName)
    {
        await page.GotoAsync(baseUrl + "/login");
        await page.SubmitSignInAsync(userName);

        // ログインできたら、上の帯に「ログアウト」が出る
        await page.SignOutButton().WaitForAsync();
    }

    public static async Task SignOutAsync(this IPage page)
    {
        await page.SignOutButton().ClickAsync();
        await page.Heading("ログイン").WaitForAsync();
    }

    public static ILocator SignOutButton(this IPage page) =>
        page.GetByRole(AriaRole.Button, new() { Name = "ログアウト" });

    public static ILocator Heading(this IPage page, string name) =>
        page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true });

    /// <summary>
    /// 受注の画面で、得意先を選び、納品先が入るまで待つ(納品先が1つだけの得意先で使う。見本の C0001〜C0003 は1つだけ)。
    /// 画面は、得意先を選ぶと、その得意先の納品先と単価を読みにいき、読み終わってから納品先を選ぶ。
    /// 読み終わる前に保存や確定を押すと、納品先が空のまま送られることがあるので、人と同じく、納品先が入るのを見てから進む。
    /// </summary>
    public static async Task SelectOrderCustomerAsync(this IPage page, string customer)
    {
        await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = customer });
        await page.WaitForFunctionAsync("() => !!document.getElementById('order-ship-to')?.value");
    }

    /// <summary>
    /// 事務のアプリで、受注を登録して確定し、その受注番号を返す(事務にログインしておく)。
    /// 明細は、商品(画面の選び肢の「コード 名前」)と、バラの数。単価は、画面が入れたまま(得意先ごとの単価か、商品の標準の単価)。
    /// </summary>
    public static async Task<string> RegisterAndConfirmOrderAsync(
        this IPage page, string officeUrl, string customer, params (string Product, int Quantity)[] lines)
    {
        await page.GotoAsync(officeUrl + "/sales-orders/new");
        await page.Heading("受注の登録").WaitForAsync();
        await page.SelectOrderCustomerAsync(customer);
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                await page.GetByRole(AriaRole.Button, new() { Name = "明細を足す" }).ClickAsync();
            }

            var line = page.GetByTestId("order-line").Nth(i);
            await line.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = lines[i].Product });
            await line.GetByLabel("数量").FillAsync(lines[i].Quantity.ToString(CultureInfo.InvariantCulture));
        }

        await page.GetByRole(AriaRole.Button, new() { Name = "下書きで保存" }).ClickAsync();
        await page.GetByText("下書きで保存しました").WaitForAsync();

        // 保存すると、番号のついた場所へ移って読み直す。読み終わって、状態が出てから確定する
        await page.GetByTestId("order-status").Filter(new() { HasText = "下書き" }).WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "確定する" }).ClickAsync();
        await page.GetByText("確定しました").WaitForAsync();
        return await page.GetByTestId("order-number").InnerTextAsync();
    }

    /// <summary>倉庫のアプリの出荷待ちの一覧で、その受注の出荷待ちを返す(倉庫にログインしておく)。</summary>
    public static async Task<ILocator> PendingShipmentCardAsync(this IPage page, string warehouseUrl, string orderNumber)
    {
        await page.GotoAsync(warehouseUrl + "/shipments");
        await page.Heading("出荷待ち").WaitForAsync();
        var card = page.GetByTestId("shipment-card").Filter(new() { HasText = orderNumber });
        await card.WaitForAsync();
        return card;
    }

    /// <summary>
    /// 倉庫のアプリで、その受注の出荷待ちを、確かめの画面から確定し、出荷番号を返す(倉庫にログインしておく)。
    /// 確定のあとは、確かめの画面(出荷済み)のまま。
    /// </summary>
    public static async Task<string> ConfirmShipmentOfAsync(this IPage page, string warehouseUrl, string orderNumber)
    {
        var card = await page.PendingShipmentCardAsync(warehouseUrl, orderNumber);
        await card.GetByRole(AriaRole.Link, new() { Name = "出荷を確定する" }).ClickAsync();
        await page.Heading("出荷の確定").WaitForAsync();
        var shipmentNumber = await page.GetByTestId("shipment-number").InnerTextAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "確定する", Exact = true }).ClickAsync();
        await page.GetByText("出荷済みにしました").WaitForAsync();
        return shipmentNumber;
    }

    /// <summary>事務のアプリの受注の一覧で、その受注の行を返す(事務にログインしておく)。</summary>
    public static async Task<ILocator> OfficeOrderRowAsync(this IPage page, string officeUrl, string orderNumber)
    {
        await page.GotoAsync(officeUrl + "/sales-orders");
        await page.Heading("受注の一覧").WaitForAsync();
        var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = orderNumber });
        await row.WaitForAsync();
        return row;
    }

    /// <summary>アプリの中の場所(パスと問い合わせ)。</summary>
    public static string PathAndQuery(this IPage page) => new Uri(page.Url).PathAndQuery;
}
