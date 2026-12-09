using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// S09(docs/04-scenario.md):1/15(金)、得意先Aから、10%の商品が1ケース返品される。マイナスの売上が立ち、在庫が戻る。
/// 筋書きのテストは同じDBを使い、走る順番も決まっていないので、返品する元の売上も、この筋書きの中で立てる(1/12の出荷)。
/// 商品は、ほかの筋書きと在庫を取り合わないように、食品用ラップ(10%・入数30)を使う。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class S09Tests(ScenarioFixture fixture)
{
    private const string Wrap = "P0010 食品用ラップ 30cm";

    [Fact(DisplayName = "S09 得意先Aから10%の商品が1ケース返品されると、元の売上を指すマイナスの売上が返品の日に立ち、在庫が戻る")]
    public Task Return_records_a_negative_sale_and_restocks() => fixture.RunAsync("S09", async page =>
    {
        // 1/12(火):得意先Aに、食品用ラップを2ケース(60本)出荷しておく(返品する元の売上)
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 12, 9, 0, 0, TimeSpan.FromHours(9)));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        var (orderNumber, shipmentNumber) = await page.OrderAndShipAsync(
            fixture.OfficeUrl, fixture.WarehouseUrl, "C0001 みなも東町ストア", (Wrap, 60));

        // 1/15(金):1ケースが返ってくる。事務が、元の売上の画面から返品を立てる
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 15, 10, 0, 0, TimeSpan.FromHours(9)));
        var stockBefore = await fixture.StockOfAsync("P0010");
        var originalNumber = await page.OpenSaleOfShipmentAsync(fixture.OfficeUrl, shipmentNumber);
        Assert.Equal("出荷", await page.GetByTestId("sale-kind").InnerTextAsync());
        var returnNumber = await page.ReturnFromOpenSaleAsync(Wrap, 1, "ケース");

        // 在庫が戻る(1ケース = 30本)
        Assert.Equal(stockBefore + 30, await fixture.StockOfAsync("P0010"));

        // 返品の画面は、読み直して、返せる数が減っている(60本のうち30本を返した)
        Assert.Equal("30", await page.GetByTestId("return-line").GetByTestId("line-returnable").InnerTextAsync());

        // 返品の売上:元の売上を指すマイナスの売上が、返品の日(1/15)に立つ。単価は、元の売上の単価
        await page.GetByTestId("notice").GetByRole(AriaRole.Link, new() { Name = returnNumber }).ClickAsync();
        await page.GetByTestId("sale-number").Filter(new() { HasText = returnNumber }).WaitForAsync();
        Assert.Equal("返品", await page.GetByTestId("sale-kind").InnerTextAsync());
        Assert.Equal("2027/01/15", await page.GetByTestId("sales-date").InnerTextAsync());
        Assert.StartsWith(originalNumber, await page.GetByTestId("original-sale").InnerTextAsync());
        Assert.Matches(@"^P0010\s+食品用ラップ 30cm\s+-30\s+198円\s+-5,940円$", await page.GetByTestId("sale-line").InnerTextAsync());
        Assert.Equal("-5,940円", await page.GetByTestId("sale-total").InnerTextAsync());

        // 売上の一覧:元の売上はそのまま残り、返品の売上がマイナスで足される(元の受注の番号で、2件)
        var rows = await page.OfficeSaleRowsAsync(fixture.OfficeUrl, orderNumber);
        Assert.Equal(2, await rows.CountAsync());
        var returnRow = await rows.Filter(new() { HasText = returnNumber }).InnerTextAsync();
        Assert.Contains("返品", returnRow);
        Assert.Contains("2027/01/15", returnRow);
        Assert.Contains(originalNumber, returnRow);
        Assert.Contains("-5,940円", returnRow);
        var originalRow = await rows.Filter(new() { HasText = shipmentNumber }).InnerTextAsync();
        Assert.Contains("2027/01/12", originalRow);
        Assert.Contains("11,880円", originalRow);

        // 元の売上の画面:返品済みの数と、この売上を指す返品が出る
        await page.OpenSaleAsync(fixture.OfficeUrl, originalNumber);
        Assert.Equal("30", await page.GetByTestId("line-returned").InnerTextAsync());
        var related = await page.GetByTestId("related-sale").InnerTextAsync();
        Assert.Contains(returnNumber, related);
        Assert.Contains("-5,940円", related);

        // 監査の記録:だれが返品を立てたか
        var audit = Assert.Single(await fixture.AuditRecordsOfAsync(returnNumber));
        Assert.Equal(("Return", "事務(見本)"), (audit.Action, audit.ActorName));
    });
}
