using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// S00(docs/04-scenario.md):3つのアプリが、同じデータでつながること。
/// 取引先には、自分の会社の注文だけが見えること。確定した注文は「受付」、出荷した注文は「出荷済み」と見えること。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class S00Tests(ScenarioFixture fixture)
{
    [Fact(DisplayName = "S00 事務が受注を登録して確定する → 窓口で「受付」と見える → 倉庫が確かめの画面で出荷を確定する → 窓口で「出荷済み」と見える")]
    public Task Order_flows_through_the_three_apps() => fixture.RunAsync("S00", async page =>
    {
        // 事務:得意先Aの受注を1件登録して、確定する
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.GetByRole(AriaRole.Link, new() { Name = "受注を登録する" }).ClickAsync();
        await page.Heading("受注の登録").WaitForAsync();

        await page.SelectOrderCustomerAsync("C0001 みなも東町ストア");
        var firstLine = page.GetByTestId("order-line").Nth(0);
        await firstLine.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = "P0001 緑茶 500ml" });
        await firstLine.GetByLabel("数量").FillAsync("24");
        await page.GetByRole(AriaRole.Button, new() { Name = "明細を足す" }).ClickAsync();
        var secondLine = page.GetByTestId("order-line").Nth(1);
        await secondLine.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = "P0008 食器用洗剤 詰替" });
        await secondLine.GetByLabel("数量").FillAsync("6");

        await page.GetByRole(AriaRole.Button, new() { Name = "下書きで保存" }).ClickAsync();
        await page.GetByText("下書きで保存しました").WaitForAsync();
        Assert.Equal("下書き", await page.GetByTestId("order-status").InnerTextAsync());

        await page.GetByRole(AriaRole.Button, new() { Name = "確定する" }).ClickAsync();
        await page.GetByText("確定しました").WaitForAsync();
        Assert.Equal("確定", await page.GetByTestId("order-status").InnerTextAsync());

        var orderNumber = await page.GetByTestId("order-number").InnerTextAsync();
        Assert.Matches(@"^SO-\d{4}-\d{4}$", orderNumber);

        // 窓口:確定のあと・出荷の前は、得意先Aの担当に、その注文が「受付」と見える
        // (窓口では、事務の言葉の「確定」ではなく、「受付」と出す)
        await page.SignInAsync(fixture.PortalUrl, SampleAccounts.PartnerA);
        await page.Heading("注文の状況").WaitForAsync();
        var acceptedRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = orderNumber });
        await acceptedRow.WaitForAsync();
        var acceptedRowText = await acceptedRow.InnerTextAsync();
        Assert.Contains("受付", acceptedRowText);
        Assert.DoesNotContain("確定", acceptedRowText);
        Assert.DoesNotContain("出荷済み", acceptedRowText);
        Assert.Contains("緑茶 500ml × 24", acceptedRowText);

        // 倉庫:その受注が出荷待ちに出ているので、出荷を確定する
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        await page.Heading("出荷待ち").WaitForAsync();
        var card = page.GetByTestId("shipment-card").Filter(new() { HasText = orderNumber });
        await card.WaitForAsync();
        var cardText = await card.InnerTextAsync();
        Assert.Contains("みなも東町ストア", cardText);
        Assert.Contains("緑茶 500ml × 24", cardText);
        Assert.Contains("食器用洗剤 詰替 × 6", cardText);

        // 出荷の確定は、確かめの画面を1枚はさむ(出荷する商品と数量を見て、「確定する」で決める)
        await card.GetByRole(AriaRole.Link, new() { Name = "出荷を確定する" }).ClickAsync();
        await page.Heading("出荷の確定").WaitForAsync();
        Assert.Equal("出荷待ち", await page.GetByTestId("shipment-status").InnerTextAsync());
        var shipmentLines = page.GetByTestId("shipment-line");
        Assert.Equal(2, await shipmentLines.CountAsync());
        Assert.Matches(@"P0001 緑茶 500ml\s+24", await shipmentLines.Nth(0).InnerTextAsync());
        Assert.Matches(@"P0008 食器用洗剤 詰替\s+6", await shipmentLines.Nth(1).InnerTextAsync());

        await page.GetByRole(AriaRole.Button, new() { Name = "確定する", Exact = true }).ClickAsync();
        await page.GetByText("出荷済みにしました").WaitForAsync();
        Assert.Equal("出荷済み", await page.GetByTestId("shipment-status").InnerTextAsync());

        // 出荷待ちに戻ると、その出荷は消えている
        // (見出しは、一覧を読み終える前から出ている。一覧を読み終えると「最新にする」が出るので、それを待ってから数える)
        await page.GetByRole(AriaRole.Link, new() { Name = "出荷待ちに戻る" }).ClickAsync();
        await page.Heading("出荷待ち").WaitForAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "最新にする" }).WaitForAsync();
        Assert.Equal(0, await card.CountAsync());

        // 窓口:ログインしたままの得意先Aの担当が、画面を開き直すと、その注文が「受付」から「出荷済み」に変わっている
        await page.GotoAsync(fixture.PortalUrl + "/orders");
        await page.Heading("注文の状況").WaitForAsync();
        Assert.Equal("みなも東町ストア 様", await page.GetByTestId("customer-name").InnerTextAsync());
        var partnerRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = orderNumber });
        await partnerRow.WaitForAsync();
        var partnerRowText = await partnerRow.InnerTextAsync();
        Assert.Contains("出荷済み", partnerRowText);
        Assert.DoesNotContain("受付", partnerRowText);
        Assert.Contains("緑茶 500ml × 24", partnerRowText);

        // 窓口:得意先Bの担当には、その注文は見えない(自分の会社の注文だけ)
        await page.SignOutAsync();
        await page.SignInAsync(fixture.PortalUrl, SampleAccounts.PartnerB);
        await page.Heading("注文の状況").WaitForAsync();
        Assert.Equal("食堂みなも亭 様", await page.GetByTestId("customer-name").InnerTextAsync());
        Assert.Equal(0, await page.GetByText(orderNumber).CountAsync());

        // 事務:ログインしたままの画面に戻ると、一覧でも「出荷済み」になっている
        // (3つのアプリに同じブラウザでログインしていても、クッキーが混ざらない)
        await page.GotoAsync(fixture.OfficeUrl + "/sales-orders");
        await page.Heading("受注の一覧").WaitForAsync();
        var officeRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = orderNumber });
        await officeRow.WaitForAsync();
        var officeRowText = await officeRow.InnerTextAsync();
        Assert.Contains("みなも東町ストア", officeRowText);
        Assert.Contains("出荷済み", officeRowText);
    });
}
