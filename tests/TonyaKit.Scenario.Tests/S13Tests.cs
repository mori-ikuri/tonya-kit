using System.Text.RegularExpressions;
using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// S13(docs/04-scenario.md)の、入金の画面の部分:振込手数料が差し引かれた入金を消し込める。差額が手数料として記録され、
/// 売掛の残高が0になる。筋書きの S13 は、得意先A(20日締め)の 1/29 の入金だが、得意先Aの締め請求は、ほかの筋書き
/// (S02・S11 など)とぶつかるので、期1の通しの筋書き(別の舞台)で確かめる。ここでは、得意先C(都度請求)の請求書で確かめる。
/// 日付は、ほかの筋書きが使っていない 1/21(木)と 1/27(水)。商品は、ほかの筋書きが使っていない、さば水煮缶とトイレットペーパー。
/// 得意先Cの請求書は、S07 も出す(筋書きの順しだいで、残りのある請求書として残っている)。入金の登録の画面は、はじめから、
/// 残りのある請求書の全部に、残りの全部を当てる形で出るので、その全部に、手数料を差し引いた入金を消し込む
/// (売掛が0になることを、筋書きの順に頼らずに確かめるため)。
/// 「入金を登録する」を押すと、登録する中身を確かめる1枚が出るので、中身を確かめてから「登録する」を押す
/// (登録した入金は、書き換えも取り消しもできないため)。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed partial class S13Tests(ScenarioFixture fixture)
{
    private const string Customer = "C0003 みなも西口商店";

    /// <summary>振込手数料(入金で差し引かれていた額)。</summary>
    private const decimal TransferFee = 660m;

    [Fact(DisplayName = "S13 振込手数料が差し引かれた入金を、得意先C(都度請求)の請求書に消し込める。「入金を登録する」を押すと、登録する中身を確かめる1枚が出て、「登録する」で登録する。差額が手数料として記録され、入金の画面の売掛の残高が0になり、請求書の画面に入金と残り0が出る")]
    public Task Payment_net_of_the_transfer_fee_settles_the_receivable() => fixture.RunAsync("S13", async page =>
    {
        // 1/21(木):得意先Cに、さば水煮缶(8%)とトイレットペーパー(10%)を出荷して、都度請求の請求書を出す
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 21, 9, 0, 0, TimeSpan.FromHours(9)));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        var (_, shipment) = await page.OrderAndShipAsync(
            fixture.OfficeUrl, fixture.WarehouseUrl, Customer, ("P0019 さば水煮缶 190g", 24), ("P0026 トイレットペーパー 12ロール", 8));
        var invoiceNumber = await page.IssuePerSaleInvoiceAsync(fixture.OfficeUrl, shipment);

        // 請求の金額:8%は 198円×24 = 4,752円(消費税 380円)、10%は 498円×8 = 3,984円(消費税 398円)で、9,514円。
        // 請求書の画面の入金の欄:まだ入金は無く、請求の残りは請求の金額のまま
        Assert.Equal("9,514円", await page.GetByTestId("invoice-total").InnerTextAsync());
        Assert.Equal(1, await page.GetByTestId("no-invoice-payments").CountAsync());
        Assert.Equal("9,514円", await page.GetByTestId("invoice-open-amount").InnerTextAsync());

        // 1/27(水):振込手数料が差し引かれた入金があった。事務のホームのリンクから、入金の画面を開く
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 27, 10, 0, 0, TimeSpan.FromHours(9)));
        await page.OpenOfficeHomeAsync(fixture.OfficeUrl);
        await page.GetByRole(AriaRole.Link, new() { Name = "入金", Exact = true }).ClickAsync();
        await page.Heading("入金").WaitForAsync();

        // 得意先Cの売掛:請求の残りに、この請求書の 9,514円が入っている(S07 の請求書が残っていれば、それも)
        var receivable = page.GetByTestId("receivable").Filter(new() { HasText = Customer });
        Assert.True(PageExtensions.ParseYen(await receivable.GetByTestId("open-invoice-amount").InnerTextAsync()) >= 9_514m);

        // 入金の登録の画面:入金日は、はじめから今日
        await page.GetByRole(AriaRole.Link, new() { Name = "入金を登録する" }).ClickAsync();
        await page.Heading("入金の登録").WaitForAsync();
        Assert.Equal("2027-01-27", await page.GetByLabel("入金日").InputValueAsync());

        // 得意先Cを選ぶと、残りのある請求書が出る。はじめから、どの請求書にも、残りの全部を当てる形
        await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = Customer });
        await page.GetByTestId("target-customer").Filter(new() { HasText = Customer }).WaitForAsync();
        var invoiceRow = page.GetByTestId("open-invoice").Filter(new() { HasText = invoiceNumber });
        Assert.Equal(
            $"{invoiceNumber} 2027/01/21 2027/02/28 9,514円 0円 9,514円",
            Normalize(await invoiceRow.InnerTextAsync()));
        Assert.True(await invoiceRow.GetByLabel("当てる", new() { Exact = true }).IsCheckedAsync());
        Assert.Equal("9514", await invoiceRow.GetByLabel("当てる額").InputValueAsync());

        // 当てる額の合計は、残りのある請求書の残りの合計
        var openAmounts = (await page.GetByTestId("open-amount").AllInnerTextsAsync()).Select(PageExtensions.ParseYen).ToList();
        var appliedTotal = openAmounts.Sum();
        Assert.Equal(PageExtensions.Yen(appliedTotal), await page.GetByTestId("applied-total").InnerTextAsync());

        // 入金額は、請求の金額から振込手数料 660円を差し引いた額。差額は、その場で「足りない分 660円」と出る
        var receivedAmount = appliedTotal - TransferFee;
        await page.GetByLabel("入金額").FillAsync(receivedAmount.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
        await page.GetByTestId("difference").Filter(new() { HasText = "足りない分 660円" }).WaitForAsync();
        Assert.Equal(PageExtensions.Yen(receivedAmount), await page.GetByTestId("received-total").InnerTextAsync());

        // 足りない分を、手数料として記録する。「入金を登録する」を押すと、登録する中身を確かめる1枚が出る(まだ登録していない)
        await page.GetByLabel("手数料").CheckAsync();
        var openNumbers = await page.GetByTestId("open-invoice-number").AllInnerTextsAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "入金を登録する", Exact = true }).ClickAsync();

        // 確かめの1枚:得意先・入金日・入金額・繰り越しを使う額・差額と、消し込む請求書(残りのある請求書の全部に、残りの全部)・
        // 当てる額の合計と、「登録した入金は、書き換えも取り消しもできません。」が出る。場所は、入金の登録のまま
        var confirmation = page.GetByTestId("payment-confirmation");
        await confirmation.WaitForAsync();
        Assert.EndsWith("/payments/new", page.Url);
        Assert.Equal(Customer, await confirmation.GetByTestId("confirm-customer").InnerTextAsync());
        Assert.Equal("2027/01/27", await confirmation.GetByTestId("confirm-received-on").InnerTextAsync());
        Assert.Equal(PageExtensions.Yen(receivedAmount), await confirmation.GetByTestId("confirm-received-amount").InnerTextAsync());
        Assert.Equal("0円", await confirmation.GetByTestId("confirm-carry-forward-used").InnerTextAsync());
        Assert.Equal("手数料 660円", await confirmation.GetByTestId("confirm-difference").InnerTextAsync());
        var confirmedApplications =
            (await confirmation.GetByTestId("confirm-application").AllInnerTextsAsync()).Select(Normalize).ToList();
        Assert.Equal(openNumbers.Zip(openAmounts, (number, amount) => $"{number} {PageExtensions.Yen(amount)}"), confirmedApplications);
        Assert.Contains($"{invoiceNumber} 9,514円", confirmedApplications);
        Assert.Equal(PageExtensions.Yen(appliedTotal), await confirmation.GetByTestId("confirm-applied-total").InnerTextAsync());
        Assert.Equal(
            "登録した入金は、書き換えも取り消しもできません。",
            await confirmation.GetByTestId("confirm-warning").InnerTextAsync());

        // 中身を確かめて「登録する」を押すと、登録して、入金の詳しくへ移る。番号は CP、差額は手数料 660円
        await confirmation.GetByRole(AriaRole.Button, new() { Name = "登録する", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(PaymentUrl());
        var paymentNumber = await page.GetByTestId("payment-number").InnerTextAsync();
        Assert.Matches(@"^CP-2701-\d{4}$", paymentNumber);
        Assert.Equal(Customer, await page.GetByTestId("payment-customer").InnerTextAsync());
        Assert.Equal("2027/01/27", await page.GetByTestId("received-on").InnerTextAsync());
        Assert.Equal(PageExtensions.Yen(receivedAmount), await page.GetByTestId("received-amount").InnerTextAsync());
        Assert.Equal("0円", await page.GetByTestId("carry-forward-used").InnerTextAsync());
        Assert.Equal("手数料 660円", await page.GetByTestId("payment-difference").InnerTextAsync());
        Assert.Equal(PageExtensions.Yen(appliedTotal), await page.GetByTestId("applied-amount").InnerTextAsync());
        Assert.Equal(openAmounts.Count, await page.GetByTestId("payment-application").CountAsync());
        var application = page.GetByTestId("payment-application").Filter(new() { HasText = invoiceNumber });
        Assert.Equal($"{invoiceNumber} 2027/01/21 発行済み 9,514円", Normalize(await application.InnerTextAsync()));

        // 監査の記録:入金の登録(作成)。差額は、手数料として記録されている
        var audit = Assert.Single(await fixture.AuditRecordsOfAsync(paymentNumber));
        Assert.Equal(("Create", "事務(見本)"), (audit.Action, audit.ActorName));
        Assert.Contains("\"DifferenceKind\": \"Fee\"", audit.After);
        Assert.Contains("\"DifferenceAmount\": 660", audit.After);

        // 入金の画面:得意先Cの売掛の残高は0(請求の残りも、繰り越しの残りも0)。入金の一覧に、登録した入金が出る
        Assert.Equal(("0円", "0円", "0円"), await page.ReceivableOfAsync(fixture.OfficeUrl, Customer));
        var paymentRow = page.GetByTestId("payment").Filter(new() { HasText = paymentNumber });
        Assert.Equal(
            $"{paymentNumber} 2027/01/27 みなも西口商店 {PageExtensions.Yen(receivedAmount)} 0円 手数料 660円",
            Normalize(await paymentRow.InnerTextAsync()));

        // 入金の詳しくから、消し込んだ請求書の画面へ移る。入金の欄に、入金の番号・入金日・消し込んだ額と、請求の残り0が出る
        await paymentRow.GetByRole(AriaRole.Link, new() { Name = paymentNumber }).ClickAsync();
        await page.GetByTestId("payment-number").Filter(new() { HasText = paymentNumber }).WaitForAsync();
        await page.GetByTestId("payment-application").GetByRole(AriaRole.Link, new() { Name = invoiceNumber }).ClickAsync();
        await page.GetByTestId("invoice-number").Filter(new() { HasText = invoiceNumber }).WaitForAsync();
        Assert.Equal(
            [$"{paymentNumber} 2027/01/27 9,514円"],
            (await page.GetByTestId("invoice-payment").AllInnerTextsAsync()).Select(Normalize));
        Assert.Equal("9,514円", await page.GetByTestId("invoice-applied-amount").InnerTextAsync());
        Assert.Equal("0円", await page.GetByTestId("invoice-open-amount").InnerTextAsync());

        // 入金を消し込んだ請求書は、取り消しも出し直しもできない(操作を出さず、理由を出す)
        Assert.Equal(
            "入金を消し込んだ請求書は、取り消せません。(取り消して出し直すこともできません)",
            await page.GetByTestId("cancel-unavailable").InnerTextAsync());
        Assert.Equal(0, await page.GetByRole(AriaRole.Button, new() { Name = "取り消して出し直す" }).CountAsync());

        // 入金の欄の番号から、入金の詳しくへ戻れる
        await page.GetByTestId("invoice-payment").GetByRole(AriaRole.Link, new() { Name = paymentNumber }).ClickAsync();
        await page.GetByTestId("payment-number").Filter(new() { HasText = paymentNumber }).WaitForAsync();
    });

    private static string Normalize(string text) => string.Join(' ', text.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));

    /// <summary>入金の詳しくの場所。</summary>
    [GeneratedRegex("/payments/[0-9a-f-]{36}$")]
    private static partial Regex PaymentUrl();
}
