using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// S07(docs/04-scenario.md):1/13(水)、得意先Cから受注する。在庫が足りないので、ある分だけ出荷する。
/// 1/15(金)の入荷は、開発の道具の add-stock の口で代える(入荷は期2)。在庫を足すと、受注残が引き当て直され、残りを出荷する。
/// 請求の部分:得意先Cは都度請求なので、出荷ごとに(売上1件ごとに)、事務が請求の画面から請求書を出す。
/// 見本の P0012(ミネラルウォーター 2L)は、初めの在庫が4本(docs/02-company.md)。筋書きのテストでは、ここでだけ使う。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class S07Tests(ScenarioFixture fixture)
{
    [Fact(DisplayName = "S07 在庫が足りない分は受注残になり、ある分だけ出荷する。在庫を足すと古い受注から引き当て直され、残りを出荷できる。出荷ごとに、都度請求の請求書が出る")]
    public Task Backorder_is_shipped_after_stock_is_added() => fixture.RunAsync("S07", async page =>
    {
        // 1/13(水)の朝。時計を決めてからログインする
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 13, 9, 0, 0, TimeSpan.FromHours(9)));

        // 事務:得意先Cの受注を登録して確定する。ミネラルウォーターは6本の注文に、在庫が4本
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        var orderNumber = await page.RegisterAndConfirmOrderAsync(
            fixture.OfficeUrl,
            "C0003 みなも西口商店",
            ("P0012 ミネラルウォーター 2L", 6),
            ("P0002 麦茶 2L", 6));

        // 受注の画面:ある4本を引き当て、足りない2本は受注残。麦茶は全部を引き当てる
        Assert.Equal("確定", await page.GetByTestId("order-status").InnerTextAsync());
        var orderLines = page.GetByTestId("order-line");
        Assert.Equal(("4", "0", "2"), await QuantitiesAsync(orderLines.Nth(0)));
        Assert.Equal(("6", "0", "0"), await QuantitiesAsync(orderLines.Nth(1)));

        // 受注の一覧:受注残ありと出る
        var orderRow = await page.OfficeOrderRowAsync(fixture.OfficeUrl, orderNumber);
        Assert.Contains("受注残あり 2", await orderRow.InnerTextAsync());

        // 出荷の状況:出荷待ちは引き当てた分、受注残は足りない2本
        await page.GotoAsync(fixture.OfficeUrl + "/shipments");
        await page.Heading("出荷の状況").WaitForAsync();
        var pendingText = await page.GetByTestId("pending-shipment").Filter(new() { HasText = orderNumber }).InnerTextAsync();
        Assert.Contains("P0012 ミネラルウォーター 2L × 4", pendingText);
        Assert.Contains("P0002 麦茶 2L × 6", pendingText);
        var backorder = page.GetByTestId("backorder-line").Filter(new() { HasText = orderNumber });
        Assert.Matches(@"P0012 ミネラルウォーター 2L\s+6\s+2$", await backorder.InnerTextAsync());

        // 倉庫:ある分だけ(ミネラルウォーター4本と麦茶6本)を出荷する
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        var firstCard = await page.PendingShipmentCardAsync(fixture.WarehouseUrl, orderNumber);
        var firstCardText = await firstCard.InnerTextAsync();
        Assert.Contains("ミネラルウォーター 2L × 4", firstCardText);
        Assert.Contains("麦茶 2L × 6", firstCardText);
        var firstShipment = await page.ConfirmShipmentOfAsync(fixture.WarehouseUrl, orderNumber);

        // 事務:受注は一部出荷になり、受注残の2本が残る
        orderRow = await page.OfficeOrderRowAsync(fixture.OfficeUrl, orderNumber);
        var partialText = await orderRow.InnerTextAsync();
        Assert.Contains("一部出荷", partialText);
        Assert.Contains("受注残あり 2", partialText);
        await page.GotoAsync(fixture.OfficeUrl + "/shipments");
        await page.Heading("出荷の状況").WaitForAsync();
        var partial = page.GetByTestId("partially-shipped-order").Filter(new() { HasText = orderNumber });
        Assert.Contains("P0012 ミネラルウォーター 2L 4 / 6", await partial.InnerTextAsync());

        // 請求の部分(1回め):1回めの出荷の売上に、都度請求の請求書を出す(98円×4 + 158円×6 = 1,340円。8%の消費税は 107.2 → 107円)
        await IssuePerSaleInvoiceAsync(
            page,
            firstShipment,
            "2027/01/13",
            [
                "P0012 ミネラルウォーター 2L ※ 4 98円 392円 8%",
                "P0002 麦茶 2L ※ 6 158円 948円 8%",
            ],
            "8%(軽減税率) 1,340円 107円",
            "1,447円");

        // 1/15(金):入荷の代わりに、add-stock で5本足す。受注残の2本が引き当て直され、出荷待ちになる
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 15, 10, 0, 0, TimeSpan.FromHours(9)));
        var added = await fixture.AddStockAsync("P0012", 5);
        Assert.Matches($@"受注 {orderNumber} の受注残に 2 引き当てました。出荷待ちの出荷は SH-2701-\d{{4}} です。", added);

        // 倉庫:残りの2本(ミネラルウォーターだけ)を出荷する
        var secondCard = await page.PendingShipmentCardAsync(fixture.WarehouseUrl, orderNumber);
        var secondCardText = await secondCard.InnerTextAsync();
        Assert.Contains("ミネラルウォーター 2L × 2", secondCardText);
        Assert.DoesNotContain("麦茶", secondCardText);
        var secondShipment = await page.ConfirmShipmentOfAsync(fixture.WarehouseUrl, orderNumber);
        Assert.NotEqual(firstShipment, secondShipment);
        Assert.Equal("2027/01/15", await page.GetByTestId("shipped-on").InnerTextAsync());

        // 事務:受注は出荷済みになり、受注残は無い
        orderRow = await page.OfficeOrderRowAsync(fixture.OfficeUrl, orderNumber);
        var shippedText = await orderRow.InnerTextAsync();
        Assert.Contains("出荷済み", shippedText);
        Assert.DoesNotContain("受注残あり", shippedText);

        // 売上は、出荷ごとに1件ずつ立つ(1回めは 98円×4 + 158円×6、2回めは 98円×2)。売上の日は、それぞれの出荷日
        await page.GotoAsync(fixture.OfficeUrl + "/sales");
        await page.Heading("売上の一覧").WaitForAsync();
        var firstSale = await page.GetByRole(AriaRole.Row).Filter(new() { HasText = firstShipment }).InnerTextAsync();
        Assert.Contains("2027/01/13", firstSale);
        Assert.Contains("1,340円", firstSale);
        var secondSale = await page.GetByRole(AriaRole.Row).Filter(new() { HasText = secondShipment }).InnerTextAsync();
        Assert.Contains("2027/01/15", secondSale);
        Assert.Contains("196円", secondSale);

        // この受注の売上は、その2件だけ(行が出てから数える)
        Assert.Equal(2, await page.GetByRole(AriaRole.Row).Filter(new() { HasText = orderNumber }).CountAsync());

        // 請求の部分(2回め):2回めの出荷の売上にも、別の請求書を出す(98円×2 = 196円。消費税は 15.68 → 15円)
        await IssuePerSaleInvoiceAsync(
            page, secondShipment, "2027/01/15", ["P0012 ミネラルウォーター 2L ※ 2 98円 196円 8%"], "8%(軽減税率) 196円 15円", "211円");
    });

    /// <summary>
    /// 請求の画面で、その出荷で立った売上(都度請求の、まだ請求書を出していない売上)に請求書を出し、
    /// 出した請求書の中身(請求日・行・税率ごとの合計と消費税額・請求の金額)を確かめる(事務にログインしておく)。
    /// 出したあとは、その売上は、まだ請求書を出していない売上から消える。
    /// </summary>
    private async Task IssuePerSaleInvoiceAsync(
        IPage page, string shipmentNumber, string issueDate, string[] lines, string tax, string total)
    {
        var saleRow = await page.OfficeSaleRowsAsync(fixture.OfficeUrl, shipmentNumber);
        var saleNumber = await saleRow.GetByRole(AriaRole.Link).InnerTextAsync();

        await page.GotoAsync(fixture.OfficeUrl + "/billing");
        await page.Heading("請求").WaitForAsync();
        var target = page.GetByTestId("per-sale-target").Filter(new() { HasText = saleNumber });
        Assert.Matches(@"出荷\s+" + issueDate + @"\s+みなも西口商店", await target.InnerTextAsync());
        await target.GetByRole(AriaRole.Button, new() { Name = "請求書を出す" }).ClickAsync();

        var notice = page.GetByTestId("notice");
        await notice.WaitForAsync();
        Assert.Matches(@"^請求書 IV-2701-\d{4} を出しました。", await notice.InnerTextAsync());
        Assert.Equal(0, await target.CountAsync());

        // 請求書:都度請求なので、締めの日と期間は無い。期日は、請求の日の翌月末
        await notice.GetByRole(AriaRole.Link).ClickAsync();
        await page.GetByTestId("invoice-number").WaitForAsync();
        Assert.Equal("発行済み", await page.GetByTestId("invoice-status").InnerTextAsync());
        Assert.Contains("都度請求", await page.Locator("dl").InnerTextAsync());
        Assert.Equal(issueDate, await page.GetByTestId("issue-date").InnerTextAsync());
        Assert.Equal(0, await page.GetByTestId("closing-period").CountAsync());
        Assert.Equal("2027/02/28", await page.GetByTestId("due-date").InnerTextAsync());
        Assert.StartsWith("みなも西口商店 御中", await page.GetByTestId("recipient").InnerTextAsync());
        Assert.Equal("T0000000000001", await page.GetByTestId("registration-number").InnerTextAsync());
        Assert.Equal(
            lines.Select(line => $"{issueDate} {saleNumber} 出荷 {line}"),
            (await page.GetByTestId("invoice-line").AllInnerTextsAsync()).Select(Normalize));
        Assert.Equal([tax], (await page.GetByTestId("invoice-tax").AllInnerTextsAsync()).Select(Normalize));
        Assert.Equal(total, await page.GetByTestId("invoice-total").InnerTextAsync());
    }

    private static string Normalize(string text) => string.Join(' ', text.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));

    /// <summary>受注の画面の明細の、引当・出荷済み・受注残。</summary>
    private static async Task<(string Allocated, string Shipped, string Backorder)> QuantitiesAsync(ILocator line) => (
        await line.GetByTestId("line-allocated").InnerTextAsync(),
        await line.GetByTestId("line-shipped").InnerTextAsync(),
        await line.GetByTestId("line-backorder").InnerTextAsync());
}
