using System.Text.RegularExpressions;
using Microsoft.Playwright;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 入金の登録の画面(期1-4)。
/// 得意先を選んだあとの読み込み(残りのある請求書と、最後の入金の連番)が終わるまで、登録を押せない(受注の画面と同じ考え)。
/// 押せなくなる前に届いた押し下げでは、登録しない(受注の画面とは違い、待ってから送ることもしない。入金は書き換えも取り消しもできないので、
/// 読み込みのあとの、使う人がまだ見ていない中身では登録しない)。読み込んだ中身を出して、押し直してもらう。
/// 差額の記録のしかた:多い分は繰り越しになり、次の入金で使える。足りない分は、選んだ手数料か値引きになる(手数料は S13 で確かめる)。
/// 合計がマイナスの請求書(返品の請求書)は、いまの決まりでは消し込めないので、当てる請求書には出さず、知らせる。
/// 請求書を出すのは、得意先F(C0006 喫茶みなも坂。都度請求)だけ。ほかの筋書きは、この得意先を使わない。
/// どのテストも、得意先Fの売掛を0にして終える(ほかのテストが、はじめは請求の残りも繰り越しの残りも0として始められるように。
/// 入金で0にできないマイナスの請求書は、取り消して0にする)。
/// 日付は、本物の時計の今日(得意先Fの請求書と入金は、日付に頼らない)。
/// 選び直す前の得意先(C0004・C0005)は、選ぶだけで、何も登録しない。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed partial class CustomerPaymentEditTests(ScenarioFixture fixture)
{
    private const string Customer = "C0006 喫茶みなも坂";

    [Fact(DisplayName = "入金の登録の画面で、得意先を選び直してすぐ「登録する」を押し、ボタンが押せなくなる前に、読み込みの途中のサーバーに届いても、何も登録せず、選び直した得意先の請求書と差額を出して、確かめて押し直すよう知らせる。押し直すと、確かめた中身で登録する")]
    public Task Press_that_arrives_while_loading_registers_nothing() => fixture.RunAsync("payment-edit-early", async page =>
    {
        // 用意:得意先Fに即席みそ汁を出荷して、都度請求の請求書を出す(298円×10 = 2,980円。消費税 238円で、3,218円)
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);
        var invoiceNumber = await ShipAndInvoiceAsync(page);

        // 得意先Fの請求の残りは、この請求書の分だけ
        var (openAmount, _, _) = await page.ReceivableOfAsync(fixture.OfficeUrl, Customer);
        Assert.Equal("3,218円", openAmount);

        // はじめに、請求書の無い得意先(C0004)を選んで読み終え、入金額 5,000円を入れておく(登録を押せる)。
        // 消し込む請求書が無いので、差額(多い分の繰り越し)ではなく、請求書に当てない入金は登録できないことが出る
        await OpenAsync(page);
        await SelectCustomerAsync(page, "C0004 みなも北町マート");
        await page.GetByLabel("入金額").FillAsync("5000");
        Assert.Equal(
            "消し込む請求書がありません(請求書に当てない入金は、登録できません)。",
            await page.GetByTestId("no-applications").InnerTextAsync());
        Assert.Equal(0, await page.GetByTestId("difference").CountAsync());
        Assert.True(await RegisterButton(page).IsEnabledAsync());

        // 押すと、理由が出て、何も登録されない。この知らせは、あとの押し下げがサーバーで扱われたことを見るのに使う
        // (押し下げを扱うと、画面は、まず前の知らせを消してから、読み込みが終わるのを待つ)
        await RegisterButton(page).ClickAsync();
        Assert.Equal("消し込む請求書を、1つ以上選んでください。", await page.GetByTestId("error").InnerTextAsync());

        // 得意先を選び直すのと、登録を押すのを、ブラウザの同じひと続きの処理で行う。押し下げは、ボタンが押せなくなる前
        // (サーバーが読み込みを始めたことが画面に届く前)に送られる(通信の遅い所で、すぐ押したときと同じ)。
        // サーバーは、届いた順に扱う(選び直しで読み込みを始め、DBを待つ間に、押し下げを扱う)が、読み込みは短く、押し下げを扱う前に終わることがある。
        // そこで、読み込みが読む入金の表に鍵をかけておき、読み込みが鍵を待ち始め、押し下げが前の知らせを消した(読み込みの途中に扱われた)のを
        // 見届けてから、鍵を放す(時間に頼らずに、押し下げを、いつも読み込みの途中に扱わせる)
        await using (var payments = await fixture.LockTableAsync("customer_payments"))
        {
            await page.EvaluateAsync(
                """
                customer => {
                    const select = document.getElementById('payment-customer');
                    select.value = [...select.options].find(option => option.text === customer).value;
                    select.dispatchEvent(new Event('change', { bubbles: true }));
                    [...document.querySelectorAll('button')].find(button => button.textContent.trim() === '登録する').click();
                }
                """,
                Customer);
            await payments.WaitUntilBlockingAsync();
            await page.GetByTestId("error").WaitForAsync(new() { State = WaitForSelectorState.Detached });
        }

        // 読み込みのあとの中身(得意先Fの請求書に全額を当て、多い分 1,782円を繰り越す形)は、使う人がまだ見ていないので、登録しない。
        // 同じ画面に、その中身を出して、確かめて押し直すよう知らせる(打った入金額は残る)
        await page.Locator("[data-testid=payment-number], [data-testid=error]").First.WaitForAsync();
        Assert.Empty(await page.GetByTestId("payment-number").AllInnerTextsAsync());
        Assert.Equal(
            "得意先の請求書を読み込んでいる途中だったので、登録していません。当てる請求書と額・差額を確かめてから、もう一度「登録する」を押してください。",
            await page.GetByTestId("error").InnerTextAsync());
        Assert.EndsWith("/payments/new", page.Url);
        Assert.Equal(Customer, await page.GetByTestId("target-customer").InnerTextAsync());
        Assert.Equal([invoiceNumber], await page.GetByTestId("open-invoice-number").AllInnerTextsAsync());
        Assert.Equal("多い分 1,782円", await page.GetByTestId("difference").InnerTextAsync());
        Assert.Equal("5000", await page.GetByLabel("入金額").InputValueAsync());

        // 確かめて、入金額を直し(全額の入金。差額なし)、押し直すと、その中身で登録できる
        // (さきの押し下げは登録していないので、開いたときの最後の連番のままで登録できる)
        await page.GetByLabel("入金額").FillAsync("3218");
        await page.GetByTestId("difference").Filter(new() { HasText = "差額なし" }).WaitForAsync();
        await RegisterButton(page).ClickAsync();
        await page.WaitForURLAsync(PaymentUrl());
        Assert.Equal(Customer, await page.GetByTestId("payment-customer").InnerTextAsync());
        Assert.Equal("3,218円", await page.GetByTestId("received-amount").InnerTextAsync());
        Assert.Equal("なし", await page.GetByTestId("payment-difference").InnerTextAsync());

        // 消込の行は、その請求書の1行だけ(請求日は、今日(本物の時計)なので見ない)
        var application = Normalize(Assert.Single(await page.GetByTestId("payment-application").AllInnerTextsAsync()));
        Assert.StartsWith(invoiceNumber + " ", application);
        Assert.EndsWith(" 発行済み 3,218円", application);
        Assert.Equal(("0円", "0円", "0円"), await page.ReceivableOfAsync(fixture.OfficeUrl, Customer));
    });

    [Fact(DisplayName = "入金の登録の画面で、得意先を選ぶと、その得意先の請求書と最後の入金の連番を読み終わるまで、「登録する」を押せない")]
    public Task Register_button_is_disabled_while_the_customer_loads() => fixture.RunAsync("payment-edit-disabled", async page =>
    {
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await OpenAsync(page);

        // 得意先を選ぶまでは、押せない。選んで読み終わると、押せる
        Assert.False(await RegisterButton(page).IsEnabledAsync());
        await SelectCustomerAsync(page, "C0004 みなも北町マート");
        Assert.True(await RegisterButton(page).IsEnabledAsync());

        // 画面は、得意先を選んだ処理(請求書と最後の入金の連番の読み込み)がその場で終わらなかったときだけ、終わる前に一度描いて、押せない形を出す。
        // 読み込みは短く、DBの返事がもう届いているとその場で終わり、押せない形を一度も出さない(待つものが無いので、それでよい)。
        // 押せなくなったボタンを書き留める形では、そのために時間しだいで落ちた(負荷をかけると、多くの回でその場で終わった)。
        // そこで、読み込みがはじめに読む入金の表に鍵をかけておき、得意先を選び直して、読み込みが鍵を待ち始めたのを見届けてから、
        // 押せない形がブラウザに届くのを待つ(鍵の間は、読み込みが終わらないので、時間に頼らずに、読み込みの途中を見られる)
        await using (var payments = await fixture.LockTableAsync("customer_payments"))
        {
            await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = "C0005 居酒屋みなも浜" });
            await payments.WaitUntilBlockingAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "登録する", Disabled = true }).WaitForAsync();
        }

        // 鍵を放すと、読み終わって、請求書の見出しに、選び直した得意先が出る。そのときには、また押せる
        // (見出しが出るのと、押せるに戻るのは、同じ描き直し)
        await page.GetByTestId("target-customer").Filter(new() { HasText = "C0005 居酒屋みなも浜" }).WaitForAsync();
        Assert.True(await RegisterButton(page).IsEnabledAsync());
    });

    [Fact(DisplayName = "入金の登録の画面で、読み込みの途中に得意先を続けて選び直すと、前の得意先を読み終わったところでは「登録する」を押せず、最後に選んだ得意先を読み終わってから押せる")]
    public Task Register_button_stays_disabled_until_the_last_customer_loads() => fixture.RunAsync("payment-edit-reselect", async page =>
    {
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await OpenAsync(page);
        await SelectCustomerAsync(page, "C0004 みなも北町マート");
        Assert.True(await RegisterButton(page).IsEnabledAsync());

        // 入金額を入れておく(あとで、サーバーが選び直しを受け取ったことを見る印に使う。入金額は、押せるかどうかに関わらない)
        await page.GetByLabel("入金額").FillAsync("5000");

        // 「登録する」が押せるようになるたびに、そのときに画面に出ている、読み終わった得意先(請求書の見出し。読み込みの途中は無い)を
        // 書き留める(読み込みの途中や、前の得意先の中身のときに、押せるようになっていないかを見る)。
        // 書き留めるのは、ブラウザがボタンの disabled を外す、その場(Blazor は、ボタンの removeAttribute で外す)。1回の描き直しは、
        // 画面の上から順に入るので、そのときには、同じ描き直しの見出し(ボタンより上にある)が、もう入っている。
        // MutationObserver で見ると、見張りが呼ばれるのは、いっしょに届いた描き直しを全部入れたあとなので、前の得意先で押せるようになった
        // 描き直しと、次の描き直しがいっしょに届くと、次の見出ししか見えず、見逃すことがあった。
        // 外し方が変わって書き留められなくなったときは、記録が空になり、最後の確かめで落ちる(見逃しにはならない)
        await page.EvaluateAsync(
            """
            () => {
                window.tonyakitEnabledWith = [];
                const button = [...document.querySelectorAll('button')].find(candidate => candidate.textContent.trim() === '登録する');
                const removeAttribute = button.removeAttribute;
                button.removeAttribute = function (name) {
                    if (name === 'disabled' && this.hasAttribute('disabled')) {
                        window.tonyakitEnabledWith.push(
                            document.querySelector('[data-testid=target-customer]')?.textContent ?? '(読み込みの途中)');
                    }

                    return removeAttribute.call(this, name);
                };
            }
            """);

        // ブラウザの同じひと続きの処理で、C0005 を選び、続けて C0004 に選び直す。2回めの選び直しは、C0005 の読み込みの途中に扱わせたいが、
        // 読み込みは短く、DBの返事がもう届いているとその場で終わるので、鍵が無いと、扱う前に C0005 を読み終わることがある
        // (そのときは、押せない形が一度も出なかったり、押せるに変わった記録が C0005 のときだけになったりして、時間しだいで落ちた)。
        // そこで、読み込みがはじめに読む入金の表に鍵をかけておき、C0005 の読み込みが鍵を待ち始め、2回めの選び直しをサーバーが扱い始めたのを
        // 見届けてから、鍵を放す。扱い始めたことは画面に出ない(読み込みの途中は「読み込み中…」のまま)ので、印を使う:
        // 同じひと続きの処理で、続けて入金額の欄に、ブラウザは数として受け付けるが、サーバーは額として読めない値(1e3。指数を使う書き方)を送る
        // (入金額の欄は、打つたびにサーバーへ送る形(@bind:event="oninput")なので、input の出来事で届く)。画面は、読めない値を受け取ると、
        // 欄を前の額(5000)に描き直す。サーバーは、届いた出来事を、届いた順に扱う(前の出来事の処理が、読み込みなどを待っている間に、
        // 次の出来事を扱う)ので、欄が 5000 に戻ったら、その前に送った2回の選び直しも、サーバーが受け取って扱い始めている
        // (2回めの選び直しで、読み込みは、C0005 の読み込みが終わるのを待ってから C0004 を読むものに替わっている)
        await using (var payments = await fixture.LockTableAsync("customer_payments"))
        {
            await page.EvaluateAsync(
                """
                customers => {
                    const select = document.getElementById('payment-customer');
                    for (const customer of customers) {
                        select.value = [...select.options].find(option => option.text === customer).value;
                        select.dispatchEvent(new Event('change', { bubbles: true }));
                    }
                    const amount = document.getElementById('payment-received-amount');
                    amount.value = '1e3';
                    amount.dispatchEvent(new Event('input', { bubbles: true }));
                }
                """,
                new[] { "C0005 居酒屋みなも浜", "C0004 みなも北町マート" });
            await payments.WaitUntilBlockingAsync();
            await page.WaitForFunctionAsync("() => document.getElementById('payment-received-amount').value === '5000'");

            // 読み込みの途中なので、押せない(押せない形は、印の描き直しより前に届いている)
            Assert.False(await RegisterButton(page).IsEnabledAsync());
        }

        // 鍵を放すと、C0005 を読み終わり、続けて C0004 を読む。C0005 を読み終わっても、まだ C0004 の読み込みの途中なので、押せないまま
        // (前の得意先の中身では押せない)。C0004 を読み終わって、請求書の見出しに出たら、押せる
        await page.GetByTestId("target-customer").Filter(new() { HasText = "C0004 みなも北町マート" }).WaitForAsync();
        Assert.True(await RegisterButton(page).IsEnabledAsync());

        // 押せるようになったのは、C0004 を読み終わったときの1回だけ(読み込みの途中にも、C0005 を読み終わったところでも、押せるようにならない)
        Assert.Equal(["C0004 みなも北町マート"], await page.EvaluateAsync<string[]>("() => window.tonyakitEnabledWith"));
    });

    [Fact(DisplayName = "入金の登録の画面で、多く入った分は繰り越しとして記録され、次の入金の登録で、繰り越しの残りを使える(繰り越しを使う額の欄は、繰り越しの残りがあるときだけ出る)。消し込む請求書が無いときは、差額ではなく登録できないことが出る。消し込む請求書が無いまま、または足りない分の記録のしかたを選ばずに登録すると、理由が出て、何も登録されない")]
    public Task Excess_is_carried_forward_and_used_next_time() => fixture.RunAsync("payment-edit-carry-forward", async page =>
    {
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);

        // 1枚目の請求書(3,218円)に、4,000円の入金があった。繰り越しの残りは無いので、繰り越しを使う額の欄は出ない
        var first = await ShipAndInvoiceAsync(page);
        await OpenAsync(page);
        await SelectCustomerAsync(page, Customer);
        Assert.Equal([first], await page.GetByTestId("open-invoice-number").AllInnerTextsAsync());
        Assert.Equal(0, await page.GetByLabel("繰り越しを使う額").CountAsync());
        await page.GetByLabel("入金額").FillAsync("4000");

        // 「当てる」を外すと、消し込む請求書が無いので、差額(多い分の繰り越し)ではなく、登録できないことが出る。
        // 押しても、理由が出て、何も登録されない。「当てる」に戻すと、差額が出る
        var apply = page.GetByLabel("当てる", new() { Exact = true });
        await apply.UncheckAsync();
        await page.GetByTestId("no-applications").WaitForAsync();
        Assert.Equal(0, await page.GetByTestId("difference").CountAsync());
        await RegisterButton(page).ClickAsync();
        Assert.Equal("消し込む請求書を、1つ以上選んでください。", await page.GetByTestId("error").InnerTextAsync());
        Assert.EndsWith("/payments/new", page.Url);
        await apply.CheckAsync();

        // 多い分 782円は、繰り越しとして記録する
        await page.GetByTestId("difference").Filter(new() { HasText = "多い分 782円" }).WaitForAsync();
        await RegisterButton(page).ClickAsync();
        await page.WaitForURLAsync(PaymentUrl());
        Assert.Equal("繰り越し 782円", await page.GetByTestId("payment-difference").InnerTextAsync());
        Assert.Equal(("0円", "782円", "-782円"), await page.ReceivableOfAsync(fixture.OfficeUrl, Customer));

        // 2枚目の請求書(3,218円)に、繰り越しの 782円と、2,400円の入金を当てる。足りない分は 36円
        var second = await ShipAndInvoiceAsync(page);
        await OpenAsync(page);
        await SelectCustomerAsync(page, Customer);
        Assert.Equal([second], await page.GetByTestId("open-invoice-number").AllInnerTextsAsync());
        Assert.Equal("繰り越しの残り 782円", await page.GetByTestId("carry-forward-balance").InnerTextAsync());
        await page.GetByLabel("繰り越しを使う額").FillAsync("782");
        await page.GetByLabel("入金額").FillAsync("2400");
        await page.GetByTestId("difference").Filter(new() { HasText = "足りない分 36円" }).WaitForAsync();
        Assert.Equal("3,182円", await page.GetByTestId("received-total").InnerTextAsync());

        // 足りない分の記録のしかたを選ばずに登録すると、理由が出て、何も登録されない(打った中身は残る)
        await RegisterButton(page).ClickAsync();
        Assert.Equal(
            "差額があるときは、差額の種類(手数料・値引き・繰り越し)を選んでください。",
            await page.GetByTestId("error").InnerTextAsync());
        Assert.EndsWith("/payments/new", page.Url);
        Assert.Equal("2400", await page.GetByLabel("入金額").InputValueAsync());

        // 値引きを選んで登録する(さきの登録は通っていないので、開いたときの最後の連番のままで登録できる)
        await page.GetByLabel("値引き").CheckAsync();
        await RegisterButton(page).ClickAsync();
        await page.WaitForURLAsync(PaymentUrl());
        Assert.Equal("2,400円", await page.GetByTestId("received-amount").InnerTextAsync());
        Assert.Equal("782円", await page.GetByTestId("carry-forward-used").InnerTextAsync());
        Assert.Equal("値引き 36円", await page.GetByTestId("payment-difference").InnerTextAsync());
        Assert.Equal("3,218円", await page.GetByTestId("applied-amount").InnerTextAsync());

        // 得意先Fの売掛は0(繰り越しの残りも使い切った)
        Assert.Equal(("0円", "0円", "0円"), await page.ReceivableOfAsync(fixture.OfficeUrl, Customer));
    });

    [Fact(DisplayName = "入金の登録の画面で、得意先に合計がマイナスの請求書(返品の請求書)があると、当てる請求書には出さず、番号と額を出して、差額を手数料や値引きにしないよう知らせる")]
    public Task Negative_invoice_is_shown_with_a_warning() => fixture.RunAsync("payment-edit-negative", async page =>
    {
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.SignInAsync(fixture.WarehouseUrl, SampleAccounts.Warehouse);

        // 得意先Fに即席みそ汁を10個出荷して、請求書(3,218円)を出す。そのうち1個を返品して、返品の請求書を出す
        // (298円と消費税 23円の、マイナス。−321円)
        var (_, shipment) = await page.OrderAndShipAsync(
            fixture.OfficeUrl, fixture.WarehouseUrl, Customer, ("P0015 即席みそ汁 10食", 10));
        var invoice = await page.IssuePerSaleInvoiceAsync(fixture.OfficeUrl, shipment);
        Assert.Equal("3,218円", await page.GetByTestId("invoice-total").InnerTextAsync());
        var invoiceUrl = page.Url;
        await page.OpenSaleOfShipmentAsync(fixture.OfficeUrl, shipment);
        var returned = await page.ReturnFromOpenSaleAsync("P0015 即席みそ汁 10食", 1);
        var negative = await page.IssuePerSaleInvoiceOfSaleAsync(fixture.OfficeUrl, returned);
        var negativeUrl = page.Url;
        Assert.Equal("-321円", await page.GetByTestId("invoice-total").InnerTextAsync());

        // マイナスの請求書も、売掛の残高には入る(3,218円 − 321円)
        Assert.Equal(("2,897円", "0円", "2,897円"), await page.ReceivableOfAsync(fixture.OfficeUrl, Customer));

        // 入金の登録の画面:当てる請求書は 3,218円の請求書だけ。マイナスの請求書は、番号と額を出して、
        // 差額を手数料や値引きにしないよう知らせる(請求日は、今日(本物の時計)なので見ない)
        await OpenAsync(page);
        await SelectCustomerAsync(page, Customer);
        Assert.Equal([invoice], await page.GetByTestId("open-invoice-number").AllInnerTextsAsync());
        var warning = page.GetByTestId("negative-invoices");
        var negativeLine = Assert.Single(await warning.GetByTestId("negative-invoice").AllInnerTextsAsync());
        Assert.StartsWith(negative + "(請求日 ", negativeLine);
        Assert.EndsWith(")-321円", negativeLine);
        Assert.Contains("差額を手数料や値引きにしないでください", await warning.InnerTextAsync());

        // 片付け:2枚の請求書を取り消して、得意先Fの売掛を0に戻す(マイナスの請求書には消し込めないので、入金では0にできない)。
        // 2つの売上は、まだ請求書を出していない売上に戻る(ほかのテストは、自分の出荷の売上にだけ請求書を出すので、響かない)
        await CancelInvoiceAsync(page, negativeUrl);
        await CancelInvoiceAsync(page, invoiceUrl);
        Assert.Equal(("0円", "0円", "0円"), await page.ReceivableOfAsync(fixture.OfficeUrl, Customer));
    });

    /// <summary>請求書の画面を開いて、取り消す(出し直さない)。取り消したことが、請求書の状態に出るまで待つ。</summary>
    private static async Task CancelInvoiceAsync(IPage page, string invoiceUrl)
    {
        await page.GotoAsync(invoiceUrl);
        await page.GetByRole(AriaRole.Button, new() { Name = "取り消す(出し直さない)" }).ClickAsync();
        await page.GetByTestId("cancel-confirmation").GetByRole(AriaRole.Button, new() { Name = "取り消す", Exact = true }).ClickAsync();
        await page.GetByTestId("invoice-status").Filter(new() { HasText = "取消" }).WaitForAsync();
    }

    /// <summary>得意先Fに即席みそ汁を10個出荷して、都度請求の請求書(3,218円)を出す。請求書の番号を返す。</summary>
    private async Task<string> ShipAndInvoiceAsync(IPage page)
    {
        var (_, shipment) = await page.OrderAndShipAsync(
            fixture.OfficeUrl, fixture.WarehouseUrl, Customer, ("P0015 即席みそ汁 10食", 10));
        var invoiceNumber = await page.IssuePerSaleInvoiceAsync(fixture.OfficeUrl, shipment);
        Assert.Equal("3,218円", await page.GetByTestId("invoice-total").InnerTextAsync());
        return invoiceNumber;
    }

    /// <summary>入金の登録の画面を開く(事務にログインしておく)。</summary>
    private async Task OpenAsync(IPage page)
    {
        await page.GotoAsync(fixture.OfficeUrl + "/payments/new");
        await page.Heading("入金の登録").WaitForAsync();
    }

    /// <summary>得意先を選び、その得意先の請求書を読み終わるまで待つ(読み終わると、選んだ得意先の名前が、請求書の見出しに出る)。</summary>
    private static async Task SelectCustomerAsync(IPage page, string customer)
    {
        await page.GetByLabel("得意先").SelectOptionAsync(new SelectOptionValue { Label = customer });
        await page.GetByTestId("target-customer").Filter(new() { HasText = customer }).WaitForAsync();
    }

    private static ILocator RegisterButton(IPage page) => page.GetByRole(AriaRole.Button, new() { Name = "登録する" });

    private static string Normalize(string text) => string.Join(' ', text.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));

    /// <summary>入金の詳しくの場所。</summary>
    [GeneratedRegex("/payments/[0-9a-f-]{36}$")]
    private static partial Regex PaymentUrl();
}
