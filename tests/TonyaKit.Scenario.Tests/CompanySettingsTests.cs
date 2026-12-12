using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 会社の設定(docs/phase-1.md 1-1 の受け入れの線2)。
/// 管理者が、事務のアプリの「会社の設定」で会社名を変えると、3つのアプリの上の会社名が変わる。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class CompanySettingsTests(ScenarioFixture fixture)
{
    private const string OriginalName = "株式会社みなも商会";
    private const string NewName = "株式会社みなも商事";

    [Fact(DisplayName = "管理者が会社の設定で会社名を変えると、3つのアプリの上の会社名が変わる")]
    public Task Changing_the_company_name_changes_the_three_apps() => fixture.RunAsync("company-settings", async page =>
    {
        try
        {
            // 事務:管理者が、ホームのリンクから「会社の設定」を開く。見本の中身が出ている
            await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Admin);
            await page.Heading("ホーム").WaitForAsync();
            await page.GetByRole(AriaRole.Link, new() { Name = "会社の設定" }).ClickAsync();
            await page.Heading("会社の設定").WaitForAsync();
            Assert.Equal(OriginalName, await page.GetByLabel("会社名").InputValueAsync());
            Assert.Equal("T0000000000001", await page.GetByLabel("登録番号").InputValueAsync());
            Assert.Equal("Floor", await page.GetByLabel("端数処理").InputValueAsync());

            // 会社名・電話・端数処理を変えて、保存する
            await page.GetByLabel("会社名").FillAsync(NewName);
            await page.GetByLabel("電話").FillAsync("000-1111-2222");
            await page.GetByLabel("端数処理").SelectOptionAsync(new SelectOptionValue { Label = "四捨五入" });
            await page.GetByRole(AriaRole.Button, new() { Name = "保存する" }).ClickAsync();
            await page.GetByTestId("notice").WaitForAsync();

            // 事務:保存した画面の上の帯が、すぐに変わる
            await page.GetByTestId("company-name").Filter(new() { HasText = NewName }).WaitForAsync();

            // 開き直しても、変えた中身のまま(入力の欄は、読み終えてから出る)
            await page.ReloadAsync();
            await page.Heading("会社の設定").WaitForAsync();
            Assert.Equal(NewName, await page.GetByLabel("会社名").InputValueAsync());
            Assert.Equal("000-1111-2222", await page.GetByLabel("電話").InputValueAsync());
            Assert.Equal("HalfUp", await page.GetByLabel("端数処理").InputValueAsync());

            // 倉庫と取引先の窓口:次に開いた画面の上の帯が、新しい会社名になっている
            await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
            await page.Heading("出荷待ち").WaitForAsync();
            Assert.Equal(NewName, await page.GetByTestId("company-name").InnerTextAsync());

            await page.SignInAsync(fixture.PortalUrl, SampleAccounts.PartnerA);
            await page.Heading("注文の状況").WaitForAsync();
            Assert.Equal(NewName, await page.GetByTestId("company-name").InnerTextAsync());
        }
        finally
        {
            // ほかの筋書きのために、見本の中身に戻す(筋書きのテストは、同じDBを使い回す)
            await fixture.ExecuteSqlAsync(
                $"UPDATE company_settings SET company_name = '{OriginalName}', phone = '000-0000-0000', rounding_mode = 'Floor'");
        }
    });

    [Fact(DisplayName = "管理者でない事務の人には、会社の設定は開けない(入口も出ない)")]
    public Task Office_clerk_cannot_open_company_settings() => fixture.RunAsync("company-settings-denied", async page =>
    {
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.Heading("ホーム").WaitForAsync();
        Assert.Equal(0, await page.GetByRole(AriaRole.Link, new() { Name = "会社の設定" }).CountAsync());

        await page.GotoAsync(fixture.OfficeUrl + "/settings/company");
        await page.Heading("この画面は開けません").WaitForAsync();
        Assert.Equal(0, await page.GetByLabel("会社名").CountAsync());

        // ログインしていない人は、これまでどおり、ログインの画面に送られる
        await page.SignOutAsync();
        await page.GotoAsync(fixture.OfficeUrl + "/settings/company");
        await page.Heading("ログイン").WaitForAsync();
    });
}
