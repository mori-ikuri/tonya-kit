using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// S16(docs/04-scenario.md):2/1(月)、得意先B(末日締め)に請求書を発行する。1月の売上がもれなく入る。
/// 窓口から請求書が見えるのは、期3で確かめる(期1では、事務の画面まで)。
/// 筋書きのテストは同じDBを使うので、1月の売上(1/5と1/29)と2月の売上(2/1)も、この筋書きの中で立てる。
/// 得意先Bの売上を立てるのは、筋書きのテストでは、この筋書きだけ(請求書の金額は、この筋書きの売上だけで決まる)。
/// あわせて、受け入れの線の「発行した請求書は書き換えられない。取り消して出し直すと、どちらも残る」と
/// 「請求書の番号に欠番がない」を、ここで確かめる(発行のあとに1月の売上を赤黒で直し、取り消して出し直す)。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed partial class S16Tests(ScenarioFixture fixture)
{
    private const string Customer = "C0002 食堂みなも亭";

    [Fact(DisplayName = "S16 得意先Bの末日締めの請求書に、1月の売上がもれなく入り、2月の売上は入らない。取り消して出し直すと、どちらの請求書も残り、番号に欠番がない")]
    public Task Month_end_invoice_includes_every_january_sale() => fixture.RunAsync("S16", async page =>
    {
        // 1/5(火):得意先Bに、ほうじ茶(8%)と清酒(10%。得意先Bの単価1,880円)を出荷する
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 5, 9, 0, 0, TimeSpan.FromHours(9)));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        var (_, firstShipment) = await page.OrderAndShipAsync(
            fixture.OfficeUrl, fixture.WarehouseUrl, Customer, ("P0011 ほうじ茶 2L", 6), ("P0007 清酒 1.8L", 2));

        // 1/29(金):月末の近くに、上白糖(8%)を出荷する(ログインの期限の14日を過ぎたので、ログインし直す)
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 29, 9, 0, 0, TimeSpan.FromHours(9)));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        var (_, secondShipment) = await page.OrderAndShipAsync(
            fixture.OfficeUrl, fixture.WarehouseUrl, Customer, ("P0004 上白糖 1kg", 10));

        // 2/1(月):朝いちばんに、サラダ油(8%。得意先Bの単価378円)を出荷する。2月の売上なので、1月の請求書には入らない
        fixture.Clock.Set(new DateTimeOffset(2027, 2, 1, 9, 0, 0, TimeSpan.FromHours(9)));
        var (_, februaryShipment) = await page.OrderAndShipAsync(
            fixture.OfficeUrl, fixture.WarehouseUrl, Customer, ("P0006 サラダ油 1kg", 10));
        var january5 = await SaleNumberOfAsync(page, firstShipment);
        var january29 = await SaleNumberOfAsync(page, secondShipment);
        var february1 = await SaleNumberOfAsync(page, februaryShipment);

        // 請求の画面:得意先Bの末日締め。期間は 1/1〜1/31 で、まだ請求していない売上は、1月の2件
        await page.GotoAsync(fixture.OfficeUrl + "/billing");
        await page.Heading("請求").WaitForAsync();
        var target = page.GetByTestId("closing-target").Filter(new() { HasText = Customer });
        Assert.Matches(@"末日締め\s+2027/01/01〜2027/01/31\s+2 件\s+7,048円\s+請求書を出す", await target.InnerTextAsync());

        // 請求書を出す。確かめの画面に出る、入れる売上は、1月の2件だけ
        var (invoiceNumber, includedSales) = await page.IssueClosingInvoiceAsync(fixture.OfficeUrl, Customer);
        Assert.Equal(
            [$"{january5} 出荷 2027/01/05 4,768円", $"{january29} 出荷 2027/01/29 2,280円"],
            includedSales.Select(Normalize));

        // 請求書:締めの日は1/31、期間は1月、期日は翌月末。1月の売上がもれなく入り、2月の売上は入らない
        Assert.Matches(@"^IV-2702-\d{4}$", invoiceNumber);
        Assert.Equal("2027/02/01", await page.GetByTestId("issue-date").InnerTextAsync());
        Assert.Equal("2027/01/31", await page.GetByTestId("closing-date").InnerTextAsync());
        Assert.Equal("2027/01/01〜2027/01/31", await page.GetByTestId("closing-period").InnerTextAsync());
        Assert.Equal("2027/02/28", await page.GetByTestId("due-date").InnerTextAsync());
        Assert.Equal(
            [
                $"2027/01/05 {january5} 出荷 P0011 ほうじ茶 2L ※ 6 168円 1,008円 8%",
                $"2027/01/05 {january5} 出荷 P0007 清酒 1.8L 2 1,880円 3,760円 10%",
                $"2027/01/29 {january29} 出荷 P0004 上白糖 1kg ※ 10 228円 2,280円 8%",
            ],
            await RowsAsync(page.GetByTestId("invoice-line")));
        Assert.DoesNotContain(february1, await page.GetByTestId("invoice-line").AllInnerTextsAsync(), StringComparer.Ordinal);

        // 消費税額は、税率ごとの合計に1回だけかけて、端数を切り捨てる(10%:3,760円 → 376円、8%:3,288円 → 263.04 → 263円)。
        // 行ごとに計算して足し上げると、8%は 80.64 → 80 と 182.4 → 182 で 262円になり、合わない
        Assert.Equal(["10% 3,760円 376円", "8%(軽減税率) 3,288円 263円"], await RowsAsync(page.GetByTestId("invoice-tax")));
        Assert.Equal("7,687円", await page.GetByTestId("invoice-total").InnerTextAsync());

        // 発行のあとに、1/29の上白糖の単価が、本当は218円の約束だったと分かる。1/29の売上を、赤黒で直す
        // (赤と黒は、元の売上の日の1/29に立つので、1月の請求書に入れるには、取り消して出し直す)
        await page.GetByTestId("invoice-line").Filter(new() { HasText = january29 }).GetByRole(AriaRole.Link).ClickAsync();
        await page.GetByTestId("sale-number").Filter(new() { HasText = january29 }).WaitForAsync();
        var (reversal, correction) = await page.CorrectFromOpenSaleAsync("P0004 上白糖 1kg", "218");

        // 請求の画面:1月の請求書は発行済みのまま。発行のあとに立った売上(赤と黒)があると出る
        await page.GotoAsync(fixture.OfficeUrl + "/billing");
        await page.Heading("請求").WaitForAsync();
        var issuedText = await target.InnerTextAsync();
        Assert.Contains($"{invoiceNumber}(発行済み)", issuedText);
        Assert.Contains("2 件", issuedText);
        Assert.Contains("発行のあとに立った売上は、次の締めの請求書に入ります。", issuedText);

        // 1月の請求書を取り消して出し直す。出し直した請求書には、赤と黒が入る
        await target.GetByRole(AriaRole.Link, new() { Name = invoiceNumber }).ClickAsync();
        await page.GetByTestId("invoice-number").Filter(new() { HasText = invoiceNumber }).WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "取り消して出し直す" }).ClickAsync();

        // 確かめの欄に、出し直した請求書に入る売上が並ぶ(前の請求書の1月の2件と、発行のあとに立った赤と黒)
        var reissueConfirmation = page.GetByTestId("reissue-confirmation");
        await reissueConfirmation.WaitForAsync();
        Assert.Equal(
            [
                $"{january5} 出荷 2027/01/05 4,768円",
                $"{january29} 出荷 2027/01/29 2,280円",
                $"{reversal} 赤(取り消し) 2027/01/29 -2,280円",
                $"{correction} 黒(正しい伝票) 2027/01/29 2,180円",
            ],
            await RowsAsync(reissueConfirmation.GetByTestId("reissue-sale")));
        Assert.Contains("入れる売上は 4 件、合計 6,948円(税抜)です。", Normalize(await reissueConfirmation.InnerTextAsync()));
        await reissueConfirmation.GetByRole(AriaRole.Button, new() { Name = "出し直す", Exact = true }).ClickAsync();
        var notice = page.GetByTestId("notice");
        await notice.WaitForAsync();
        var match = ReissuedNotice().Match(await notice.InnerTextAsync());
        Assert.True(match.Success, await notice.InnerTextAsync());
        Assert.Equal(invoiceNumber, match.Groups["cancelled"].Value);
        var reissuedNumber = match.Groups["issued"].Value;
        await page.GetByTestId("invoice-number").Filter(new() { HasText = reissuedNumber }).WaitForAsync();

        Assert.Equal("発行済み", await page.GetByTestId("invoice-status").InnerTextAsync());

        // 出し直した請求書の画面と写しには、どの請求書を取り消して出し直したものかが1行出る
        var reissueNote = $"この請求書は、{invoiceNumber} を取り消して出し直したものです。";
        Assert.Equal(reissueNote, await page.GetByTestId("reissue-note").InnerTextAsync());
        var copyPath = await page.GetByTestId("copy-link").GetAttributeAsync("href");
        var copy = await page.Context.APIRequest.GetAsync($"{fixture.OfficeUrl}/{copyPath}");
        Assert.Equal(200, copy.Status);
        Assert.Contains($"<p>{reissueNote}</p>", await copy.TextAsync());
        Assert.Equal("2027/01/01〜2027/01/31", await page.GetByTestId("closing-period").InnerTextAsync());
        var reissuedLines = await RowsAsync(page.GetByTestId("invoice-line"));
        Assert.Equal(
            [
                $"2027/01/05 {january5} 出荷 P0011 ほうじ茶 2L ※ 6 168円 1,008円 8%",
                $"2027/01/05 {january5} 出荷 P0007 清酒 1.8L 2 1,880円 3,760円 10%",
                $"2027/01/29 {january29} 出荷 P0004 上白糖 1kg ※ 10 228円 2,280円 8%",
                $"2027/01/29 {reversal} 赤(取り消し) 元の売上 2027/01/29 {january29} P0004 上白糖 1kg ※ -10 228円 -2,280円 8%",
                $"2027/01/29 {correction} 黒(正しい伝票) 元の売上 2027/01/29 {january29} P0004 上白糖 1kg ※ 10 218円 2,180円 8%",
            ],
            reissuedLines);

        // 消費税額は、赤と黒を差し引いた額に1回(8%:3,188円 → 255.04 → 255円)
        Assert.Equal(["10% 3,760円 376円", "8%(軽減税率) 3,188円 255円"], await RowsAsync(page.GetByTestId("invoice-tax")));
        Assert.Equal("7,579円", await page.GetByTestId("invoice-total").InnerTextAsync());

        // 出し直しの履歴:前の請求書(取消)と、出し直した請求書(前の請求書を指す)の、どちらも残る
        var history = await RowsAsync(page.GetByTestId("invoice-history"));
        Assert.Equal(2, history.Count);
        Assert.Matches($@"^{invoiceNumber} 取消 2027/02/01 \d{{2}}:\d{{2}} 2027/02/01 \d{{2}}:\d{{2}} — 7,687円$", history[0]);
        Assert.Matches($@"^{reissuedNumber}\(この請求書\) 発行済み 2027/02/01 \d{{2}}:\d{{2}} — {invoiceNumber} 7,579円$", history[1]);

        // 前の請求書は、書き換えられずに残る(中身も金額も、発行した時のまま。取り消すボタンは出ない)
        await page.GetByTestId("invoice-history").GetByRole(AriaRole.Link, new() { Name = invoiceNumber }).ClickAsync();
        await page.GetByTestId("invoice-number").Filter(new() { HasText = invoiceNumber }).WaitForAsync();
        Assert.StartsWith("取消", await page.GetByTestId("invoice-status").InnerTextAsync());
        Assert.Equal(0, await page.GetByTestId("reissue-note").CountAsync());
        Assert.Equal(3, await page.GetByTestId("invoice-line").CountAsync());
        Assert.Equal("7,687円", await page.GetByTestId("invoice-total").InnerTextAsync());
        Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "取り消して出し直す" }).CountAsync());

        // 監査の記録:前の請求書は、発行と取り消し。出し直した請求書は、発行
        Assert.Equal(["Issue", "Cancel"], (await fixture.AuditRecordsOfAsync(invoiceNumber)).Select(record => record.Action));
        Assert.Equal(["Issue"], (await fixture.AuditRecordsOfAsync(reissuedNumber)).Select(record => record.Action));

        // 請求書の一覧:どちらの請求書も残る。番号の連番(年月のあとの数)は、ほかの筋書きで出した請求書も含めて、1から欠番なく続く
        // (連番は1本で、月が変わっても戻さない。docs/05 §7。取り消した請求書も、番号を残す)
        await page.GotoAsync(fixture.OfficeUrl + "/invoices");
        await page.Heading("請求書の一覧").WaitForAsync();
        var invoiceRows = page.GetByRole(AriaRole.Row);
        Assert.Contains("取消", await invoiceRows.Filter(new() { HasText = invoiceNumber }).InnerTextAsync());
        Assert.Contains("発行済み", await invoiceRows.Filter(new() { HasText = reissuedNumber }).InnerTextAsync());
        var serials = (await page.Locator("tbody tr td:first-child a").AllInnerTextsAsync())
            .Select(number => long.Parse(number[(number.LastIndexOf('-') + 1)..], CultureInfo.InvariantCulture))
            .Order()
            .ToList();
        Assert.Equal(Enumerable.Range(1, serials.Count).Select(serial => (long)serial), serials);
    });

    /// <summary>売上の一覧で、その出荷で立った売上の番号を読む(事務にログインしておく)。</summary>
    private async Task<string> SaleNumberOfAsync(IPage page, string shipmentNumber)
    {
        var row = await page.OfficeSaleRowsAsync(fixture.OfficeUrl, shipmentNumber);
        return await row.GetByRole(AriaRole.Link).InnerTextAsync();
    }

    /// <summary>表の行の文字を、空白をつめて読む(セルの区切りや改行は、空白1つにする)。</summary>
    private static async Task<IReadOnlyList<string>> RowsAsync(ILocator rows) =>
        (await rows.AllInnerTextsAsync()).Select(Normalize).ToList();

    private static string Normalize(string text) => string.Join(' ', text.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));

    [GeneratedRegex(@"^請求書 (?<cancelled>IV-\d{4}-\d{4}) を取り消し、(?<issued>IV-\d{4}-\d{4}) を出し直しました。")]
    private static partial Regex ReissuedNotice();
}
