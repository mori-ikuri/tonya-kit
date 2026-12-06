using System.Text.RegularExpressions;
using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 更新のぶつかり:同じ下書きを2人が開いて、順に保存したとき、後の人の保存で、先の人の変更を黙って消さないこと。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class ConflictTests(ScenarioFixture fixture)
{
    private const string ConflictMessage = "ほかの人が先に更新しました。画面を読み込み直して、もう一度試してください。";

    [Fact(DisplayName = "2人が同じ下書きを開く → 片方が保存する → もう片方が保存すると、ぶつかりの文が出て、先の人の中身が残る")]
    public Task Saving_a_draft_someone_else_saved_first_shows_the_conflict() => fixture.RunAsync(
        "conflict",
        async (first, second) =>
        {
            // 用意:事務の人が、下書きを1件作る(緑茶を24)
            await first.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
            await first.GetByRole(AriaRole.Link, new() { Name = "受注を登録する" }).ClickAsync();
            await first.Heading("受注の登録").WaitForAsync();
            await first.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = "C0003 みなも西口商店" });
            await first.GetByTestId("order-line").Nth(0).GetByLabel("商品")
                .SelectOptionAsync(new SelectOptionValue { Label = "P0001 緑茶 500ml" });
            await Quantity(first).FillAsync("24");
            await SaveButton(first).ClickAsync();
            await first.GetByText("下書きで保存しました").WaitForAsync();
            await first.WaitForURLAsync(new Regex("/sales-orders/[0-9a-f-]{36}$"));
            var orderUrl = first.Url;

            // 2人(事務の人と、管理者)が、別々のブラウザで、同じ下書きを開く
            await first.GotoAsync(orderUrl);
            await first.GetByTestId("order-status").WaitForAsync();
            await second.SignInAsync(fixture.OfficeUrl, SampleAccounts.Admin);
            await second.GotoAsync(orderUrl);
            await second.GetByTestId("order-status").WaitForAsync();
            Assert.Equal("24", await Quantity(first).InputValueAsync());
            Assert.Equal("24", await Quantity(second).InputValueAsync());

            // 1人目が、数量を30に直して保存する
            await Quantity(first).FillAsync("30");
            await SaveButton(first).ClickAsync();
            await first.GetByText("下書きで保存しました").WaitForAsync();

            // 2人目が、開いたときの画面のまま、数量を12に直して保存する → ぶつかりの文が出る
            await Quantity(second).FillAsync("12");
            await SaveButton(second).ClickAsync();
            await second.GetByTestId("error").WaitForAsync();
            Assert.Equal(ConflictMessage, await second.GetByTestId("error").InnerTextAsync());
            Assert.Equal(0, await second.GetByTestId("notice").CountAsync());

            // 2人目の画面は、打った中身のまま(消えていない。自動では読み直さない)
            Assert.Equal("12", await Quantity(second).InputValueAsync());

            // 2人目が読み込み直すと、先の人の中身(30)が見える。そこから、保存できる
            await second.ReloadAsync();
            await second.GetByTestId("order-status").WaitForAsync();
            Assert.Equal(0, await second.GetByTestId("error").CountAsync());
            Assert.Equal("30", await Quantity(second).InputValueAsync());
            await Quantity(second).FillAsync("12");
            await SaveButton(second).ClickAsync();
            await second.GetByText("下書きで保存しました").WaitForAsync();
            Assert.Equal("12", await Quantity(second).InputValueAsync());

            // 確定も同じ:1人目が、古い画面(30)のまま「確定する」を押すと、ぶつかりの文が出て、下書きのまま
            await first.GetByRole(AriaRole.Button, new() { Name = "確定する" }).ClickAsync();
            await first.GetByTestId("error").WaitForAsync();
            Assert.Equal(ConflictMessage, await first.GetByTestId("error").InnerTextAsync());
            Assert.Equal("下書き", await first.GetByTestId("order-status").InnerTextAsync());
            Assert.Equal("30", await Quantity(first).InputValueAsync());

            // 1人目が読み込み直すと、2人目の中身(12)が見える。そこから、確定できる
            await first.ReloadAsync();
            await first.GetByTestId("order-status").WaitForAsync();
            Assert.Equal("下書き", await first.GetByTestId("order-status").InnerTextAsync());
            Assert.Equal("12", await Quantity(first).InputValueAsync());
            await first.GetByRole(AriaRole.Button, new() { Name = "確定する" }).ClickAsync();
            await first.GetByText("確定しました").WaitForAsync();
            Assert.Equal("確定", await first.GetByTestId("order-status").InnerTextAsync());
        });

    private static ILocator Quantity(IPage page) => page.GetByTestId("order-line").Nth(0).GetByLabel("数量");

    private static ILocator SaveButton(IPage page) => page.GetByRole(AriaRole.Button, new() { Name = "下書きで保存" });
}
