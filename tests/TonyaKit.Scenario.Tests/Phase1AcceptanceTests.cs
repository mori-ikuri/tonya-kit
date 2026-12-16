using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 期1の受け入れの通し(docs/phase-1.md の「区切りのmergeと、期1の受け入れ」):S01 → S02 → S11 → S13 を、1本の筋書きで通す。
/// 得意先A(C0001 みなも東町ストア。20日締め)の、注文書の取り込みから、出荷・請求・入金までの一周。
/// README の「期1の受け入れの手順」(オーナーが Windows で通す手順)と、同じ順・同じ画面の操作で通す(どちらかを直したら、もう一方も直す)。
/// 1/4(月):事務が見本の注文書(リポジトリの PDF)を取り込み、2行目の商品を直して確定する(S01)。倉庫が出荷を確定する(S02)。
/// 1/20(水):事務が、ホームの締めの予定から、得意先Aの締めの請求書を出す(S11)。
/// 1/29(金):事務が、振込手数料 660円を差し引いた入金を、登録する中身を確かめてから登録して、消し込む(S13)。差額が手数料として記録され、売掛の残高が0になる。
/// そのあと、管理者が注文書の原本を理由つきで差し替え(請求書の写しは差し替えられない)、監査の記録の画面で、取り込みの確定・入金の登録・
/// 差し替えを探す(期1-4の受け入れの線5)。
/// 得意先Aの締め請求は、ほかの筋書き(S02・S11 など)の売上とぶつかるので、ほかの筋書きと別の舞台(<see cref="AcceptanceStage"/>)で通す。
/// 舞台のDBは見本データだけから始まり、この筋書きのほかに使う筋書きは無いので、伝票の番号(どれも 0001)・在庫の数・請求書と売掛の金額を、
/// README と同じ値で確かめられる。金額は、見本の注文書の明細と、得意先Aの単価・入数・税率(docs/02-company.md の「見本データの一覧」)から、
/// この中で計算する(会社の設定の端数処理は、切り捨て)。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed partial class Phase1AcceptanceTests(AcceptanceStage stage) : IClassFixture<AcceptanceStage>
{
    private const string Customer = "C0001 みなも東町ストア";
    private const string CustomerName = "みなも東町ストア";
    private const string PdfName = "order-customer-a-2027-01-04.pdf";
    private const string PngName = "order-customer-a-2027-01-04.png";

    /// <summary>振込手数料(得意先Aの入金で、差し引かれていた額)。</summary>
    private const decimal TransferFee = 660m;

    /// <summary>管理者が、注文書の原本を差し替えるときの理由(README の手順と同じ)。</summary>
    private const string ReplaceReason = "得意先から、同じ注文書を画像でも送ってもらったため";

    private static readonly TimeSpan Japan = TimeSpan.FromHours(9);

    /// <summary>
    /// 見本の注文書の明細(行の順):得意先の書き方・ケースの数・見本の読み取り役の候補・正しい商品と、正しい商品の見本データ
    /// (得意先Aの単価(得意先ごとの単価があればそれ、なければ商品の単価。税抜)・入数・税率)。
    /// 2行目の候補は、わざと違う(src/TonyaKit.Infrastructure/SampleData/OrderDocuments/README.md)。麦茶 2L は、得意先Aの単価 150円(商品の単価は 158円)。
    /// </summary>
    private static readonly OrderLine[] Lines =
    [
        new("お茶 500ペット", 2, "P0001 緑茶 500ml", "P0001 緑茶 500ml", 89.5m, 24, 8),
        new("麦茶 2リットル", 3, "P0011 ほうじ茶 2L", "P0002 麦茶 2L", 150m, 6, 8),
        new("缶ビール 350", 1, "P0023 ビール 350ml 缶", "P0023 ビール 350ml 缶", 198m, 24, 10),
    ];

    private static readonly string SampleDirectory =
        Path.Combine(RepositoryLayout.Root, "src", "TonyaKit.Infrastructure", "SampleData", "OrderDocuments");

    [Fact(DisplayName = "S01 S02 S11 S13 期1の受け入れの通し(README の「期1の受け入れの手順」と同じ順):1/4 事務が見本の注文書(PDF)を取り込み、2行目の商品を直して確定し、倉庫が出荷を確定する。1/20 ホームの締めの予定から、得意先Aの締めの請求書を出す。1/29 振込手数料 660円を差し引いた入金を、登録する中身を確かめてから登録して消し込むと、差額が手数料として記録され、売掛の残高が0になる。管理者は注文書の原本を理由つきで差し替えられ、請求書の写しは差し替えられない。取り込みの確定・入金の登録・差し替えは、監査の記録の画面で探せる")]
    public Task Order_document_to_payment_for_customer_a() => stage.Fixture.RunAsync("phase1-acceptance", async page =>
    {
        var fixture = stage.Fixture;

        // 金額(見本の注文書の明細と、得意先Aの単価・税率から計算する):明細の金額の合計(税抜)は 11,748円。
        // 消費税は、税率ごとの合計に1回だけかけて切り捨てる(8%:6,996円 → 559円、10%:4,752円 → 475円)。請求の金額は 12,782円、
        // 入金額は、そこから振込手数料を差し引いた 12,122円
        var subtotal = Lines.Sum(line => line.Amount);
        var taxes = Lines
            .GroupBy(line => line.TaxPercent)
            .OrderByDescending(group => group.Key)
            .Select(group => new TaxTotal(group.Key, group.Sum(line => line.Amount), Math.Floor(group.Sum(line => line.Amount) * group.Key / 100m)))
            .ToList();
        var total = subtotal + taxes.Sum(tax => tax.Tax);
        var received = total - TransferFee;

        // ── 1/4(月)S01:事務が、見本の注文書(PDF)を取り込み、1か所直して確定する ──
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 4, 9, 0, 0, Japan));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.Heading("ホーム").WaitForAsync();
        Assert.Equal("2027/01/04(月)", await page.GetByTestId("today").InnerTextAsync());
        Assert.Equal("今日の受注(0件)", await page.GetByTestId("todays-orders-heading").InnerTextAsync());

        // ホームの「注文書の取り込み」。この舞台は、見本データだけのDBから始まるので、取り込んだ注文書は、まだ無い
        await page.GetByRole(AriaRole.Link, new() { Name = "注文書の取り込み", Exact = true }).ClickAsync();
        await page.Heading("注文書の取り込み").WaitForAsync();
        await page.GetByTestId("no-intakes").WaitForAsync();

        // 注文書のファイル(リポジトリの見本の PDF)を選んで「取り込む」。左に原本、右に下書きが出る
        var pdf = await File.ReadAllBytesAsync(Path.Combine(SampleDirectory, PdfName));
        await page.ReadOrderDocumentAsync(new FilePayload { Name = PdfName, MimeType = "application/pdf", Buffer = pdf });
        Assert.Equal("読み取り済み", await page.GetByTestId("intake-status").InnerTextAsync());
        await page.GetByTestId("original-frame").WaitForAsync();

        // 下書き:得意先は得意先A、注文書の日付と希望の納期は注文書のまま。明細は3行(8%の商品2つと10%の商品1つ)で、
        // 2行目の候補は「P0011 ほうじ茶 2L」(注文書は「麦茶 2リットル」)
        Assert.Equal(Customer, await page.GetByLabel("得意先").SelectedOptionAsync());
        Assert.Equal("2027-01-04", await page.GetByLabel("注文書の日付").InputValueAsync());
        Assert.Equal("2027-01-05", await page.GetByLabel("希望の納期").InputValueAsync());
        Assert.Equal(
            Lines.Select((line, i) => new DraftLine(
                $"{i + 1}行目", line.WrittenName, line.Candidate, "読み取り役", TaxCategoryName(line.TaxPercent), "ケース", line.Cases.ToString(CultureInfo.InvariantCulture))),
            await DraftLinesAsync(page));

        // 原本と見比べて、2行目の「商品」を「P0002 麦茶 2L」に直す。単価は、得意先Aの麦茶の単価になる
        var second = page.GetByTestId("intake-line").Nth(1);
        await second.GetByLabel("商品").SelectOptionAsync(new SelectOptionValue { Label = Lines[1].Product });
        await second.GetByTestId("line-unit-price").Filter(new() { HasText = UnitPrice(Lines[1].UnitPrice) }).WaitForAsync();

        // 「確定する」:受注 SO-2701-0001 ができ、原本は保存した書類になる。直した所は、2行目の商品だけ
        await page.GetByTestId("confirm").ClickAsync();
        Assert.Equal(
            "確定しました。受注 SO-2701-0001 を作り、原本を保存した書類にしました。倉庫のアプリの「出荷待ち」に出ます。",
            await page.GetByTestId("notice").InnerTextAsync());
        Assert.Equal("確定", await page.GetByTestId("intake-status").InnerTextAsync());
        Assert.Equal([("2行目", "商品", Lines[1].Candidate, Lines[1].Product)], await page.AmendmentsAsync());

        // 受注の画面:確定。数量は、ケースを入数でバラにした数で、在庫を全部引き当てた(引当・出荷済み・受注残)
        await page.GetByTestId("intake-order-link").ClickAsync();
        await page.Heading("受注 SO-2701-0001").WaitForAsync();
        Assert.Equal("確定", await page.GetByTestId("order-status").InnerTextAsync());
        Assert.Equal(
            Lines.Select(line => $"{line.Product} {line.Pieces} {UnitPrice(line.UnitPrice)} {line.Pieces} 0 0"),
            (await page.GetByTestId("order-line").AllInnerTextsAsync()).Select(Normalize));

        // 上の帯の「ホーム」:今日の受注(1件)に SO-2701-0001(確定)、出荷待ちは1件
        await page.GetByTestId("home-link").ClickAsync();
        await page.GetByTestId("todays-orders-heading").Filter(new() { HasText = "今日の受注(1件)" }).WaitForAsync();
        Assert.Equal(
            [$"SO-2701-0001 {CustomerName} 確定 {Lines.Sum(line => line.Pieces)}"],
            (await page.GetByTestId("todays-order").AllInnerTextsAsync()).Select(Normalize));
        Assert.Equal("1", await page.GetByTestId("pending-shipment-count").InnerTextAsync());

        // ── 1/4(月)S02:倉庫が、出荷を確定する ──
        // 倉庫に入ると、出荷待ちに SH-2701-0001(受注 SO-2701-0001)が出る
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        await page.Heading("出荷待ち").WaitForAsync();
        var card = page.GetByTestId("shipment-card").Filter(new() { HasText = "SO-2701-0001" });
        var cardText = Normalize(await card.InnerTextAsync());
        Assert.StartsWith($"SH-2701-0001 {CustomerName} 受注 SO-2701-0001(2027/01/04)", cardText, StringComparison.Ordinal);

        // 「出荷を確定する」:出荷の確定の画面で、出す商品と数量を見てから、「確定する」
        await card.GetByRole(AriaRole.Link, new() { Name = "出荷を確定する" }).ClickAsync();
        await page.Heading("出荷の確定").WaitForAsync();
        Assert.Equal("SH-2701-0001", await page.GetByTestId("shipment-number").InnerTextAsync());
        Assert.Equal(
            Lines.Select(line => $"{line.Product} {line.Pieces}"),
            (await page.GetByTestId("shipment-line").AllInnerTextsAsync()).Select(Normalize));
        var before = await StocksAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "確定する", Exact = true }).ClickAsync();
        Assert.Equal("SH-2701-0001 を、出荷済みにしました。", await page.GetByTestId("notice").InnerTextAsync());
        Assert.Equal("2027/01/04", await page.GetByTestId("shipped-on").InnerTextAsync());

        // 在庫が減る(在庫を見る画面は期2なので、DBで確かめる)
        Assert.Equal(before.Zip(Lines, (stock, line) => stock - line.Pieces), await StocksAsync());

        // 「納品書を見る」:合計(税抜)は 11,748円。消費税額は載らない
        await page.GetByRole(AriaRole.Link, new() { Name = "納品書を見る" }).ClickAsync();
        var note = page.GetByTestId("delivery-note");
        await note.WaitForAsync();
        Assert.Equal(Yen(subtotal), await page.GetByTestId("delivery-note-total").InnerTextAsync());
        Assert.DoesNotContain("消費税額", await note.InnerTextAsync(), StringComparison.Ordinal);

        // 事務のホームの「売上の一覧」:売上 SA-2701-0001 が立っている(売上の日は出荷した日、金額は税抜)
        await page.OpenOfficeHomeAsync(fixture.OfficeUrl);
        await page.GetByRole(AriaRole.Link, new() { Name = "売上の一覧", Exact = true }).ClickAsync();
        await page.Heading("売上の一覧").WaitForAsync();
        var saleRow = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "SA-2701-0001" });
        Assert.Equal(
            $"SA-2701-0001 出荷 2027/01/04 {CustomerName} SO-2701-0001 SH-2701-0001 {Yen(subtotal)}",
            Normalize(await saleRow.InnerTextAsync()));

        // ── 1/20(水)S11:得意先Aの締め。請求書を出す ──
        // 時計を進めて、画面を読み込み直すと、ログインの画面が出る(ログインの期限の14日を過ぎた)。office で入り直すと、元の画面(売上の一覧)に戻る
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 20, 9, 0, 0, Japan));
        await page.ReloadAsync();
        await page.Heading("ログイン").WaitForAsync();
        await page.SubmitSignInAsync(SampleAccounts.Office);
        await page.SignOutButton().WaitForAsync();
        await page.Heading("売上の一覧").WaitForAsync();

        // ホームの締めの予定:得意先Aは20日締めで、次の締めの日は 2/20。まだ出していない締めに、今日(1/20)の締めが出る
        await page.GetByTestId("home-link").ClickAsync();
        await page.GetByTestId("todays-orders-heading").WaitForAsync();
        Assert.Equal("2027/01/20(水)", await page.GetByTestId("today").InnerTextAsync());
        Assert.Equal(
            $"{Customer} 20日締め 2027/02/20(土)",
            Normalize(await page.GetByTestId("closing-schedule").Filter(new() { HasText = Customer }).InnerTextAsync()));
        Assert.Equal(
            [$"{Customer} 2027/01/20 2026/12/21〜2027/01/20 1 件 {Yen(subtotal)}"],
            (await page.GetByTestId("unissued-closing").AllInnerTextsAsync()).Select(Normalize));

        // 「請求の画面で、締めの請求書を出す」→ 得意先Aの行の「請求書を出す」。確かめの欄に、入れる売上が出るので「出す」
        await page.GetByRole(AriaRole.Link, new() { Name = "請求の画面で、締めの請求書を出す" }).ClickAsync();
        await page.Heading("請求").WaitForAsync();
        var target = page.GetByTestId("closing-target").Filter(new() { HasText = Customer });
        Assert.Equal(
            $"{Customer} 20日締め 2026/12/21〜2027/01/20 1 件 {Yen(subtotal)} 請求書を出す",
            Normalize(await target.InnerTextAsync()));
        await target.GetByRole(AriaRole.Button, new() { Name = "請求書を出す" }).ClickAsync();
        var confirmation = page.GetByTestId("issue-confirmation");
        await confirmation.WaitForAsync();
        Assert.Equal(
            [$"SA-2701-0001 出荷 2027/01/04 {Yen(subtotal)}"],
            (await confirmation.GetByTestId("issue-sale").AllInnerTextsAsync()).Select(Normalize));
        await confirmation.GetByRole(AriaRole.Button, new() { Name = "出す", Exact = true }).ClickAsync();
        var issued = page.GetByTestId("notice");
        Assert.Equal("請求書 IV-2701-0001 を出しました。写しを、書類の保存に入れました。", Normalize(await issued.InnerTextAsync()));

        // 請求書の画面:締めの日・期間・期日・登録番号。8%と10%が区分され、消費税額は税率ごとに1回だけ切り捨て
        await issued.GetByRole(AriaRole.Link, new() { Name = "IV-2701-0001" }).ClickAsync();
        await page.GetByTestId("invoice-number").Filter(new() { HasText = "IV-2701-0001" }).WaitForAsync();
        Assert.Equal("発行済み", await page.GetByTestId("invoice-status").InnerTextAsync());
        Assert.Equal("2027/01/20", await page.GetByTestId("closing-date").InnerTextAsync());
        Assert.Equal("2026/12/21〜2027/01/20", await page.GetByTestId("closing-period").InnerTextAsync());
        Assert.Equal("2027/02/28", await page.GetByTestId("due-date").InnerTextAsync());
        Assert.Equal("T0000000000001", await page.GetByTestId("registration-number").InnerTextAsync());
        Assert.Equal(
            Lines.Select(line =>
                $"2027/01/04 SA-2701-0001 出荷 {line.Product}{(line.TaxPercent == 8 ? " ※" : "")} {line.Pieces} {UnitPrice(line.UnitPrice)} {Yen(line.Amount)} {line.TaxPercent}%"),
            (await page.GetByTestId("invoice-line").AllInnerTextsAsync()).Select(Normalize));
        Assert.Equal(
            taxes.Select(tax => $"{tax.Percent}%{(tax.Percent == 8 ? "(軽減税率)" : "")} {Yen(tax.Taxable)} {Yen(tax.Tax)}"),
            (await page.GetByTestId("invoice-tax").AllInnerTextsAsync()).Select(Normalize));
        Assert.Equal(Yen(total), await page.GetByTestId("invoice-total").InnerTextAsync());
        Assert.Contains("端数処理:切り捨て", await page.GetByTestId("tax-note").InnerTextAsync(), StringComparison.Ordinal);
        Assert.Equal(1, await page.GetByTestId("no-invoice-payments").CountAsync());
        Assert.Equal(Yen(total), await page.GetByTestId("invoice-open-amount").InnerTextAsync());

        // 「写しを開く」:発行した時の写し(書類の保存に入れた HTML)が開く
        var copy = await page.Context.APIRequest.GetAsync(
            $"{fixture.OfficeUrl}/{await page.GetByTestId("copy-link").GetAttributeAsync("href")}");
        Assert.Equal(200, copy.Status);
        var copyHtml = await copy.TextAsync();
        Assert.Contains("<title>請求書 IV-2701-0001</title>", copyHtml, StringComparison.Ordinal);
        Assert.Contains("登録番号 T0000000000001", copyHtml, StringComparison.Ordinal);

        // ── 1/29(金)S13:得意先Aから入金がある。振込手数料が差し引かれている ──
        // (1/20 から9日なので、ログインし直さない)ホームの「入金」:得意先Aの売掛は、請求の金額のまま
        fixture.Clock.Set(new DateTimeOffset(2027, 1, 29, 10, 0, 0, Japan));
        await page.GetByTestId("home-link").ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "入金", Exact = true }).ClickAsync();
        await page.Heading("入金").WaitForAsync();
        Assert.Equal((Yen(total), "0円", Yen(total)), await ReceivableAsync(page));

        // 「入金を登録する」:入金日は今日のまま。得意先Aを選ぶと、残りのある請求書 IV-2701-0001 に、残りの全部を当てる形で出る
        await page.GetByRole(AriaRole.Link, new() { Name = "入金を登録する" }).ClickAsync();
        await page.Heading("入金の登録").WaitForAsync();
        Assert.Equal("2027-01-29", await page.GetByLabel("入金日").InputValueAsync());
        await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = Customer });
        await page.GetByTestId("target-customer").Filter(new() { HasText = Customer }).WaitForAsync();
        var invoiceRow = page.GetByTestId("open-invoice");
        Assert.Equal(
            [$"IV-2701-0001 2027/01/20 2027/02/28 {Yen(total)} 0円 {Yen(total)}"],
            (await invoiceRow.AllInnerTextsAsync()).Select(Normalize));
        Assert.True(await invoiceRow.GetByLabel("当てる", new() { Exact = true }).IsCheckedAsync());
        Assert.Equal(Plain(total), await invoiceRow.GetByLabel("当てる額").InputValueAsync());

        // 入金額は、請求の金額から振込手数料を差し引いた額。差額は「足りない分 660円」と出るので、手数料として記録して「入金を登録する」
        await page.GetByLabel("入金額").FillAsync(Plain(received));
        await page.GetByTestId("difference").Filter(new() { HasText = $"足りない分 {Yen(TransferFee)}" }).WaitForAsync();
        await page.GetByLabel("手数料").CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "入金を登録する", Exact = true }).ClickAsync();

        // 「登録する中身(まだ登録していません)」:得意先・入金日・入金額・繰り越しを使う額・差額と、消し込む請求書 IV-2701-0001 に当てる額・
        // 当てる額の合計と、「登録した入金は、書き換えも取り消しもできません。」が出る(項目の名前は、README の手順に書いた言葉)
        var paymentConfirmation = page.GetByTestId("payment-confirmation");
        await paymentConfirmation.GetByRole(AriaRole.Heading, new() { Name = "登録する中身(まだ登録していません)", Exact = true }).WaitForAsync();
        Assert.Equal(["得意先", "入金日", "入金額", "繰り越しを使う額", "差額"], await paymentConfirmation.Locator("dt").AllInnerTextsAsync());
        Assert.Equal(Customer, await paymentConfirmation.GetByTestId("confirm-customer").InnerTextAsync());
        Assert.Equal("2027/01/29", await paymentConfirmation.GetByTestId("confirm-received-on").InnerTextAsync());
        Assert.Equal(Yen(received), await paymentConfirmation.GetByTestId("confirm-received-amount").InnerTextAsync());
        Assert.Equal("0円", await paymentConfirmation.GetByTestId("confirm-carry-forward-used").InnerTextAsync());
        Assert.Equal($"手数料 {Yen(TransferFee)}", await paymentConfirmation.GetByTestId("confirm-difference").InnerTextAsync());
        Assert.Equal(["消し込む請求書", "当てる額"], await paymentConfirmation.Locator("thead th").AllInnerTextsAsync());
        Assert.Equal(
            [$"IV-2701-0001 {Yen(total)}"],
            (await paymentConfirmation.GetByTestId("confirm-application").AllInnerTextsAsync()).Select(Normalize));
        Assert.Equal($"当てる額の合計 {Yen(total)}", Normalize(await paymentConfirmation.Locator("tfoot tr").InnerTextAsync()));
        Assert.Equal(
            "登録した入金は、書き換えも取り消しもできません。",
            await paymentConfirmation.GetByTestId("confirm-warning").InnerTextAsync());

        // 中身を見てから「登録する」。入金 CP-2701-0001:差額は手数料 660円。消し込んだ額の合計は、請求の金額
        await paymentConfirmation.GetByRole(AriaRole.Button, new() { Name = "登録する", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(PaymentUrl());
        Assert.Equal("CP-2701-0001", await page.GetByTestId("payment-number").InnerTextAsync());
        Assert.Equal(Customer, await page.GetByTestId("payment-customer").InnerTextAsync());
        Assert.Equal("2027/01/29", await page.GetByTestId("received-on").InnerTextAsync());
        Assert.Equal(Yen(received), await page.GetByTestId("received-amount").InnerTextAsync());
        Assert.Equal($"手数料 {Yen(TransferFee)}", await page.GetByTestId("payment-difference").InnerTextAsync());
        Assert.Equal(Yen(total), await page.GetByTestId("applied-amount").InnerTextAsync());
        Assert.Equal(
            [$"IV-2701-0001 2027/01/20 発行済み {Yen(total)}"],
            (await page.GetByTestId("payment-application").AllInnerTextsAsync()).Select(Normalize));

        // 消込の欄の IV-2701-0001:請求書の画面の入金の欄に、消し込んだ入金が出て、請求の残りは0
        await page.GetByTestId("payment-application").GetByRole(AriaRole.Link, new() { Name = "IV-2701-0001" }).ClickAsync();
        await page.GetByTestId("invoice-number").Filter(new() { HasText = "IV-2701-0001" }).WaitForAsync();
        Assert.Equal(
            [$"CP-2701-0001 2027/01/29 {Yen(total)}"],
            (await page.GetByTestId("invoice-payment").AllInnerTextsAsync()).Select(Normalize));
        Assert.Equal("0円", await page.GetByTestId("invoice-open-amount").InnerTextAsync());

        // ホームの「入金」:得意先Aの売掛の残高は0(請求の残りも、繰り越しの残りも0)。入金の一覧に、差額(手数料)が出る
        await page.GetByTestId("home-link").ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "入金", Exact = true }).ClickAsync();
        await page.Heading("入金").WaitForAsync();
        Assert.Equal(("0円", "0円", "0円"), await ReceivableAsync(page));
        Assert.Equal(
            [$"CP-2701-0001 2027/01/29 {CustomerName} {Yen(received)} 0円 手数料 {Yen(TransferFee)}"],
            (await page.GetByTestId("payment").AllInnerTextsAsync()).Select(Normalize));

        // ── 1/29(金)書類の差し替え(管理者)と、監査の記録 ──
        // 事務のホームの「保存した書類」:注文書の原本と、請求書の写しがある。事務には、差し替えの欄が無い
        await page.GetByTestId("home-link").ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "保存した書類", Exact = true }).ClickAsync();
        await page.Heading("保存した書類").WaitForAsync();
        await page.GetByTestId("search-results").And(page.Locator("[data-search='1']"))
            .WaitForAsync(new() { State = WaitForSelectorState.Attached });
        Assert.Equal(
            new[]
            {
                $"注文書 2027/01/04 {Yen(subtotal)} {CustomerName} 1 {PdfName}",
                $"請求書 2027/01/20 {Yen(total)} {CustomerName} 1 IV-2701-0001.html",
            }.Order(StringComparer.Ordinal),
            (await DocumentRowsAsync(page)).Order(StringComparer.Ordinal));
        await page.GetByTestId("document-link").Filter(new() { HasText = PdfName }).ClickAsync();
        await page.Heading($"保存した書類 {PdfName}").WaitForAsync();
        Assert.Equal("差し替えは、経理と管理者だけができます。", await page.GetByTestId("replace-not-allowed").InnerTextAsync());
        Assert.Equal(0, await page.GetByTestId("replace-form").CountAsync());

        // ログアウトして、管理者(admin)で入り直す。注文書の原本を、新しいファイル(同じ注文書の PNG)と理由1行で差し替える
        await page.SignOutAsync();
        await page.SubmitSignInAsync(SampleAccounts.Admin);
        await page.Heading("ホーム").WaitForAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "保存した書類", Exact = true }).ClickAsync();
        await page.Heading("保存した書類").WaitForAsync();
        await page.GetByTestId("document-link").Filter(new() { HasText = PdfName }).ClickAsync();
        await page.Heading($"保存した書類 {PdfName}").WaitForAsync();
        var png = await File.ReadAllBytesAsync(Path.Combine(SampleDirectory, PngName));
        await page.GetByTestId("replace-file").SetInputFilesAsync(new FilePayload { Name = PngName, MimeType = "image/png", Buffer = png });
        await page.GetByTestId("replace-file-info").Filter(new() { HasText = PngName }).WaitForAsync();
        await page.GetByLabel("差し替えの理由(1行)").FillAsync(ReplaceReason);
        await page.GetByRole(AriaRole.Button, new() { Name = "差し替える" }).ClickAsync();

        // 版2になり、版の履歴に、版1(取り込んだ原本。事務)と版2(差し替え。管理者。理由つき)が出る
        Assert.Equal("差し替えました(版2)。", await page.GetByTestId("notice").InnerTextAsync());
        await page.Heading($"保存した書類 {PngName}").WaitForAsync();
        var versions = page.GetByTestId("version-row");
        Assert.Equal(["1", "2"], await versions.GetByTestId("version-number").AllInnerTextsAsync());
        Assert.Equal([PdfName, PngName], await versions.GetByTestId("version-file-name").AllInnerTextsAsync());
        Assert.Equal(["事務(見本)", "管理者(見本)"], await versions.GetByTestId("version-stored-by").AllInnerTextsAsync());
        Assert.Equal(["—", ReplaceReason], await versions.GetByTestId("version-reason").AllInnerTextsAsync());

        // 請求書の写し(自社の写し)は、管理者でも差し替えられない(差し替えの欄が無く、一言が出る)
        await page.GetByRole(AriaRole.Link, new() { Name = "保存した書類に戻る" }).ClickAsync();
        await page.Heading("保存した書類").WaitForAsync();
        await page.GetByTestId("document-link").Filter(new() { HasText = "IV-2701-0001.html" }).ClickAsync();
        await page.Heading("保存した書類 IV-2701-0001.html").WaitForAsync();
        Assert.Equal(
            "自社の写しは差し替えません。直すときは、伝票を取り消して出し直します。",
            await page.GetByTestId("own-copy-note").InnerTextAsync());
        Assert.Equal(0, await page.GetByTestId("replace-form").CountAsync());

        // ホームの「監査の記録」:注文書の取り込みの確定・入金の登録(作成)・保存した書類の差し替えが、だれがしたかつきで探せる
        await page.GetByTestId("home-link").ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "監査の記録", Exact = true }).ClickAsync();
        await page.Heading("監査の記録").WaitForAsync();
        await page.GetByTestId("search-results").And(page.Locator("[data-search='1']"))
            .WaitForAsync(new() { State = WaitForSelectorState.Attached });
        Assert.Equal([$"{PdfName} 事務(見本) 注文書の取り込み 確定"], await SearchAuditLogsAsync(page, "注文書の取り込み", "確定"));
        Assert.Equal(["CP-2701-0001 事務(見本) 入金 作成"], await SearchAuditLogsAsync(page, "入金", "作成"));

        // 入金の登録の「前と後を見る」:後の中身に、差額の種類(手数料)と額がある
        var log = page.GetByTestId("log-row");
        await log.GetByText("前と後を見る").ClickAsync();
        var after = log.GetByTestId("log-after");
        await after.WaitForAsync();
        using var json = JsonDocument.Parse(await after.InnerTextAsync());
        Assert.Equal("Fee", json.RootElement.GetProperty("DifferenceKind").GetString());
        Assert.Equal(TransferFee, json.RootElement.GetProperty("DifferenceAmount").GetDecimal());

        Assert.Equal(["— 管理者(見本) 保存した書類 差し替え"], await SearchAuditLogsAsync(page, "保存した書類", "差し替え"));
    });

    /// <summary>この筋書きで出荷する商品の、在庫の数(明細の順)。</summary>
    private async Task<int[]> StocksAsync()
    {
        var stocks = new List<int>();
        foreach (var line in Lines)
        {
            stocks.Add(await stage.Fixture.StockOfAsync(line.Product.Split(' ')[0]));
        }

        return [.. stocks];
    }

    /// <summary>入金の画面の、得意先Aの売掛の行(請求の残り・繰り越しの残り・売掛の残高)。</summary>
    private static async Task<(string OpenInvoiceAmount, string CarryForwardBalance, string ReceivableBalance)> ReceivableAsync(IPage page)
    {
        var row = page.GetByTestId("receivable").Filter(new() { HasText = Customer });
        return (
            await row.GetByTestId("open-invoice-amount").InnerTextAsync(),
            await row.GetByTestId("carry-forward-balance").InnerTextAsync(),
            await row.GetByTestId("receivable-balance").InnerTextAsync());
    }

    /// <summary>下書きの明細の行(画面に出たまま。商品と単位は、選ばれている選び肢の文字。数量は、欄の値)。</summary>
    private static async Task<IReadOnlyList<DraftLine>> DraftLinesAsync(IPage page)
    {
        var lines = new List<DraftLine>();
        foreach (var line in await page.GetByTestId("intake-line").AllAsync())
        {
            lines.Add(new DraftLine(
                await line.GetByTestId("line-number").InnerTextAsync(),
                await line.GetByTestId("line-written-name").InnerTextAsync(),
                await line.GetByLabel("商品").SelectedOptionAsync(),
                await line.GetByTestId("line-source").InnerTextAsync(),
                await line.GetByTestId("line-tax-category").InnerTextAsync(),
                await line.GetByLabel("単位").SelectedOptionAsync(),
                await line.GetByLabel("数量").InputValueAsync()));
        }

        return lines;
    }

    /// <summary>保存した書類の画面の、結果の表の行(種類・取引の年月日・金額・取引先・最新の版・ファイル名。保存した時刻は除く)。</summary>
    private static async Task<IReadOnlyList<string>> DocumentRowsAsync(IPage page)
    {
        var rows = new List<string>();
        foreach (var row in await page.GetByTestId("document-row").AllAsync())
        {
            var cells = await row.Locator("td").AllInnerTextsAsync();
            rows.Add(Normalize(string.Join(' ', cells.Take(6))));
        }

        return rows;
    }

    /// <summary>
    /// 監査の記録の画面で、対象の種類と操作(選び肢の名前)でしぼって探し、出た行(対象の番号・だれが・対象の種類・操作)を返す。
    /// ほかの条件は空のまま。探し終えるのを、結果の欄の印(探し終えた回数)が1つ進むことで待つ(前の結果を読まないように)。
    /// </summary>
    private static async Task<IReadOnlyList<string>> SearchAuditLogsAsync(IPage page, string targetType, string action)
    {
        await page.GetByLabel("対象の種類", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = targetType });
        await page.GetByLabel("操作", new() { Exact = true }).SelectOptionAsync(new SelectOptionValue { Label = action });

        var results = page.GetByTestId("search-results");
        var searched = int.Parse(await results.GetAttributeAsync("data-search") ?? "0", CultureInfo.InvariantCulture);
        await page.GetByTestId("search").ClickAsync();
        await results.And(page.Locator($"[data-search='{searched + 1}']")).WaitForAsync(new() { State = WaitForSelectorState.Attached });

        var rows = new List<string>();
        foreach (var row in await page.GetByTestId("log-row").AllAsync())
        {
            rows.Add(string.Join(
                ' ',
                await row.GetByTestId("log-target-number").InnerTextAsync(),
                await row.GetByTestId("log-actor").InnerTextAsync(),
                await row.GetByTestId("log-target-type").InnerTextAsync(),
                await row.GetByTestId("log-action").InnerTextAsync()));
        }

        return rows;
    }

    /// <summary>税率の区分の、画面の名前(8% は軽減税率、10% は標準税率)。</summary>
    private static string TaxCategoryName(int taxPercent) => taxPercent == 8 ? "軽減税率" : "標準税率";

    /// <summary>単価を、画面と同じ書き方(例:89.5円・150円)にする。</summary>
    private static string UnitPrice(decimal unitPrice) => unitPrice.ToString("#,0.##", CultureInfo.InvariantCulture) + "円";

    private static string Yen(decimal amount) => PageExtensions.Yen(amount);

    /// <summary>金額を、入力の欄に入れる書き方(例:12122)にする。</summary>
    private static string Plain(decimal amount) => amount.ToString("0", CultureInfo.InvariantCulture);

    private static string Normalize(string text) => Whitespace().Replace(text, " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>入金の詳しくの場所。</summary>
    [GeneratedRegex("/payments/[0-9a-f-]{36}$")]
    private static partial Regex PaymentUrl();

    /// <summary>
    /// 見本の注文書の明細の1行:得意先の書き方・ケースの数・見本の読み取り役の候補・正しい商品(画面の「コード 名前」)と、
    /// 正しい商品の、得意先Aの単価(税抜)・入数・税率(%)。
    /// </summary>
    private sealed record OrderLine(
        string WrittenName, int Cases, string Candidate, string Product, decimal UnitPrice, int UnitsPerCase, int TaxPercent)
    {
        /// <summary>バラの数(ケースの数 × 入数)。受注・出荷・請求書は、バラの数で持つ。</summary>
        public int Pieces => Cases * UnitsPerCase;

        /// <summary>明細の金額(税抜)。単価 × バラの数を、会社の設定の端数処理(切り捨て)で円にする。</summary>
        public decimal Amount => Math.Floor(UnitPrice * Pieces);
    }

    /// <summary>税率ごとの合計(税率・合計(税抜)・消費税額)。</summary>
    private sealed record TaxTotal(int Percent, decimal Taxable, decimal Tax);

    /// <summary>下書きの明細の1行(行・得意先の書き方・商品・出どころ・税率の区分・単位・数量)。</summary>
    private sealed record DraftLine(
        string LineNumber, string WrittenName, string Product, string Source, string TaxCategory, string Unit, string Quantity);
}

