using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>筋書きの中で何度も出てくる操作。</summary>
internal static class PageExtensions
{
    /// <summary>ログインの画面で、利用者名とパスワードを入れて送る(結果は待たない)。</summary>
    public static async Task SubmitSignInAsync(this IPage page, string userName, string password = SampleAccounts.Password)
    {
        await page.GetByLabel("利用者名").FillAsync(userName);
        await page.GetByLabel("パスワード").FillAsync(password);
        await page.GetByRole(AriaRole.Button, new() { Name = "ログインする" }).ClickAsync();
    }

    /// <summary>見本の利用者でログインする。ログインできるまで待つ。</summary>
    public static async Task SignInAsync(this IPage page, string baseUrl, string userName)
    {
        await page.GotoAsync(baseUrl + "/login");
        await page.SubmitSignInAsync(userName);

        // ログインできたら、上の帯に「ログアウト」が出る
        await page.SignOutButton().WaitForAsync();
    }

    public static async Task SignOutAsync(this IPage page)
    {
        await page.SignOutButton().ClickAsync();
        await page.Heading("ログイン").WaitForAsync();
    }

    public static ILocator SignOutButton(this IPage page) =>
        page.GetByRole(AriaRole.Button, new() { Name = "ログアウト" });

    public static ILocator Heading(this IPage page, string name) =>
        page.GetByRole(AriaRole.Heading, new() { Name = name, Exact = true });

    /// <summary>アプリの中の場所(パスと問い合わせ)。</summary>
    public static string PathAndQuery(this IPage page) => new Uri(page.Url).PathAndQuery;
}
