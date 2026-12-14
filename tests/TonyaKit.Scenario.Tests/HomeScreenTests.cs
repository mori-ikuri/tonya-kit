using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// ホーム(期1-4の手順10)。事務のアプリにログインすると、最初にホームが出て、今日の受注・出荷待ち・在庫切れ・締めの予定と、
/// 各画面へのリンクが並ぶ。どの画面からも、上の帯の「ホーム」で戻れる。
/// ホームの数は、ほかの筋書きが残したデータでも変わるので、数そのものではなく、この筋書きで作ったデータが出ることと、
/// ほかの画面(出荷の状況・請求)と同じ数が出ることを確かめる。
/// 受注は、ほかの筋書きが使っていない商品(P0016 白米 5kg。初めの在庫は20袋。筋書きのテストでは、ここでだけ使う)で、受注残が残るように作る。
/// 得意先は C0008 洋食みなも軒(20日締め。注文書の取り込みの画面の筋書きが、2027年6月に受注を確定するが、出荷はしない)。
/// 日付は、ほかの筋書きが使っていない 2027年8月(8/9(月)と、締めの日の 8/20(金)。ログインは14日もつので、ログインし直さない)。
/// 請求書は出さない(締めの見込みが出ることまで)。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class HomeScreenTests(ScenarioFixture fixture)
{
    private const string Customer = "C0008 洋食みなも軒";
    private const string Product = "P0016 白米 5kg";

    private static readonly TimeSpan Japan = TimeSpan.FromHours(9);

    [Fact(DisplayName = "事務のアプリにログインすると、最初にホームが出る。今日の受注・出荷待ち(出荷の状況と同じ件数)・在庫切れ(受注残つき)・締めの予定(締日と次の締めの日、締めの日が来て、まだ出していない締め)が出て、各画面へ移れ、上の帯の「ホーム」で戻れる")]
    public Task Home_shows_todays_work() => fixture.RunAsync("home", async page =>
    {
        // 8/9(月)9:00。時計を決めてからログインすると、ホーム("/")が出る
        fixture.Clock.Set(new DateTimeOffset(2027, 8, 9, 9, 0, 0, Japan));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.Heading("ホーム").WaitForAsync();
        Assert.Equal("/", page.PathAndQuery());
        Assert.Equal("2027/08/09(月)", await page.GetByTestId("today").InnerTextAsync());

        // 洋食みなも軒の受注を確定する。白米 5kg は、23袋の注文に、在庫が20袋(3袋は受注残)
        var orderNumber = await page.RegisterAndConfirmOrderAsync(fixture.OfficeUrl, Customer, (Product, 23));

        // 上の帯の「ホーム」で戻ると、今日の受注に、確定した受注が出る(受注残あり)
        await page.GetByTestId("home-link").ClickAsync();
        await WaitForHomeAsync(page);
        Assert.Equal("/", page.PathAndQuery());
        Assert.Matches(
            @"洋食みなも軒\s+確定\s*受注残あり 3\s+23$",
            await page.GetByTestId("todays-order").Filter(new() { HasText = orderNumber }).InnerTextAsync());

        // 在庫切れ:白米 5kg は、在庫20・引当20・使える在庫0・受注残3
        var rice = page.GetByTestId("out-of-stock").Filter(new() { HasText = Product });
        Assert.Matches(@"20\s+20\s+0\s+3$", await rice.InnerTextAsync());

        // 締めの予定:洋食みなも軒は20日締めで、次の締めの日は 8/20。食堂みなも亭は末日締めで、8/31。8/20 の締めは、まだ来ていない
        Assert.Matches(@"20日締め\s+2027/08/20\(金\)$", await ScheduleAsync(page, Customer));
        Assert.Matches(@"末日締め\s+2027/08/31\(火\)$", await ScheduleAsync(page, "C0002 食堂みなも亭"));
        Assert.Equal(0, await page.GetByTestId("unissued-closing").Filter(new() { HasText = "2027/08/20" }).CountAsync());

        // 今日の受注の番号から、受注の画面へ移れる
        await page.GetByRole(AriaRole.Link, new() { Name = orderNumber, Exact = true }).ClickAsync();
        await page.GetByTestId("order-number").Filter(new() { HasText = orderNumber }).WaitForAsync();

        // 出荷待ち:ホームの件数は、出荷の状況の出荷待ちの件数と同じ(ほかの筋書きの出荷待ちも入る)。この受注の出荷待ちも入っている
        await page.GetByTestId("home-link").ClickAsync();
        await WaitForHomeAsync(page);
        var pending = await PendingCountOnHomeAsync(page);
        await page.GetByRole(AriaRole.Link, new() { Name = "出荷の状況を見る" }).ClickAsync();
        await page.Heading("出荷の状況").WaitForAsync();
        Assert.Equal(pending, await PendingCountOnShipmentsAsync(page));
        await page.GetByTestId("pending-shipment").Filter(new() { HasText = orderNumber }).WaitForAsync();

        // 倉庫:引き当てた20袋を出荷する
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        await page.ConfirmShipmentOfAsync(fixture.WarehouseUrl, orderNumber);

        // 事務:出荷待ちが1件へる。白米 5kg は、在庫も引当も0になり、受注残の3袋が残る
        await page.OpenOfficeHomeAsync(fixture.OfficeUrl);
        await WaitForHomeAsync(page);
        Assert.Equal(pending - 1, await PendingCountOnHomeAsync(page));
        Assert.Matches(@"0\s+0\s+0\s+3$", await rice.InnerTextAsync());

        // 8/20(金)9:00。洋食みなも軒の締めの日が来た
        fixture.Clock.Set(new DateTimeOffset(2027, 8, 20, 9, 0, 0, Japan));
        await page.OpenOfficeHomeAsync(fixture.OfficeUrl);
        await WaitForHomeAsync(page);
        Assert.Equal("2027/08/20(金)", await page.GetByTestId("today").InnerTextAsync());

        // 8/9 の受注は、今日の受注には出ない
        Assert.Equal(0, await page.GetByTestId("todays-order").Filter(new() { HasText = orderNumber }).CountAsync());

        // 締めの予定:洋食みなも軒の次の締めの日は 9/20。まだ出していない締めに、今日(8/20)の締め(7/21〜8/20)が出る
        Assert.Matches(@"20日締め\s+2027/09/20\(月\)$", await ScheduleAsync(page, Customer));
        var closing = Regex.Match(
            await page.GetByTestId("unissued-closing").Filter(new() { HasText = Customer }).InnerTextAsync(),
            @"2027/08/20\s+2027/07/21〜2027/08/20\s+(\d+ 件)\s+([\d,]+円)$");
        Assert.True(closing.Success, "まだ出していない締めに、洋食みなも軒の 8/20 の締めが出ていません。");

        // 請求の画面へ移ると、同じ締め(同じ件数と金額)の請求書を出せる(ここでは出さない)
        await page.GetByRole(AriaRole.Link, new() { Name = "請求の画面で、締めの請求書を出す" }).ClickAsync();
        await page.Heading("請求").WaitForAsync();
        var target = page.GetByTestId("closing-target").Filter(new() { HasText = Customer });
        Assert.Matches(
            $@"2027/07/21〜2027/08/20\s+{closing.Groups[1].Value}\s+{closing.Groups[2].Value}\s+請求書を出す\s*$",
            await target.InnerTextAsync());

        // 上の帯の「ホーム」で、ホームに戻る
        await page.GetByTestId("home-link").ClickAsync();
        await page.Heading("ホーム").WaitForAsync();
        Assert.Equal("/", page.PathAndQuery());
    });

    /// <summary>ホームが、中身を読み終わるまで待つ(読み終わると、今日の受注の見出しが出る)。</summary>
    private static async Task WaitForHomeAsync(IPage page)
    {
        await page.Heading("ホーム").WaitForAsync();
        await page.GetByTestId("todays-orders-heading").WaitForAsync();
    }

    /// <summary>ホームの締めの予定の、その得意先の行。</summary>
    private static Task<string> ScheduleAsync(IPage page, string customer) =>
        page.GetByTestId("closing-schedule").Filter(new() { HasText = customer }).InnerTextAsync();

    private static async Task<int> PendingCountOnHomeAsync(IPage page) =>
        int.Parse(await page.GetByTestId("pending-shipment-count").InnerTextAsync(), CultureInfo.InvariantCulture);

    /// <summary>出荷の状況の、出荷待ちの件数(見出しの「出荷待ち(N件)」)。</summary>
    private static async Task<int> PendingCountOnShipmentsAsync(IPage page)
    {
        var heading = page.GetByRole(AriaRole.Heading, new() { NameRegex = new Regex(@"^出荷待ち\(\d+件\)$") });
        var match = Regex.Match(await heading.InnerTextAsync(), @"^出荷待ち\((\d+)件\)$");
        Assert.True(match.Success, "出荷の状況に、出荷待ちの件数が出ていません。");
        return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }
}