/// <summary>
/// 期1の受け入れの通し(<see cref="Phase1AcceptanceTests"/>)だけが使う、もう1つの舞台。中身は <see cref="ScenarioFixture"/> と同じで、
/// DB・3つのアプリ・時計・ブラウザを、ほかの筋書きの舞台(<see cref="ScenarioCollection"/> の fixture)とは別に、もう1組起こす。
/// テストのクラスは <see cref="ScenarioCollection"/> の中に置くので、ほかの筋書きと並べては走らない(時計を使う筋書きは、並べて走らせない)。
/// 型を分けて包むのは、コンストラクターの引数に、どちらの舞台が来るかを、型で決めるため(同じ <see cref="ScenarioFixture"/> の型を、
/// クラスの fixture にもすると、xUnit 2.9 は、クラスの fixture を先に当てる(確かめた)が、それは xUnit の内側の順に頼ることになる)。
/// アプリの記録は、頭に acceptance- を付けて残す(ほかの舞台の記録で上書きされないように)。
/// </summary>
public sealed class AcceptanceStage : IAsyncLifetime
{
    public ScenarioFixture Fixture { get; } = new(logPrefix: "acceptance-");

    public Task InitializeAsync() => Fixture.InitializeAsync();

    public Task DisposeAsync() => Fixture.DisposeAsync();
}
