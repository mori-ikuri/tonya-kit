using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// S10(docs/04-scenario.md):1/18(月)、1/4の売上の単価がまちがっていたと分かり、赤黒で直す。
/// 取り消しの伝票と正しい伝票が残る。監査の記録に残る。
/// 筋書きのテストは同じDBを使い、走る順番も決まっていないので、直す元の売上(1/4の出荷)も、この筋書きの中で立てる。
/// 商品は、ほかの筋書きと在庫を取り合わないように、ティッシュペーパー(10%)を使う。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class S10Tests(ScenarioFixture fixture)
{
    private const string Tissue = "P0009 ティッシュペーパー 5箱";

    [Fact(DisplayName = "S10 1/4の売上の単価を赤黒で直すと、取り消しの伝票(赤)と正しい伝票(黒)が元の売上の日で残り、元の売上は書き換えられず、監査の記録に残る")]
    public Task Reversal_keeps_both_slips_and_is_audited() => fixture.RunAsync("S10", async page =>
    {
        // 1/4(月):得意先Aに、ティッシュペーパーを12個出荷する。単価は、標準の328円のまま入った
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(9)));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        var (orderNumber, shipmentNumber) = await page.OrderAndShipAsync(
            fixture.OfficeUrl, fixture.WarehouseUrl, "C0001 みなも東町ストア", (Tissue, 12));

        // 1/18(月):本当は318円の約束だったと分かる。事務が、元の売上の画面から赤黒で直す
        // (ログインの期限は14日なので、2週間たったところで、ログインし直す)
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 18, 10, 0, 0, TimeSpan.FromHours(9)));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        var originalNumber = await page.OpenSaleOfShipmentAsync(fixture.OfficeUrl, shipmentNumber);
        var (reversalNumber, correctionNumber) = await page.CorrectFromOpenSaleAsync(Tissue, "318");

        // 直したあとの赤黒の画面:この売上は、もう直せない(直すときは、黒から)
        Assert.Contains("すでに赤黒で直してあります", await page.GetByTestId("correct-unavailable").InnerTextAsync());

        // 元の売上は書き換えない。赤と黒が、元の売上を指して残る
        await page.OpenSaleAsync(fixture.OfficeUrl, originalNumber);
        Assert.Matches(@"^P0009\s+ティッシュペーパー 5箱\s+12\s+328円\s+3,936円\s+0$", await page.GetByTestId("sale-line").InnerTextAsync());
        Assert.Contains("赤黒で直してあります", await page.GetByTestId("sale-note").InnerTextAsync());
        var related = page.GetByTestId("related-sale");
        Assert.Equal(2, await related.CountAsync());
        Assert.Matches(
            $@"^{reversalNumber}\s+赤\(取り消し\)\s+2027/01/04\s+-3,936円$",
            await related.Filter(new() { HasText = reversalNumber }).InnerTextAsync());
        Assert.Matches(
            $@"^{correctionNumber}\s+黒\(正しい伝票\)\s+2027/01/04\s+3,816円$",
            await related.Filter(new() { HasText = correctionNumber }).InnerTextAsync());

        // 赤(取り消しの伝票):元の売上を全部マイナスにして打ち消す。日付は、元の売上の日(1/4)
        await page.OpenSaleAsync(fixture.OfficeUrl, reversalNumber);
        Assert.Equal("赤(取り消し)", await page.GetByTestId("sale-kind").InnerTextAsync());
        Assert.Equal("2027/01/04", await page.GetByTestId("sales-date").InnerTextAsync());
        Assert.StartsWith(originalNumber, await page.GetByTestId("original-sale").InnerTextAsync());
        Assert.Matches(@"^P0009\s+ティッシュペーパー 5箱\s+-12\s+328円\s+-3,936円$", await page.GetByTestId("sale-line").InnerTextAsync());

        // 黒(正しい伝票):直した単価で立て直す。日付は、元の売上の日(1/4)
        await page.OpenSaleAsync(fixture.OfficeUrl, correctionNumber);
        Assert.Equal("黒(正しい伝票)", await page.GetByTestId("sale-kind").InnerTextAsync());
        Assert.Equal("2027/01/04", await page.GetByTestId("sales-date").InnerTextAsync());
        Assert.StartsWith(originalNumber, await page.GetByTestId("original-sale").InnerTextAsync());
        Assert.Matches(@"^P0009\s+ティッシュペーパー 5箱\s+12\s+318円\s+3,816円\s+0$", await page.GetByTestId("sale-line").InnerTextAsync());

        // 黒からは、また返品も赤黒もできる
        await page.GetByRole(AriaRole.Link, new() { Name = "返品を立てる" }).WaitForAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "赤黒で直す" }).WaitForAsync();

        // 売上の一覧:元・赤・黒の3件が残る(元の受注の番号で数える)。差し引きは、黒の金額になる
        var rows = await page.OfficeSaleRowsAsync(fixture.OfficeUrl, orderNumber);
        Assert.Equal(3, await rows.CountAsync());

        // 監査の記録:だれが、どの売上を、赤黒で直したか(立てた赤と黒の番号つき)
        var audit = Assert.Single(await fixture.AuditRecordsOfAsync(originalNumber), record => record.Action == "Reverse");
        Assert.Equal("事務(見本)", audit.ActorName);
        Assert.Contains($"\"Number\": \"{reversalNumber}\"", audit.After);
        Assert.Contains($"\"Number\": \"{correctionNumber}\"", audit.After);
    });
}
