using System.Globalization;
using System.Text.RegularExpressions;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 開発の道具の add-stock(docs/phase-1.md 1-1 の手順8)。手順書と同じ命令で、テストからも在庫を足せる。
/// S07の入荷の代わりに使う口なので、筋書きのテストの舞台(<see cref="ScenarioFixture.AddStockAsync"/>)で確かめる。
/// 筋書きのテストは同じDBを使い回すので、在庫を足すのは、S07の P0012(初めの在庫が4本)ではない商品にする。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed partial class DevToolsTests(ScenarioFixture fixture)
{
    [Fact(DisplayName = "add-stock で、見本の倉庫の、その商品の棚に在庫を足せる(足した数だけ、在庫がふえる)")]
    public async Task Add_stock_adds_to_the_sample_warehouse()
    {
        // 筋書きのテストは、同じDBを使い回すので、前の数から、足した分だけふえたことを確かめる
        var before = StockAfter(await fixture.AddStockAsync("P0030", 1));
        var output = await fixture.AddStockAsync("P0030", 12);

        Assert.Contains("在庫を足しました。商品 P0030 を 12 足し、倉庫 W01 の棚 B-02 の在庫は", output);
        Assert.Equal(before + 12, StockAfter(output));
    }

    [Theory(DisplayName = "add-stock は、開発の環境のほかでは動かず、数量のまちがいや無い商品は、足さずに知らせる")]
    [InlineData("Production", "P0012", "12", "add-stock は、開発の環境(Development)でだけ動きます(今の環境:Production)。")]
    [InlineData("Development", "P0012", "0", "数量は、1以上の整数で入れてください(入れた値:0)。")]
    [InlineData("Development", "P0012", "-3", "数量は、1以上の整数で入れてください(入れた値:-3)。")]
    [InlineData("Development", "P9999", "12", "在庫を足せませんでした。商品が見つかりません。")]
    public async Task Add_stock_refuses(string environmentName, string productCode, string quantity, string expected)
    {
        var failed = await Assert.ThrowsAsync<InvalidOperationException>(
            () => fixture.RunDevToolAsync(["add-stock", productCode, quantity], environmentName));

        Assert.Contains(expected, failed.Message);
    }

    /// <summary>道具が出した文から、足したあとの在庫の数を読む。</summary>
    private static int StockAfter(string output) =>
        int.Parse(StockPattern().Match(output).Groups[1].Value, CultureInfo.InvariantCulture);

    // 「在庫は 16(使える在庫 16)」の、はじめの数
    [GeneratedRegex(@"の在庫は (\d+)\(")]
    private static partial Regex StockPattern();
}
