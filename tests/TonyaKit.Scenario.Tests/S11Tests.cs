using System.Globalization;
using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// S11(docs/04-scenario.md):1/20(水)、得意先Aの締め。請求書を発行する。
/// 8%と10%が区分される。消費税額が、税率ごとに1回だけ端数処理される。登録番号が載る。返品と直しが反映される。写しが保存される。
/// 筋書きのテストは同じDBを使い、走る順番も決まっていないので、請求書に入れる売上・直し(赤黒)・返品も、この筋書きの中で立てる。
/// 得意先Aには、ほかの筋書き(S00・S02・S09・S10)の売上も立つので、請求書に入るほかの売上は数に入れずに確かめる
/// (この筋書きの売上の行と、画面に出た行から、税率ごとの合計と消費税額を確かめる)。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class S11Tests(ScenarioFixture fixture)
{
    private const string GreenTea = "P0001 緑茶 500ml";
    private const string Soda = "P0013 炭酸水 500ml";
    private const string Detergent = "P0008 食器用洗剤 詰替";

    [Fact(DisplayName = "S11 得意先Aの20日締めの請求書で、8%と10%が区分され、消費税額が税率ごとに1回だけ端数処理され、登録番号が載り、返品と直しが反映され、写しが保存される")]
    public Task Closing_invoice_for_customer_a() => fixture.RunAsync("S11", async page =>
    {
        // 1/12(火):得意先Aに、緑茶(8%)・炭酸水(8%・得意先Aの単価70.50円)・食器用洗剤(10%)を出荷する
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 12, 9, 0, 0, TimeSpan.FromHours(9)));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        var (_, shipmentNumber) = await page.OrderAndShipAsync(
            fixture.OfficeUrl, fixture.WarehouseUrl, "C0001 みなも東町ストア", (GreenTea, 24), (Soda, 3), (Detergent, 24));

        // 1/14(木):食器用洗剤は170円の約束だったと分かり、赤黒で直す(赤と黒の日付は、元の売上の日の1/12)
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 14, 10, 0, 0, TimeSpan.FromHours(9)));
        var saleNumber = await page.OpenSaleOfShipmentAsync(fixture.OfficeUrl, shipmentNumber);
        var (reversalNumber, correctionNumber) = await page.CorrectFromOpenSaleAsync(Detergent, "170");

        // 1/19(火):食器用洗剤が6個返ってくる。直したあとの正しい伝票(黒)から返品を立てる
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 19, 10, 0, 0, TimeSpan.FromHours(9)));
        await page.OpenSaleAsync(fixture.OfficeUrl, correctionNumber);
        var returnNumber = await page.ReturnFromOpenSaleAsync(Detergent, 6);

        // 1/20(水):締めの日。請求の画面に、得意先Aの20日締めが出る(期間は 12/21〜1/20)
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 20, 9, 0, 0, TimeSpan.FromHours(9)));
        await page.GotoAsync(fixture.OfficeUrl + "/billing");
        await page.Heading("請求").WaitForAsync();
        var target = page.GetByTestId("closing-target").Filter(new() { HasText = "C0001 みなも東町ストア" });
        var targetText = await target.InnerTextAsync();
        Assert.Contains("20日締め", targetText);
        Assert.Contains("2026/12/21〜2027/01/20", targetText);

        // 請求書を出す。確かめの画面に、この筋書きの売上(元・赤・黒・返品)が、入れる売上として出る
        var (invoiceNumber, includedSales) = await page.IssueClosingInvoiceAsync(fixture.OfficeUrl, "C0001 みなも東町ストア");
        Assert.Matches(@"^IV-2701-\d{4}$", invoiceNumber);
        Assert.Contains(includedSales, sale => sale.StartsWith(saleNumber, StringComparison.Ordinal) && sale.Contains("出荷"));
        Assert.Contains(includedSales, sale => sale.StartsWith(reversalNumber, StringComparison.Ordinal) && sale.Contains("赤(取り消し)"));
        Assert.Contains(includedSales, sale => sale.StartsWith(correctionNumber, StringComparison.Ordinal) && sale.Contains("黒(正しい伝票)"));
        Assert.Contains(includedSales, sale => sale.StartsWith(returnNumber, StringComparison.Ordinal) && sale.Contains("返品"));

        // 請求書の画面:締めの日・期間・期日、宛名(請求先の住所)、発行元と登録番号
        Assert.Equal("発行済み", await page.GetByTestId("invoice-status").InnerTextAsync());
        Assert.Equal("2027/01/20", await page.GetByTestId("issue-date").InnerTextAsync());
        Assert.Equal("2027/01/20", await page.GetByTestId("closing-date").InnerTextAsync());
        Assert.Equal("2026/12/21〜2027/01/20", await page.GetByTestId("closing-period").InnerTextAsync());
        Assert.Equal("2027/02/28", await page.GetByTestId("due-date").InnerTextAsync());
        Assert.Matches(@"^みなも東町ストア 御中\s+〒000-0000 架空県みなも市東町1-1$", await page.GetByTestId("recipient").InnerTextAsync());
        Assert.StartsWith("株式会社みなも商会", await page.GetByTestId("issuer").InnerTextAsync());
        Assert.Equal("T0000000000001", await page.GetByTestId("registration-number").InnerTextAsync());

        // 返品と直しが反映される:元の売上・赤(マイナス)・黒(直した単価)・返品(マイナス。元の売上は黒)が、行として載る
        var lines = await InvoiceLinesAsync(page);
        Assert.Equal(
            [
                $"{saleNumber} 出荷|{GreenTea} ※|24|89.5円|2,148円|8%",
                $"{saleNumber} 出荷|{Soda} ※|3|70.5円|211円|8%",
                $"{saleNumber} 出荷|{Detergent}|24|178円|4,272円|10%",
                $"{reversalNumber} 赤(取り消し) 元の売上 2027/01/12 {saleNumber}|{GreenTea} ※|-24|89.5円|-2,148円|8%",
                $"{reversalNumber} 赤(取り消し) 元の売上 2027/01/12 {saleNumber}|{Soda} ※|-3|70.5円|-211円|8%",
                $"{reversalNumber} 赤(取り消し) 元の売上 2027/01/12 {saleNumber}|{Detergent}|-24|178円|-4,272円|10%",
                $"{correctionNumber} 黒(正しい伝票) 元の売上 2027/01/12 {saleNumber}|{GreenTea} ※|24|89.5円|2,148円|8%",
                $"{correctionNumber} 黒(正しい伝票) 元の売上 2027/01/12 {saleNumber}|{Soda} ※|3|70.5円|211円|8%",
                $"{correctionNumber} 黒(正しい伝票) 元の売上 2027/01/12 {saleNumber}|{Detergent}|24|170円|4,080円|10%",
                $"{returnNumber} 返品 元の売上 2027/01/12 {correctionNumber}|{Detergent}|-6|170円|-1,020円|10%",
            ],
            lines
                .Where(line => line.Slip.Split(' ')[0] is var number
                    && (number == saleNumber || number == reversalNumber || number == correctionNumber || number == returnNumber))
                .Select(line => $"{line.Slip}|{line.Content}|{line.Quantity}|{line.UnitPrice}|{line.Amount}|{line.Rate}"));

        // 返品と赤の日付は、行の日付の欄に出る(返品は返品の日、赤と黒は元の売上の日)
        Assert.Equal("2027/01/19", lines.Single(line => line.Slip.StartsWith(returnNumber, StringComparison.Ordinal)).Date);
        Assert.All(
            lines.Where(line => line.Slip.StartsWith(reversalNumber, StringComparison.Ordinal)),
            line => Assert.Equal("2027/01/12", line.Date));

        // 8%と10%が区分される:どの行も、軽減税率の行(8%)にだけ印(※)が付く
        Assert.All(lines, line => Assert.Equal(line.Rate == "8%", line.Content.EndsWith(" ※", StringComparison.Ordinal)));

        // 税率ごとの合計は、その税率の行の金額(返品と赤はマイナス)の差し引き。
        // 消費税額は、その合計に1回だけ税率をかけ、端数を切り捨てる(行ごとに計算して足し上げない)
        var taxes = await TaxesAsync(page);
        Assert.Equal(["10%", "8%(軽減税率)"], taxes.Select(tax => tax.Rate));
        foreach (var (label, rate) in new[] { ("10%", 0.10m), ("8%", 0.08m) })
        {
            var tax = taxes.Single(tax => tax.Rate.StartsWith(label, StringComparison.Ordinal));
            var taxable = lines.Where(line => line.Rate == label).Sum(line => Yen(line.Amount));
            Assert.Equal(taxable, tax.Taxable);
            Assert.Equal(Math.Floor(taxable * rate), tax.Tax);
        }

        Assert.Equal(
            taxes.Sum(tax => tax.Taxable) + taxes.Sum(tax => tax.Tax),
            Yen(await page.GetByTestId("invoice-total").InnerTextAsync()));
        Assert.Contains("端数処理:切り捨て", await page.GetByTestId("tax-note").InnerTextAsync());

        // 写しが保存される:写しは、発行した時の請求書のファイル(HTML)。書類の保存から開く
        var copyPath = await page.GetByTestId("copy-link").GetAttributeAsync("href");
        var copy = await page.Context.APIRequest.GetAsync($"{fixture.OfficeUrl}/{copyPath}");
        Assert.Equal(200, copy.Status);
        Assert.Equal("text/html; charset=utf-8", copy.Headers["content-type"]);
        Assert.StartsWith("default-src 'none'", copy.Headers["content-security-policy"]);
        var html = await copy.TextAsync();
        Assert.Contains($"<title>請求書 {invoiceNumber}</title>", html);
        Assert.Contains("登録番号 T0000000000001", html);
        Assert.Contains("<p class=\"customer\">みなも東町ストア 御中</p>", html);
        Assert.Contains("<td>8%(軽減税率)</td>", html);
        Assert.Contains("<td>10%</td>", html);
        Assert.Contains($"元の売上 2027/01/12 {correctionNumber}", html);
        foreach (var tax in taxes)
        {
            Assert.Contains(
                $"<td class=\"number\">{tax.Taxable.ToString("#,0", CultureInfo.InvariantCulture)}円</td>"
                + $"<td class=\"number\">{tax.Tax.ToString("#,0", CultureInfo.InvariantCulture)}円</td>",
                html);
        }

        // 監査の記録:だれが請求書を発行したか
        var audit = Assert.Single(await fixture.AuditRecordsOfAsync(invoiceNumber));
        Assert.Equal(("Issue", "事務(見本)"), (audit.Action, audit.ActorName));
    });

    /// <summary>請求書の画面の行(日付・伝票・内容・数量・単価・金額・税率。画面に出たままの文字)。</summary>
    private static async Task<IReadOnlyList<InvoiceLine>> InvoiceLinesAsync(IPage page)
    {
        var rows = page.GetByTestId("invoice-line");
        var lines = new List<InvoiceLine>();
        for (var i = 0; i < await rows.CountAsync(); i++)
        {
            var cells = await rows.Nth(i).Locator("td").AllInnerTextsAsync();
            lines.Add(new InvoiceLine(
                cells[0], string.Join(' ', cells[1].Split(default(char[]), StringSplitOptions.RemoveEmptyEntries)),
                cells[2], cells[3], cells[4], cells[5], cells[6]));
        }

        return lines;
    }

    /// <summary>請求書の画面の、税率ごとの合計(税率・合計(税抜)・消費税額)。</summary>
    private static async Task<IReadOnlyList<(string Rate, decimal Taxable, decimal Tax)>> TaxesAsync(IPage page)
    {
        var rows = page.GetByTestId("invoice-tax");
        var taxes = new List<(string, decimal, decimal)>();
        for (var i = 0; i < await rows.CountAsync(); i++)
        {
            var cells = await rows.Nth(i).Locator("td").AllInnerTextsAsync();
            taxes.Add((cells[0], Yen(cells[1]), Yen(cells[2])));
        }

        return taxes;
    }

    /// <summary>画面の金額(例:-2,148円)を、数にする。</summary>
    private static decimal Yen(string text) =>
        decimal.Parse(text.Replace("円", "", StringComparison.Ordinal), NumberStyles.AllowLeadingSign | NumberStyles.AllowThousands, CultureInfo.InvariantCulture);

    private sealed record InvoiceLine(
        string Date, string Slip, string Content, string Quantity, string UnitPrice, string Amount, string Rate);
}
