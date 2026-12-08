using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 時計の差し替え(docs/phase-1.md 1-1 の受け入れの線1)。
/// 筋書きのテストで、時計を決めた日付にでき、進められる。3つのアプリとも同じ日付になる。
/// 上の帯の日付は、画面を移るたびと、開いたままの画面では1分ごとに、読み直す(対話型の事務と倉庫)。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class ClockTests(ScenarioFixture fixture)
{
    [Fact(DisplayName = "時計を決めて進めると、受注日がその日になる(3つのアプリで同じ日付)")]
    public Task Setting_and_advancing_the_clock_sets_the_order_date() => fixture.RunAsync("clock", async page =>
    {
        // 1/4(月)の朝9時(日本時間)にする。ログインは、時計を決めてからする
        // (ログインの期限は、アプリの時計で数えるので、決める前にログインすると、期限が合わなくなる)
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(9)));
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        await page.SignInAsync(fixture.PortalUrl, SampleAccounts.PartnerA);
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);

        // 事務:得意先Aの受注を確定する
        var first = await ConfirmOrderAsync(page);

        await ExpectOrderDatesAsync(page, "2027/01/04(月)", (first, "2027/01/04"));

        // 1日進めて、1/5(火)にする。もう1件の受注は、その日の受注日になり、前の受注の受注日は変わらない
        fixture.Clock.Advance(TimeSpan.FromDays(1));
        await page.GotoAsync(fixture.OfficeUrl + "/sales-orders");
        var second = await ConfirmOrderAsync(page);

        await ExpectOrderDatesAsync(page, "2027/01/05(火)", (first, "2027/01/04"), (second, "2027/01/05"));
    });

    [Fact(DisplayName = "画面を移ると、上の帯の日付を読み直す(事務のアプリで、開いたままの画面からリンクで移る)")]
    public Task Moving_to_another_page_rereads_the_header_date() => fixture.RunAsync("clock-navigation", async page =>
    {
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(9)));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.GotoAsync(fixture.OfficeUrl + "/sales-orders");
        await page.Heading("受注の一覧").WaitForAsync();
        Assert.Equal("2027/01/04(月)", await page.GetByTestId("today").InnerTextAsync());
        await MarkAsNotReloadedAsync(page);

        // 画面を開いたまま、日付が変わる。読み込み直さずに、リンクで別の画面に移る
        fixture.Clock.Advance(TimeSpan.FromDays(1));
        await page.GetByRole(AriaRole.Link, new() { Name = "受注を登録する" }).ClickAsync();
        await page.Heading("受注の登録").WaitForAsync();

        Assert.Equal("2027/01/05(火)", await page.GetByTestId("today").InnerTextAsync());
        Assert.True(await WasNotReloadedAsync(page), "画面を読み込み直さずに、移ったこと");
    });

    [Fact(DisplayName = "開いたままの画面でも、1分ごとに上の帯の日付を読み直す(事務と倉庫)")]
    public Task Open_pages_reread_the_header_date_every_minute() => fixture.RunAsync("clock-open-page", async office =>
    {
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(9)));
        await office.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await office.GotoAsync(fixture.OfficeUrl + "/sales-orders");
        await office.Heading("受注の一覧").WaitForAsync();

        var warehouse = await office.Context.NewPageAsync();
        await warehouse.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        await warehouse.GotoAsync(fixture.WarehouseUrl + "/shipments");
        await warehouse.Heading("出荷待ち").WaitForAsync();

        IPage[] pages = [office, warehouse];
        foreach (var page in pages)
        {
            Assert.Equal("2027/01/04(月)", await page.GetByTestId("today").InnerTextAsync());
            await MarkAsNotReloadedAsync(page);
        }

        // 画面を開いたまま、日付が変わる(夜中の0時をまたいだときと同じ)。画面は、何も操作しない
        fixture.Clock.Advance(TimeSpan.FromDays(1));

        // 1分ごとの読み直しで、どちらの画面も、次の日になる(1分と、少しのゆとりを待つ)
        foreach (var page in pages)
        {
            await page.GetByTestId("today")
                .Filter(new() { HasText = "2027/01/05(火)" })
                .WaitForAsync(new() { Timeout = 90_000 });
            Assert.True(await WasNotReloadedAsync(page), "画面を読み込み直さずに、日付が変わったこと");
        }
    });

    /// <summary>画面に印をつける。読み込み直すと、印は消える。</summary>
    private static Task MarkAsNotReloadedAsync(IPage page) => page.EvaluateAsync("() => { window.tonyakitNotReloaded = true; }");

    private static Task<bool> WasNotReloadedAsync(IPage page) =>
        page.EvaluateAsync<bool>("() => window.tonyakitNotReloaded === true");

    /// <summary>事務のアプリで、得意先A(取引先の窓口の担当がいる)の受注を登録して確定し、受注番号を返す。</summary>
    private static async Task<string> ConfirmOrderAsync(IPage page)
    {
        await page.GetByRole(AriaRole.Link, new() { Name = "受注を登録する" }).ClickAsync();
        await page.Heading("受注の登録").WaitForAsync();
        await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = "C0001 みなも東町ストア" });
        var line = page.GetByTestId("order-line").Nth(0);
        await line.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = "P0002 麦茶 2L" });
        await line.GetByLabel("数量").FillAsync("6");

        await page.GetByRole(AriaRole.Button, new() { Name = "確定する" }).ClickAsync();
        await page.GetByText("確定しました").WaitForAsync();
        return await page.GetByTestId("order-number").InnerTextAsync();
    }

    /// <summary>
    /// 3つのアプリの上の帯の「今日」が、どれも同じ日付で、受注の日付が、それぞれの画面で同じに見えることを確かめる。
    /// (事務の受注の一覧の受注日・倉庫の出荷待ちの受注日・取引先の窓口の注文日)
    /// </summary>
    private async Task ExpectOrderDatesAsync(IPage page, string today, params (string Number, string Date)[] orders)
    {
        // 事務:受注の一覧
        await page.GotoAsync(fixture.OfficeUrl + "/sales-orders");
        await page.Heading("受注の一覧").WaitForAsync();
        Assert.Equal(today, await page.GetByTestId("today").InnerTextAsync());
        foreach (var (number, date) in orders)
        {
            Assert.Contains(date, await page.GetByRole(AriaRole.Row).Filter(new() { HasText = number }).InnerTextAsync());
        }

        // 倉庫:出荷待ち(「受注 番号(受注日)」と出る)
        await page.GotoAsync(fixture.WarehouseUrl + "/shipments");
        await page.Heading("出荷待ち").WaitForAsync();
        Assert.Equal(today, await page.GetByTestId("today").InnerTextAsync());
        foreach (var (number, date) in orders)
        {
            Assert.Contains(
                $"受注 {number}({date})",
                await page.GetByTestId("shipment-card").Filter(new() { HasText = number }).InnerTextAsync());
        }

        // 取引先の窓口:得意先Aの担当の、注文の状況
        await page.GotoAsync(fixture.PortalUrl + "/orders");
        await page.Heading("注文の状況").WaitForAsync();
        Assert.Equal(today, await page.GetByTestId("today").InnerTextAsync());
        foreach (var (number, date) in orders)
        {
            Assert.Contains(date, await page.GetByRole(AriaRole.Row).Filter(new() { HasText = number }).InnerTextAsync());
        }

        // 事務に戻っておく(次の受注を登録するため)
        await page.GotoAsync(fixture.OfficeUrl + "/sales-orders");
        await page.Heading("受注の一覧").WaitForAsync();
    }
}
