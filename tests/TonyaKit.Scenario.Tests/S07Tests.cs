using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// S07(docs/04-scenario.md)の出荷の部分:1/13(水)、得意先Cから受注する。在庫が足りないので、ある分だけ出荷する。
/// 1/15(金)の入荷は、開発の道具の add-stock の口で代える(入荷は期2)。在庫を足すと、受注残が引き当て直され、残りを出荷する。
/// 請求の部分(出荷ごとに請求書が出る)は、期1-3で足す。
/// 見本の P0012(ミネラルウォーター 2L)は、初めの在庫が4本(docs/02-company.md)。筋書きのテストでは、ここでだけ使う。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class S07Tests(ScenarioFixture fixture)
{
    [Fact(DisplayName = "S07 在庫が足りない分は受注残になり、ある分だけ出荷する。在庫を足すと古い受注から引き当て直され、残りを出荷できる(出荷の部分)")]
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
    });

    /// <summary>受注の画面の明細の、引当・出荷済み・受注残。</summary>
    private static async Task<(string Allocated, string Shipped, string Backorder)> QuantitiesAsync(ILocator line) => (
        await line.GetByTestId("line-allocated").InnerTextAsync(),
        await line.GetByTestId("line-shipped").InnerTextAsync(),
        await line.GetByTestId("line-backorder").InnerTextAsync());
}
