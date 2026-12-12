using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// S02(docs/04-scenario.md):1/4(月)、倉庫が出荷を確定する。在庫が減る。売上が立つ。納品書が出る(消費税額は載らない)。
/// S01(注文書の取り込み)で確定した受注は使わず、事務が得意先Aの受注を手で登録して確定する(8%の商品2つと、10%の商品1つ)。
/// 筋書きは、どの順で走ってもぶつからないよう、それぞれが自分の受注を作る(S01 の受注は、出荷も取り消しもしない)。
/// 見本の会社の設定の端数処理は、切り捨て。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class S02Tests(ScenarioFixture fixture)
{
    [Fact(DisplayName = "S02 倉庫が出荷を確定すると、在庫が減り、売上が立ち、納品書が出る(消費税額は載らない)")]
    public Task Confirming_the_shipment_records_a_sale_and_shows_the_delivery_note() => fixture.RunAsync("S02", async page =>
    {
        // 1/4(月)の朝。時計を決めてからログインする
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(9)));

        // 事務:得意先Aの受注を登録して確定する(炭酸水は、得意先Aの単価 70.50円)
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        var orderNumber = await page.RegisterAndConfirmOrderAsync(
            fixture.OfficeUrl,
            "C0001 みなも東町ストア",
            ("P0001 緑茶 500ml", 24),
            ("P0013 炭酸水 500ml", 3),
            ("P0008 食器用洗剤 詰替", 6));

        // 出荷の前の在庫(在庫を見る画面は期2なので、DBから読む)
        var before = await StocksAsync();

        // 倉庫:確かめの画面で、出荷する商品と数量を見てから、確定する
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        var shipmentNumber = await page.ConfirmShipmentOfAsync(fixture.WarehouseUrl, orderNumber);
        Assert.Matches(@"^SH-2701-\d{4}$", shipmentNumber);
        Assert.Equal("2027/01/04", await page.GetByTestId("shipped-on").InnerTextAsync());

        // 在庫が減る(出荷した数だけ)
        Assert.Equal([before[0] - 24, before[1] - 3, before[2] - 6], await StocksAsync());

        // 納品書が出る:番号は出荷の番号。明細と金額は税抜で、消費税額は載らない
        await page.GetByRole(AriaRole.Link, new() { Name = "納品書を見る" }).ClickAsync();
        var note = page.GetByTestId("delivery-note");
        await note.WaitForAsync();
        Assert.Equal(shipmentNumber, await page.GetByTestId("delivery-note-number").InnerTextAsync());
        Assert.Equal("2027/01/04", await page.GetByTestId("delivery-note-date").InnerTextAsync());
        Assert.Equal("みなも東町ストア 御中", await page.GetByTestId("delivery-note-customer").InnerTextAsync());
        Assert.Contains("株式会社みなも商会", await page.GetByTestId("delivery-note-issuer").InnerTextAsync());

        var lines = page.GetByTestId("delivery-note-line");
        Assert.Equal(3, await lines.CountAsync());
        Assert.Matches(@"^P0001 緑茶 500ml\s+24\s+89\.5円\s+2,148円$", await lines.Nth(0).InnerTextAsync());

        // 70.50 × 3 = 211.5 は、会社の設定の端数処理(切り捨て)で 211
        Assert.Matches(@"^P0013 炭酸水 500ml\s+3\s+70\.5円\s+211円$", await lines.Nth(1).InnerTextAsync());
        Assert.Matches(@"^P0008 食器用洗剤 詰替\s+6\s+178円\s+1,068円$", await lines.Nth(2).InnerTextAsync());
        Assert.Equal("3,427円", await page.GetByTestId("delivery-note-total").InnerTextAsync());

        var noteText = await note.InnerTextAsync();
        Assert.Contains("合計(税抜)", noteText);
        Assert.DoesNotContain("消費税額", noteText);
        Assert.DoesNotContain("税込", noteText);
        Assert.DoesNotContain("%", noteText);

        // 事務:売上が立っている(出荷1回につき1件。売上の日は出荷日、金額は税抜の合計)
        await page.GotoAsync(fixture.OfficeUrl + "/sales");
        await page.Heading("売上の一覧").WaitForAsync();

        // 一覧は、読み込んでから出るので、行が出るのを待ってから数える
        var saleRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = shipmentNumber });
        await saleRow.First.WaitForAsync();
        Assert.Equal(1, await saleRow.CountAsync());
        var saleRowText = await saleRow.InnerTextAsync();
        Assert.Matches(@"^SA-2701-\d{4}\s", saleRowText);
        Assert.Contains("2027/01/04", saleRowText);
        Assert.Contains("みなも東町ストア", saleRowText);
        Assert.Contains(orderNumber, saleRowText);
        Assert.Contains("3,427円", saleRowText);

        // 受注は、出荷済みになっている
        var orderRow = await page.OfficeOrderRowAsync(fixture.OfficeUrl, orderNumber);
        Assert.Contains("出荷済み", await orderRow.InnerTextAsync());
    });

    /// <summary>この筋書きで出荷する商品の、在庫の数(緑茶・炭酸水・食器用洗剤の順)。</summary>
    private async Task<int[]> StocksAsync() =>
    [
        await fixture.StockOfAsync("P0001"),
        await fixture.StockOfAsync("P0013"),
        await fixture.StockOfAsync("P0008"),
    ];
}
