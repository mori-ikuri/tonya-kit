using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>3つのアプリの入口(ログインとログアウト)。</summary>
[Collection(ScenarioCollection.Name)]
public sealed class SignInTests(ScenarioFixture fixture)
{
    [Fact(DisplayName = "見本の利用者5人が、それぞれのアプリにログインできる")]
    public Task Sample_users_can_sign_in_to_their_apps() => fixture.RunAsync("sign-in-sample-users", async page =>
    {
        (string BaseUrl, string UserName, string AppName, string DisplayName, string Heading)[] cases =
        [
            (fixture.OfficeUrl, SampleAccounts.Office, "事務", "事務(見本)", "ホーム"),
            (fixture.OfficeUrl, SampleAccounts.Admin, "事務", "管理者(見本)", "ホーム"),
            (fixture.WarehouseUrl, SampleAccounts.Warehouse, "倉庫", "倉庫(見本)", "出荷待ち"),
            (fixture.PortalUrl, SampleAccounts.PartnerA, "取引先の窓口", "得意先Aの担当(見本)", "注文の状況"),
            (fixture.PortalUrl, SampleAccounts.PartnerB, "取引先の窓口", "得意先Bの担当(見本)", "注文の状況"),
        ];

        foreach (var (baseUrl, userName, appName, displayName, heading) in cases)
        {
            await page.SignInAsync(baseUrl, userName);
            await page.Heading(heading).WaitForAsync();

            // 画面の上の帯に、会社の設定から読んだ会社名と、アプリの名前と、利用者の名前が出る
            Assert.Equal("株式会社みなも商会", await page.GetByTestId("company-name").InnerTextAsync());
            Assert.Equal(appName, await page.GetByTestId("app-name").InnerTextAsync());
            Assert.Equal(displayName, await page.GetByTestId("user-name").InnerTextAsync());

            await page.SignOutAsync();
        }
    });

    [Fact(DisplayName = "ログインしていないと、ログインの画面に送られ、ログインすると元の場所に戻る")]
    public Task Anonymous_visitor_is_sent_to_sign_in_and_back() => fixture.RunAsync("sign-in-return", async page =>
    {
        await page.GotoAsync(fixture.OfficeUrl + "/sales-orders/new");
        await page.Heading("ログイン").WaitForAsync();
        Assert.StartsWith("/login", page.PathAndQuery());

        await page.SubmitSignInAsync(SampleAccounts.Office);

        await page.Heading("受注の登録").WaitForAsync();
        Assert.Equal("/sales-orders/new", page.PathAndQuery());
    });

    [Fact(DisplayName = "ログインのあとに、よそのサイトへは送られない")]
    public Task Sign_in_does_not_redirect_to_another_site() => fixture.RunAsync("sign-in-open-redirect", async page =>
    {
        // 戻る場所は、URLで渡される。よそのサイトを指していても、アプリの最初のページ(事務は、ホーム)に行く。
        // (example.com は、見本のための名前。うまく動いていれば、そこへはつなぎに行かない)
        foreach (var returnUrl in new[] { "https://example.com/", "//example.com/", "/\\example.com/" })
        {
            await page.GotoAsync($"{fixture.OfficeUrl}/login?ReturnUrl={Uri.EscapeDataString(returnUrl)}");
            await page.SubmitSignInAsync(SampleAccounts.Office);

            await page.Heading("ホーム").WaitForAsync();
            Assert.StartsWith(fixture.OfficeUrl, page.Url);
            Assert.Equal("/", page.PathAndQuery());

            await page.SignOutAsync();
        }
    });

    [Fact(DisplayName = "別のアプリの利用者と、まちがったパスワードでは、入れない")]
    public Task Wrong_app_or_wrong_password_is_rejected() => fixture.RunAsync("sign-in-rejected", async page =>
    {
        // 倉庫の利用者は、事務のアプリに入れない
        await page.GotoAsync(fixture.OfficeUrl + "/login");
        await page.SubmitSignInAsync(SampleAccounts.Warehouse);
        await page.GetByText("この利用者は、このアプリを使えません。").WaitForAsync();

        // 事務の利用者は、取引先の窓口に入れない
        await page.GotoAsync(fixture.PortalUrl + "/login");
        await page.SubmitSignInAsync(SampleAccounts.Office);
        await page.GetByText("この利用者は、このアプリを使えません。").WaitForAsync();

        // パスワードがちがう。打ったパスワードは、画面に書き戻さない
        await page.GotoAsync(fixture.OfficeUrl + "/login");
        await page.SubmitSignInAsync(SampleAccounts.Office, "chigau-password");
        await page.GetByText("利用者名かパスワードが違います。").WaitForAsync();
        Assert.Equal("", await page.GetByLabel("パスワード").InputValueAsync());
        Assert.DoesNotContain("chigau-password", await page.ContentAsync());

        // どれも、ログインできていない
        await page.GotoAsync(fixture.OfficeUrl + "/");
        await page.Heading("ログイン").WaitForAsync();
        Assert.Equal(0, await page.SignOutButton().CountAsync());
    });

    [Fact(DisplayName = "長すぎる利用者名(ひらがな257文字・英字300文字)でも、3つのアプリのログインの画面は、エラーの画面にならず「利用者名かパスワードが違います。」を出す")]
    public Task Too_long_user_name_shows_the_usual_message() => fixture.RunAsync("sign-in-too-long", async page =>
    {
        // ランタイム 10.0.16 から、ASCII でない文字を含む、256 文字より長い名前は、Identity の名前の正規化で例外になる。
        // ログインの入口で、Identity に渡す前に断る。256 文字ちょうど(境目)は Identity に渡り、その利用者はいないので、同じ失敗になる
        string[] userNames = [new string('あ', 257), new string('あ', 256), new string('a', 300)];
        foreach (var baseUrl in new[] { fixture.OfficeUrl, fixture.WarehouseUrl, fixture.PortalUrl })
        {
            foreach (var userName in userNames)
            {
                await page.GotoAsync(baseUrl + "/login");
                var response = await page.RunAndWaitForResponseAsync(
                    () => page.SubmitSignInAsync(userName),
                    response => response.Request.Method == "POST");

                // エラーの画面(500)ではなく、ログインの画面に、いつもの失敗の文が出る
                Assert.Equal(200, response.Status);
                await page.Heading("ログイン").WaitForAsync();
                await page.GetByText("利用者名かパスワードが違います。").WaitForAsync();
                Assert.Equal(0, await page.SignOutButton().CountAsync());
            }
        }
    });

    [Fact(DisplayName = "ログアウトすると、画面は見えなくなる")]
    public Task Signed_out_user_cannot_see_pages() => fixture.RunAsync("sign-out", async page =>
    {
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        await page.Heading("出荷待ち").WaitForAsync();

        await page.SignOutAsync();

        await page.GotoAsync(fixture.WarehouseUrl + "/shipments");
        await page.Heading("ログイン").WaitForAsync();
        Assert.StartsWith("/login", page.PathAndQuery());
    });
}
