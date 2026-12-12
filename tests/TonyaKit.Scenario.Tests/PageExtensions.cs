using System.Globalization;
using System.Text.RegularExpressions;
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
    /// 読み終わるまでは、保存と確定を押せない(待たずに押したときは、<see cref="SalesOrderEditTests"/> で確かめる)。
    /// 筋書きでは、人と同じく、納品先が入るのを見てから進む。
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

    /// <summary>事務のアプリのホーム(最初の画面。各画面へのリンクが並ぶ)を開く(事務にログインしておく)。</summary>
    public static async Task OpenOfficeHomeAsync(this IPage page, string officeUrl)
    {
        await page.GotoAsync(officeUrl + "/");
        await page.Heading("ホーム").WaitForAsync();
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

    /// <summary>
    /// 事務で受注を登録して確定し、倉庫でその出荷を確定する(事務と倉庫に、ログインしておく)。受注番号と出荷番号を返す。
    /// 出荷の日(売上の日)は、時計の今日。
    /// </summary>
    public static async Task<(string OrderNumber, string ShipmentNumber)> OrderAndShipAsync(
        this IPage page, string officeUrl, string warehouseUrl, string customer, params (string Product, int Quantity)[] lines)
    {
        var orderNumber = await page.RegisterAndConfirmOrderAsync(officeUrl, customer, lines);
        var shipmentNumber = await page.ConfirmShipmentOfAsync(warehouseUrl, orderNumber);
        return (orderNumber, shipmentNumber);
    }

    /// <summary>事務のアプリの売上の一覧で、その文字(出荷番号など)を含む行を返す(事務にログインしておく)。</summary>
    public static async Task<ILocator> OfficeSaleRowsAsync(this IPage page, string officeUrl, string text)
    {
        await page.GotoAsync(officeUrl + "/sales");
        await page.Heading("売上の一覧").WaitForAsync();
        var rows = page.GetByRole(AriaRole.Row).Filter(new() { HasText = text });
        await rows.First.WaitForAsync();
        return rows;
    }

    /// <summary>事務のアプリで、その出荷で立った売上の画面を開き、売上番号を返す(事務にログインしておく)。</summary>
    public static async Task<string> OpenSaleOfShipmentAsync(this IPage page, string officeUrl, string shipmentNumber)
    {
        // 出荷番号を持つのは、出荷の売上だけ(返品と赤黒の売上は、出荷番号を持たない)
        var row = await page.OfficeSaleRowsAsync(officeUrl, shipmentNumber);
        await row.GetByRole(AriaRole.Link).ClickAsync();
        var number = page.GetByTestId("sale-number");
        await number.WaitForAsync();
        return await number.InnerTextAsync();
    }

    /// <summary>事務のアプリで、売上の一覧から、その番号の売上の画面を開く(事務にログインしておく)。</summary>
    public static async Task OpenSaleAsync(this IPage page, string officeUrl, string saleNumber)
    {
        // 一覧で、リンクになっているのは売上番号だけ(元の売上の番号は、リンクにしない)
        await page.OfficeSaleRowsAsync(officeUrl, saleNumber);
        await page.GetByRole(AriaRole.Link, new() { Name = saleNumber, Exact = true }).ClickAsync();
        await page.GetByTestId("sale-number").Filter(new() { HasText = saleNumber }).WaitForAsync();
    }

    /// <summary>
    /// 開いている売上の画面から、返品の画面へ移り、その商品(画面の「コード 名前」)を返す数と単位で、返品を立てる。
    /// 返品の売上番号を返す。立てたあとは、返品の画面のまま(返した数を読み直した画面)。
    /// </summary>
    public static async Task<string> ReturnFromOpenSaleAsync(this IPage page, string product, int quantity, string unit = "バラ")
    {
        await page.GetByRole(AriaRole.Link, new() { Name = "返品を立てる" }).ClickAsync();
        var line = page.GetByTestId("return-line").Filter(new() { HasText = product });
        await line.GetByLabel("単位").SelectOptionAsync(new SelectOptionValue { Label = unit });
        await line.GetByLabel("返す数").FillAsync(quantity.ToString(CultureInfo.InvariantCulture));
        await page.GetByRole(AriaRole.Button, new() { Name = "返品を立てる" }).ClickAsync();

        // 確かめの画面に、返す商品と数が出てから、立てる
        var confirmation = page.GetByTestId("return-confirmation");
        await confirmation.GetByText($"{product} × {quantity} {unit}").WaitForAsync();
        await confirmation.GetByRole(AriaRole.Button, new() { Name = "立てる", Exact = true }).ClickAsync();

        var notice = page.GetByTestId("notice");
        await notice.WaitForAsync();
        var match = Regex.Match(await notice.InnerTextAsync(), @"^返品 (SA-\d{4}-\d{4}) を立てました。");
        Assert.True(match.Success, await notice.InnerTextAsync());
        return match.Groups[1].Value;
    }

    /// <summary>
    /// 開いている売上の画面から、赤黒の画面へ移り、その商品(画面の「コード 名前」)の単価を直して、赤と黒を立てる。
    /// 赤(取り消しの伝票)と黒(正しい伝票)の売上番号を返す。立てたあとは、赤黒の画面のまま。
    /// </summary>
    public static async Task<(string Reversal, string Correction)> CorrectFromOpenSaleAsync(
        this IPage page, string product, string unitPrice)
    {
        await page.GetByRole(AriaRole.Link, new() { Name = "赤黒で直す" }).ClickAsync();
        var line = page.GetByTestId("correct-line").Filter(new() { HasText = product });
        await line.GetByLabel("直した単価").FillAsync(unitPrice);
        await page.GetByRole(AriaRole.Button, new() { Name = "赤黒で直す" }).ClickAsync();

        // 確かめの画面に、直す商品が出てから、立てる
        var confirmation = page.GetByTestId("correct-confirmation");
        await confirmation.GetByText(product).WaitForAsync();
        await confirmation.GetByRole(AriaRole.Button, new() { Name = "立てる", Exact = true }).ClickAsync();

        var notice = page.GetByTestId("notice");
        await notice.WaitForAsync();
        var match = Regex.Match(
            await notice.InnerTextAsync(),
            @"^赤\(取り消しの伝票\)(SA-\d{4}-\d{4}) と、\s*黒\(正しい伝票\)(SA-\d{4}-\d{4}) を立てました。$");
        Assert.True(match.Success, await notice.InnerTextAsync());
        return (match.Groups[1].Value, match.Groups[2].Value);
    }

    /// <summary>
    /// 請求の画面で、その得意先(画面の「コード 名前」)の締めの請求書を出し、出した請求書の画面を開く(事務にログインしておく)。
    /// 請求書の番号と、確かめの画面に出た入れる売上の行(売上番号・種類・売上の日・金額)を返す。
    /// </summary>
    public static async Task<(string InvoiceNumber, IReadOnlyList<string> Sales)> IssueClosingInvoiceAsync(
        this IPage page, string officeUrl, string customer)
    {
        await page.GotoAsync(officeUrl + "/billing");
        await page.Heading("請求").WaitForAsync();
        var target = page.GetByTestId("closing-target").Filter(new() { HasText = customer });
        await target.GetByRole(AriaRole.Button, new() { Name = "請求書を出す" }).ClickAsync();

        var confirmation = page.GetByTestId("issue-confirmation");
        await confirmation.WaitForAsync();
        var sales = await confirmation.GetByTestId("issue-sale").AllInnerTextsAsync();
        await confirmation.GetByRole(AriaRole.Button, new() { Name = "出す", Exact = true }).ClickAsync();

        var notice = page.GetByTestId("notice");
        await notice.WaitForAsync();
        await notice.GetByRole(AriaRole.Link).ClickAsync();
        var number = page.GetByTestId("invoice-number");
        await number.WaitForAsync();
        return (await number.InnerTextAsync(), sales);
    }

    /// <summary>
    /// 請求の画面で、その出荷で立った売上(都度請求の、まだ請求書を出していない売上)に請求書を出し、
    /// 出した請求書の画面を開く(事務にログインしておく)。請求書の番号を返す。
    /// </summary>
    public static async Task<string> IssuePerSaleInvoiceAsync(this IPage page, string officeUrl, string shipmentNumber)
    {
        var saleRow = await page.OfficeSaleRowsAsync(officeUrl, shipmentNumber);
        var saleNumber = await saleRow.GetByRole(AriaRole.Link).InnerTextAsync();
        return await page.IssuePerSaleInvoiceOfSaleAsync(officeUrl, saleNumber);
    }

    /// <summary>
    /// 請求の画面で、その番号の売上(都度請求の、まだ請求書を出していない売上。返品や赤黒の売上も)に請求書を出し、
    /// 出した請求書の画面を開く(事務にログインしておく)。請求書の番号を返す。
    /// </summary>
    public static async Task<string> IssuePerSaleInvoiceOfSaleAsync(this IPage page, string officeUrl, string saleNumber)
    {
        await page.GotoAsync(officeUrl + "/billing");
        await page.Heading("請求").WaitForAsync();
        var target = page.GetByTestId("per-sale-target").Filter(new() { HasText = saleNumber });
        await target.GetByRole(AriaRole.Button, new() { Name = "請求書を出す" }).ClickAsync();

        var notice = page.GetByTestId("notice");
        await notice.WaitForAsync();
        await notice.GetByRole(AriaRole.Link).ClickAsync();
        var number = page.GetByTestId("invoice-number");
        await number.WaitForAsync();
        return await number.InnerTextAsync();
    }

    /// <summary>
    /// 入金の画面の、得意先ごとの売掛の行(請求の残り・繰り越しの残り・売掛の残高。画面に出たままの文字)を読む
    /// (事務にログインしておく)。
    /// </summary>
    public static async Task<(string OpenInvoiceAmount, string CarryForwardBalance, string ReceivableBalance)> ReceivableOfAsync(
        this IPage page, string officeUrl, string customer)
    {
        await page.GotoAsync(officeUrl + "/payments");
        await page.Heading("入金").WaitForAsync();
        var row = page.GetByTestId("receivable").Filter(new() { HasText = customer });
        await row.WaitForAsync();
        return (
            await row.GetByTestId("open-invoice-amount").InnerTextAsync(),
            await row.GetByTestId("carry-forward-balance").InnerTextAsync(),
            await row.GetByTestId("receivable-balance").InnerTextAsync());
    }

    /// <summary>事務のアプリで、注文書の取り込みの画面(取り込む欄と、取り込んだ注文書の一覧)を開く(事務にログインしておく)。</summary>
    public static async Task OpenOrderIntakeAsync(this IPage page, string officeUrl)
    {
        await page.GotoAsync(officeUrl + "/order-intake");
        await page.Heading("注文書の取り込み").WaitForAsync();
    }

    /// <summary>
    /// 注文書の取り込みの画面で、ファイルを選んで取り込み、その取り込みの画面(原本と下書き)が出るまで待って、取り込みの Id を返す。
    /// 選んだファイルを読み終わって、その名前が出てから取り込む(人と同じく、選んだファイルを見てから押す)。
    /// </summary>
    public static async Task<Guid> ReadOrderDocumentAsync(this IPage page, FilePayload file)
    {
        await page.GetByTestId("intake-file").SetInputFilesAsync(file);
        await page.GetByTestId("intake-file-info").Filter(new() { HasText = file.Name }).WaitForAsync();
        await page.GetByTestId("read").ClickAsync();
        await page.Heading($"注文書の取り込み {file.Name}").WaitForAsync();
        return Guid.Parse(new Uri(page.Url).Segments[^1]);
    }

    /// <summary>取り込みの画面(確定のあと)の、直した所の一覧(行・直した所・下書き・確定。画面に出たまま)。</summary>
    public static async Task<IReadOnlyList<(string Line, string Kind, string Before, string After)>> AmendmentsAsync(this IPage page)
    {
        var amendments = new List<(string, string, string, string)>();
        foreach (var amendment in await page.GetByTestId("amendment").AllAsync())
        {
            amendments.Add((
                await amendment.GetByTestId("amendment-line").InnerTextAsync(),
                await amendment.GetByTestId("amendment-kind").InnerTextAsync(),
                await amendment.GetByTestId("amendment-before").InnerTextAsync(),
                await amendment.GetByTestId("amendment-after").InnerTextAsync()));
        }

        return amendments;
    }

    /// <summary>選ぶ欄(select)で、いま選ばれている選び肢の文字(選ばれていなければ空)。</summary>
    public static Task<string> SelectedOptionAsync(this ILocator select) =>
        select.EvaluateAsync<string>("select => select.selectedIndex < 0 ? '' : select.options[select.selectedIndex].text");

    /// <summary>画面に出た金額(例:9,514円)を、数にする。</summary>
    public static decimal ParseYen(string text) =>
        decimal.Parse(text.TrimEnd('円'), NumberStyles.AllowThousands | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

    /// <summary>金額を、画面と同じ書き方(例:9,514円)にする。</summary>
    public static string Yen(decimal amount) => amount.ToString("#,0", CultureInfo.InvariantCulture) + "円";

    /// <summary>アプリの中の場所(パスと問い合わせ)。</summary>
    public static string PathAndQuery(this IPage page) => new Uri(page.Url).PathAndQuery;
}
