using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 受注の取り消し(docs/phase-1.md 1-2 の受け入れの線3)。出荷の前なら、事務が取り消せる。
/// 取り消すと引当が戻り、倉庫の出荷待ちから消える。取引先の窓口では「取消」と見える。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class CancelTests(ScenarioFixture fixture)
{
    [Fact(DisplayName = "確定した受注を、出荷の前に事務が取り消すと、倉庫の出荷待ちから消え、窓口では「取消」と見える")]
    public Task Office_cancels_a_confirmed_order_before_shipping() => fixture.RunAsync("cancel", async page =>
    {
        // 事務:得意先Aの受注を確定する。在庫から引き当てて、倉庫の出荷待ちに出る
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        var orderNumber = await page.RegisterAndConfirmOrderAsync(
            fixture.OfficeUrl, "C0001 みなも東町ストア", ("P0003 食塩 1kg", 20));
        Assert.Equal("20", await page.GetByTestId("order-line").GetByTestId("line-allocated").InnerTextAsync());

        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        await page.PendingShipmentCardAsync(fixture.WarehouseUrl, orderNumber);

        // 事務:受注の画面で取り消す。「やめる」なら何も変わらず、確かめてから「取り消す」で取り消す
        var orderRow = await page.OfficeOrderRowAsync(fixture.OfficeUrl, orderNumber);
        await orderRow.GetByRole(AriaRole.Link, new() { Name = orderNumber }).ClickAsync();
        await page.GetByTestId("order-status").WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "この受注を取り消す" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "やめる" }).ClickAsync();

        // 押したあとの描き直しは、少し遅れて届くので、確かめの枠が消えるのを待つ
        await page.GetByTestId("cancel-confirmation").WaitForAsync(new() { State = WaitForSelectorState.Detached });
        Assert.Equal("確定", await page.GetByTestId("order-status").InnerTextAsync());

        await page.GetByRole(AriaRole.Button, new() { Name = "この受注を取り消す" }).ClickAsync();
        await page.GetByTestId("cancel-confirmation").WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "取り消す", Exact = true }).ClickAsync();
        await page.GetByText("取り消しました").WaitForAsync();
        Assert.Equal("取消", await page.GetByTestId("order-status").InnerTextAsync());
        Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "この受注を取り消す" }).CountAsync());

        // 倉庫:出荷待ちから消えている(一覧を読み終えると「最新にする」が出るので、それを待ってから数える)
        await page.GotoAsync(fixture.WarehouseUrl + "/shipments");
        await page.GetByRole(AriaRole.Button, new() { Name = "最新にする" }).WaitForAsync();
        Assert.Equal(0, await page.GetByTestId("shipment-card").Filter(new() { HasText = orderNumber }).CountAsync());

        // 窓口:得意先Aの担当には、その注文が「取消」と見える
        await page.SignInAsync(fixture.PortalUrl, SampleAccounts.PartnerA);
        await page.Heading("注文の状況").WaitForAsync();
        var partnerRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = orderNumber });
        Assert.Contains("取消", await partnerRow.InnerTextAsync());
    });
}
