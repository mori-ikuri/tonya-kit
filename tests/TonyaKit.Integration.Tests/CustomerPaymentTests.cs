using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.Billing;
using TonyaKit.Domain;
using TonyaKit.Domain.Billing;
using TonyaKit.Infrastructure.Persistence;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 入金と消込(docs/phase-1.md 1-4。docs/03-business.md の「入金と消込」。S13)。
/// 入金を、得意先の発行済みの請求書に消し込み、差額は、手数料・値引き・繰り越しのどれかとして記録する。番号の頭は CP。
/// 売掛の残高 = 発行済みの請求書の残りの合計 − 繰り越しの残り。
/// テストの時計の初めは、日本時間の 2026/01/05。得意先A(C0001)は20日締め・翌月末、得意先C(C0003)は都度請求・翌月末。
/// 得意先Cの、緑茶 500ml(P0001)24本の売上の請求書は、2,148円 + 消費税 171円 = 2,319円。
/// </summary>
public sealed class CustomerPaymentTests : IAsyncLifetime
{
    private static readonly DateOnly January20 = new(2026, 1, 20);
    private static readonly DateOnly January29 = new(2026, 1, 29);

    private static readonly string[] PaymentTables = ["customer_payments", "customer_payment_applications"];

    private static readonly string[] InvoiceTables =
        ["invoices", "invoice_lines", "invoice_tax_summaries", "invoice_sales", "invoice_number_counters", "audit_logs"];

    private readonly TestApp _app = new();

    private DateOnly Today => JapanCalendar.DateOf(_app.Clock.GetUtcNow());

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "S13 の形:振込手数料が差し引かれた入金(請求の金額 − 660円)を、手数料 660円として消し込むと、請求書の残りも売掛の残高も0になる。番号は CP、得意先ごとの連番は1")]
    public async Task Transfer_fee_is_recorded_and_the_receivable_is_settled()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24), ("P0008", 24));
        AdvanceTo(January20);
        var issued = await IssueClosingAsync("C0001");
        var total = (await _app.Invoices.FindAsync(issued.Id))!.TotalAmount;
        Assert.Equal(7_018m, total);
        AdvanceTo(January29);

        // 入金の前:売掛の残高は、請求書の合計。入金の登録の画面には、その請求書が、合計のまま出る
        Assert.Equal((total, 0m, total), Describe(await ReceivableAsync("C0001")));
        var target = await TargetAsync("C0001");
        Assert.Equal((0, 0m), (target.LastSequence, target.CarryForwardBalance));
        var open = Assert.Single(target.OpenInvoices);
        Assert.Equal(
            (issued.Id, "IV-2601-0001", January20, new DateOnly(2026, 2, 28), total, 0m, total),
            (open.InvoiceId, open.Number, open.IssueDate, open.DueDate, open.TotalAmount, open.AppliedAmount, open.OpenAmount));

        var registeredAt = _app.Clock.GetUtcNow();
        var registered = await RegisterAsync(
            Request(target, total - 660m, (issued.Id, total)) with
            {
                DifferenceKind = PaymentDifferenceKind.Fee,
                DifferenceAmount = 660m,
            });

        // 差額は手数料として記録され、請求書の残りと売掛の残高は0
        Assert.Equal("CP-2601-0001", registered.Number);
        Assert.Equal((0m, 0m, 0m), Describe(await ReceivableAsync("C0001")));
        var after = await TargetAsync("C0001");
        Assert.Equal((1, 0m), (after.LastSequence, after.CarryForwardBalance));
        Assert.Empty(after.OpenInvoices);

        var invoicePayments = await _app.Payments.FindInvoicePaymentsAsync(issued.Id);
        Assert.NotNull(invoicePayments);
        Assert.Equal(
            ("IV-2601-0001", InvoiceStatus.Issued, total, total, 0m, true),
            (invoicePayments.InvoiceNumber, invoicePayments.Status, invoicePayments.TotalAmount, invoicePayments.AppliedAmount,
                invoicePayments.OpenAmount, invoicePayments.HasPayments));
        Assert.Equal(
            [(registered.Id, "CP-2601-0001", January29, total)],
            invoicePayments.Payments.Select(payment => (payment.PaymentId, payment.PaymentNumber, payment.ReceivedOn, payment.Amount)));

        var detail = await _app.Payments.FindAsync(registered.Id);
        Assert.NotNull(detail);
        Assert.Equal(
            ("CP-2601-0001", "C0001", "みなも東町ストア", January29),
            (detail.Number, detail.CustomerCode, detail.CustomerName, detail.ReceivedOn));
        Assert.Equal(
            (total - 660m, 0m, (PaymentDifferenceKind?)PaymentDifferenceKind.Fee, 660m, total),
            (detail.ReceivedAmount, detail.CarryForwardUsed, detail.DifferenceKind, detail.DifferenceAmount, detail.AppliedAmount));
        Assert.Equal(
            [(issued.Id, "IV-2601-0001", January20, InvoiceStatus.Issued, total)],
            detail.Applications.Select(line => (line.InvoiceId, line.InvoiceNumber, line.InvoiceIssueDate, line.InvoiceStatus, line.Amount)));
        Assert.Equal(("事務(見本)", registeredAt), (detail.RecordedByName, detail.RecordedAt));

        var summary = Assert.Single(await _app.Payments.ListAsync());
        Assert.Equal(
            (registered.Id, "CP-2601-0001", January29, "みなも東町ストア", total - 660m, (PaymentDifferenceKind?)PaymentDifferenceKind.Fee, 660m),
            (summary.Id, summary.Number, summary.ReceivedOn, summary.CustomerName, summary.ReceivedAmount, summary.DifferenceKind,
                summary.DifferenceAmount));

        // DBには、得意先ごとの連番1と、差額の種類が名前で入る
        Assert.Equal(
            ["CP-2601-0001:1:Fee:660:6358"],
            await _app.QueryStringsAsync(
                "SELECT number || ':' || customer_sequence || ':' || difference_kind || ':' || difference_amount || ':' || received_amount"
                + " FROM customer_payments"));
    }

    [Fact(DisplayName = "入金の登録は、監査の記録(入金・作成)に、番号・得意先・連番・入金日・額・差額・消込の行を残す")]
    public async Task Registration_is_audited()
    {
        var (_, invoice) = await ShipAndInvoicePerSaleAsync();
        var registered = await RegisterAsync(
            await RequestAsync("C0003", 2_219m, (invoice.Id, 2_319m)) with
            {
                DifferenceKind = PaymentDifferenceKind.Discount,
                DifferenceAmount = 100m,
            });

        Assert.Equal(
            [$"CustomerPayment:Create:{registered.Id}:CP-2601-0001:事務(見本):"],
            await _app.QueryStringsAsync(
                "SELECT target_type || ':' || action || ':' || target_id || ':' || target_number || ':' || actor_name || ':'"
                + " || coalesce(before::text, '') FROM audit_logs WHERE target_type = 'CustomerPayment'"));
        var json = Assert.Single(await _app.QueryStringsAsync(
            "SELECT after::text FROM audit_logs WHERE target_type = 'CustomerPayment'"));
        using var document = JsonDocument.Parse(json);
        var after = document.RootElement;
        Assert.Equal(
            ("CP-2601-0001", (await _app.CustomerIdAsync("C0003")).ToString(), 1, "2026-01-05"),
            (after.GetProperty("Number").GetString(), after.GetProperty("CustomerId").GetString(),
                after.GetProperty("CustomerSequence").GetInt32(), after.GetProperty("ReceivedOn").GetString()));
        Assert.Equal(
            (2_219m, 0m, "Discount", 100m),
            (after.GetProperty("ReceivedAmount").GetDecimal(), after.GetProperty("CarryForwardUsed").GetDecimal(),
                after.GetProperty("DifferenceKind").GetString(), after.GetProperty("DifferenceAmount").GetDecimal()));
        var application = Assert.Single(after.GetProperty("Applications").EnumerateArray().ToList());
        Assert.Equal(
            (invoice.Id.ToString(), 2_319m),
            (application.GetProperty("InvoiceId").GetString(), application.GetProperty("Amount").GetDecimal()));
    }

    [Fact(DisplayName = "まとめて:1件の入金で、いくつもの請求書(得意先Cの都度請求の2枚)を消し込む。入金の登録の画面には、発行日・番号の順に並ぶ")]
    public async Task One_payment_settles_several_invoices()
    {
        var (_, first) = await ShipAndInvoicePerSaleAsync();
        var (_, second) = await ShipAndInvoicePerSaleAsync(12);
        var target = await TargetAsync("C0003");
        Assert.Equal(
            [("IV-2601-0001", 2_319m), ("IV-2601-0002", 1_159m)],
            target.OpenInvoices.Select(invoice => (invoice.Number, invoice.OpenAmount)));
        Assert.Equal((3_478m, 0m, 3_478m), Describe(await ReceivableAsync("C0003")));

        var registered = await RegisterAsync(Request(target, 3_478m, (second.Id, 1_159m), (first.Id, 2_319m)));

        Assert.Equal((0m, 0m, 0m), Describe(await ReceivableAsync("C0003")));
        Assert.Empty((await TargetAsync("C0003")).OpenInvoices);
        var detail = await _app.Payments.FindAsync(registered.Id);
        Assert.Equal(
            [("IV-2601-0001", 2_319m), ("IV-2601-0002", 1_159m)],
            detail!.Applications.Select(line => (line.InvoiceNumber, line.Amount)));
        Assert.Equal(3_478m, detail.AppliedAmount);
    }

    [Fact(DisplayName = "一部だけ:請求書の残りより少ない額を消し込むと、残った額が、請求書の残りと売掛の残高に出る。残りは、あとの入金で消し込める(番号の年月は、入金日ではなく、登録した日の年月)")]
    public async Task Partial_payment_leaves_the_rest_open()
    {
        var (_, invoice) = await ShipAndInvoicePerSaleAsync();

        var first = await RegisterAsync(await RequestAsync("C0003", 1_000m, (invoice.Id, 1_000m)));

        Assert.Equal((1_319m, 0m, 1_319m), Describe(await ReceivableAsync("C0003")));
        var open = Assert.Single((await TargetAsync("C0003")).OpenInvoices);
        Assert.Equal((2_319m, 1_000m, 1_319m), (open.TotalAmount, open.AppliedAmount, open.OpenAmount));

        // 2/2 に、1/31 に入った残りを登録する
        AdvanceTo(new DateOnly(2026, 2, 2));
        var second = await RegisterAsync(
            await RequestAsync("C0003", 1_319m, (invoice.Id, 1_319m)) with { ReceivedOn = new DateOnly(2026, 1, 31) });

        Assert.Equal(("CP-2601-0001", "CP-2602-0002"), (first.Number, second.Number));
        Assert.Equal((0m, 0m, 0m), Describe(await ReceivableAsync("C0003")));
        Assert.Empty((await TargetAsync("C0003")).OpenInvoices);
        var payments = await _app.Payments.FindInvoicePaymentsAsync(invoice.Id);
        Assert.Equal(
            [("CP-2601-0001", new DateOnly(2026, 1, 5), 1_000m), ("CP-2602-0002", new DateOnly(2026, 1, 31), 1_319m)],
            payments!.Payments.Select(payment => (payment.PaymentNumber, payment.ReceivedOn, payment.Amount)));
        Assert.Equal((2_319m, 0m), (payments.AppliedAmount, payments.OpenAmount));
        Assert.Equal(
            ["CP-2601-0001:1", "CP-2602-0002:2"],
            await _app.QueryStringsAsync(
                "SELECT number || ':' || customer_sequence FROM customer_payments ORDER BY customer_sequence"));
    }

    [Fact(DisplayName = "多く入った:多い分を繰り越し(次回に回す)にすると、繰り越しの残りに入り、売掛の残高がマイナスになる。次の請求書には、入金と繰り越しを合わせて当てられる(繰り越しの残りより多くは使えない)")]
    public async Task Overpayment_is_carried_forward_to_the_next_invoice()
    {
        var (_, first) = await ShipAndInvoicePerSaleAsync();
        await RegisterAsync(
            await RequestAsync("C0003", 3_000m, (first.Id, 2_319m)) with
            {
                DifferenceKind = PaymentDifferenceKind.CarryForward,
                DifferenceAmount = 681m,
            });

        Assert.Equal((0m, 681m, -681m), Describe(await ReceivableAsync("C0003")));
        Assert.Equal(681m, (await TargetAsync("C0003")).CarryForwardBalance);

        var (_, second) = await ShipAndInvoicePerSaleAsync();
        Assert.Equal((2_319m, 681m, 1_638m), Describe(await ReceivableAsync("C0003")));

        var tooMuch = await _app.Payments.RegisterAsync(
            await RequestAsync("C0003", 1_637m, (second.Id, 2_319m)) with { CarryForwardUsed = 682m }, TestApp.OfficeClerk);
        Assert.Equal(PaymentErrors.CarryForwardUsedExceedsBalance, tooMuch.Error);

        var used = await RegisterAsync(
            await RequestAsync("C0003", 1_638m, (second.Id, 2_319m)) with { CarryForwardUsed = 681m });

        Assert.Equal("CP-2601-0002", used.Number);
        Assert.Equal((0m, 0m, 0m), Describe(await ReceivableAsync("C0003")));
        var target = await TargetAsync("C0003");
        Assert.Equal((2, 0m), (target.LastSequence, target.CarryForwardBalance));
        Assert.Empty(target.OpenInvoices);
        var detail = await _app.Payments.FindAsync(used.Id);
        Assert.Equal(
            (1_638m, 681m, (PaymentDifferenceKind?)null, 0m, 2_319m),
            (detail!.ReceivedAmount, detail.CarryForwardUsed, detail.DifferenceKind, detail.DifferenceAmount, detail.AppliedAmount));
        Assert.Equal(
            [("CP-2601-0002", 681m), ("CP-2601-0001", 0m)],
            (await _app.Payments.ListAsync()).Select(payment => (payment.Number, payment.CarryForwardUsed)));
    }

    [Fact(DisplayName = "消し込めるのは、その得意先の発行済みの請求書だけ。ほかの得意先の請求書・取り消した請求書・まだ請求書を出していない売上・無い請求書は断られ、何も足されず、番号も進まない")]
    public async Task Only_issued_invoices_of_the_customer_can_be_settled()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var otherCustomers = await IssueClosingAsync("C0001");
        var (_, cancelled) = await ShipAndInvoicePerSaleAsync();
        await CancelInvoiceAsync(cancelled.Id);
        var (_, issued) = await ShipAndInvoicePerSaleAsync();
        var uninvoicedSaleId = await _app.ShipNewAsync("C0003", ("P0001", 24));
        var before = await PaymentRowsAsync();

        Guid[] notOpen = [otherCustomers.Id, cancelled.Id, uninvoicedSaleId, Guid.CreateVersion7()];
        foreach (var invoiceId in notOpen)
        {
            var refused = await _app.Payments.RegisterAsync(
                await RequestAsync("C0003", 2_319m, (invoiceId, 2_319m)), TestApp.OfficeClerk);
            Assert.Equal(PaymentErrors.InvoiceNotOpen, refused.Error);
        }

        var missingCustomer = await _app.Payments.RegisterAsync(
            await RequestAsync("C0003", 2_319m, (issued.Id, 2_319m)) with { CustomerId = Guid.CreateVersion7() },
            TestApp.OfficeClerk);
        Assert.Equal(ApplicationErrors.CustomerNotFound, missingCustomer.Error);

        // 決まりに反する入金(今日より後の入金日・残りより多い額)も、番号を採る前に断る
        var future = await _app.Payments.RegisterAsync(
            await RequestAsync("C0003", 2_319m, (issued.Id, 2_319m)) with { ReceivedOn = Today.AddDays(1) }, TestApp.OfficeClerk);
        Assert.Equal(PaymentErrors.ReceivedOnInFuture, future.Error);
        var exceeding = await _app.Payments.RegisterAsync(
            await RequestAsync("C0003", 2_320m, (issued.Id, 2_320m)), TestApp.OfficeClerk);
        Assert.Equal(PaymentErrors.ApplicationExceedsOpenAmount, exceeding.Error);

        Assert.Equal(before, await PaymentRowsAsync());
        Assert.Empty(await PaymentAuditAsync());
        var registered = await RegisterAsync(await RequestAsync("C0003", 2_319m, (issued.Id, 2_319m)));
        Assert.Equal("CP-2601-0001", registered.Number);
    }

    [Fact(DisplayName = "同じ得意先の入金を2人が同時に登録すると、あとから保存した人は「ぶつかった」になる(同じ連番を、DBの一意の索引が断る)。入金は1件だけで、二重に消し込まれない")]
    public async Task Concurrent_registrations_for_the_same_customer_conflict()
    {
        var (_, invoice) = await ShipAndInvoicePerSaleAsync();
        var request = await RequestAsync("C0003", 2_319m, (invoice.Id, 2_319m));

        // 読み出しを終えて保存する直前に、ほかの人が、同じ画面の中身で、同じ得意先の入金を登録する
        _app.Interruptions.BeforeNextSave(async () =>
        {
            var other = await _app.Payments.RegisterAsync(request, TestApp.OfficeClerk);
            Assert.True(other.IsSuccess, other.Error?.Message);
        });

        var result = await _app.Payments.RegisterAsync(request, TestApp.OfficeClerk);

        // 先に保存した人の入金だけが残る(あとの人が採った番号 CP-2601-0001 は、欠番になる。docs/05 §7)
        Assert.Equal(ApplicationErrors.Conflict, result.Error);
        Assert.Equal(["CP-2601-0002"], (await _app.Payments.ListAsync()).Select(payment => payment.Number));
        Assert.Equal(["Create:CP-2601-0002"], await PaymentAuditAsync());
        Assert.Equal((0m, 0m, 0m), Describe(await ReceivableAsync("C0003")));
        Assert.Equal(["2319"], await _app.QueryStringsAsync("SELECT amount::text FROM customer_payment_applications"));
    }

    [Fact(DisplayName = "画面を開いたあとに、ほかの人が同じ得意先の入金を登録していたら(最後の連番が違う)、「ぶつかった」になり、何も足されず、番号も進まない。開き直せば登録できる")]
    public async Task Stale_target_conflicts()
    {
        var (_, first) = await ShipAndInvoicePerSaleAsync();
        var (_, second) = await ShipAndInvoicePerSaleAsync();
        var stale = await RequestAsync("C0003", 2_319m, (second.Id, 2_319m));
        await RegisterAsync(await RequestAsync("C0003", 2_319m, (first.Id, 2_319m)));
        var before = await PaymentRowsAsync();

        var result = await _app.Payments.RegisterAsync(stale, TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, result.Error);
        Assert.Equal(before, await PaymentRowsAsync());
        Assert.Equal(["Create:CP-2601-0001"], await PaymentAuditAsync());

        var reopened = await RegisterAsync(await RequestAsync("C0003", 2_319m, (second.Id, 2_319m)));
        Assert.Equal("CP-2601-0002", reopened.Number);
    }

    [Fact(DisplayName = "入金を消し込んだ請求書は、取り消しも出し直しもできず、何も変わらない(消し込んでいない請求書は、いままでどおり取り消せる)")]
    public async Task Invoice_with_payments_cannot_be_cancelled_or_reissued()
    {
        await _app.ShipNewAsync("C0001", ("P0001", 24));
        AdvanceTo(January20);
        var issued = await IssueClosingAsync("C0001");
        await RegisterAsync(await RequestAsync("C0001", 1_000m, (issued.Id, 1_000m)));
        var opened = await _app.Invoices.FindAsync(issued.Id);
        var before = await InvoiceRowsAsync();

        var cancel = await _app.Invoices.CancelAsync(new InvoiceCancelRequest(issued.Id, opened!.Version), TestApp.OfficeClerk);
        var reissue = await _app.Invoices.ReissueAsync(
            await _app.ReissueRequestAsync(issued.Id, opened.Version), TestApp.OfficeClerk);

        Assert.Equal(BillingErrors.InvoiceHasPayments, cancel.Error);
        Assert.Equal(BillingErrors.InvoiceHasPayments, reissue.Error);
        Assert.Equal("入金を消し込んだ請求書は、取り消せません。", cancel.Error!.Message);
        Assert.Equal(before, await InvoiceRowsAsync());
        Assert.True((await _app.Payments.FindInvoicePaymentsAsync(issued.Id))!.HasPayments);

        var (_, other) = await ShipAndInvoicePerSaleAsync();
        Assert.False((await _app.Payments.FindInvoicePaymentsAsync(other.Id))!.HasPayments);
        await CancelInvoiceAsync(other.Id);
    }

    [Theory(DisplayName = "取り消しと入金の登録が同時に走ると、取り消した請求書に消込が残ることがある(REPEATABLE READ では防げない重なり)。その額は繰り越しの残りに入るので、売掛の数は崩れず、出し直した請求書に当てられる")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancel_racing_with_a_payment_keeps_the_receivable_consistent(bool cancelDuringRegistration)
    {
        var (saleId, invoice) = await ShipAndInvoicePerSaleAsync();
        var opened = await _app.Invoices.FindAsync(invoice.Id);
        var request = await RequestAsync("C0003", 2_319m, (invoice.Id, 2_319m));
        if (cancelDuringRegistration)
        {
            // 入金の登録が読み出しを終えて保存する直前に、ほかの人が請求書を取り消す(まだ消込が無いので、取り消せる)
            _app.Interruptions.BeforeNextSave(() => CancelInvoiceAsync(invoice.Id));
            await RegisterAsync(request);
        }
        else
        {
            // 取り消しが読み出しを終えて保存する直前に、ほかの人が入金を登録する(まだ発行済みなので、消し込める)
            _app.Interruptions.BeforeNextSave(() => RegisterAsync(request));
            var cancelled = await _app.Invoices.CancelAsync(
                new InvoiceCancelRequest(invoice.Id, opened!.Version), TestApp.OfficeClerk);
            Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
        }

        // どちらの順でも、取り消した請求書に、消込が残る
        var payments = await _app.Payments.FindInvoicePaymentsAsync(invoice.Id);
        Assert.Equal((InvoiceStatus.Cancelled, 2_319m), (payments!.Status, payments.AppliedAmount));

        // 受け取った額は、繰り越しの残りに入る(発行済みの請求書は無いので、売掛の残高はマイナス)
        Assert.Equal((0m, 2_319m, -2_319m), Describe(await ReceivableAsync("C0003")));

        // 売上は、まだ請求していない売上に戻るので、出し直せる。出し直した請求書に、繰り越しを当てると、売掛の残高は0
        var reissued = await IssuePerSaleAsync(saleId);
        Assert.Equal((2_319m, 2_319m, 0m), Describe(await ReceivableAsync("C0003")));
        await RegisterAsync(await RequestAsync("C0003", 0m, (reissued.Id, 2_319m)) with { CarryForwardUsed = 2_319m });
        Assert.Equal((0m, 0m, 0m), Describe(await ReceivableAsync("C0003")));
    }

    [Theory(DisplayName = "DBに直接つないでも、入金と消込の行は、書き換え・削除・表を空にすることができない(足すだけ)")]
    [InlineData("UPDATE customer_payments SET received_amount = received_amount + 1")]
    [InlineData("UPDATE customer_payments SET number = number")]
    [InlineData("DELETE FROM customer_payments")]
    [InlineData("TRUNCATE customer_payments CASCADE")]
    [InlineData("UPDATE customer_payment_applications SET amount = amount - 1")]
    [InlineData("DELETE FROM customer_payment_applications")]
    [InlineData("TRUNCATE customer_payment_applications")]
    public async Task Payments_cannot_be_changed_in_the_database(string sql)
    {
        var (_, invoice) = await ShipAndInvoicePerSaleAsync();
        await RegisterAsync(
            await RequestAsync("C0003", 1_659m, (invoice.Id, 2_319m)) with
            {
                DifferenceKind = PaymentDifferenceKind.Fee,
                DifferenceAmount = 660m,
            });
        var before = await PaymentRowsAsync();

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(sql));

        Assert.Contains("足すだけの表", exception.MessageText);
        Assert.Equal(before, await PaymentRowsAsync());
    }

    [Theory(DisplayName = "DBの側でも、入金の額と差額の決まりを守る(金額は0以上・入金額か繰り越しを使った額がある・差額は、決まった種類なら1以上で、種類が無ければ0・連番は1からで、得意先ごとに1つの入金だけ)")]
    [InlineData("customer_sequence + 1", "-1", "0", "NULL", "0", "ck_customer_payments_amounts")]
    [InlineData("customer_sequence + 1", "0", "-1", "NULL", "0", "ck_customer_payments_amounts")]
    [InlineData("customer_sequence + 1", "0", "0", "NULL", "0", "ck_customer_payments_amounts")]
    [InlineData("0", "100", "0", "NULL", "0", "ck_customer_payments_amounts")]
    [InlineData("customer_sequence + 1", "100", "0", "'Fee'", "0", "ck_customer_payments_difference")]
    [InlineData("customer_sequence + 1", "100", "0", "NULL", "5", "ck_customer_payments_difference")]
    [InlineData("customer_sequence + 1", "100", "0", "'Rounding'", "5", "ck_customer_payments_difference")]
    [InlineData("customer_sequence", "100", "0", "NULL", "0", "ix_customer_payments_customer_sequence")]
    public async Task Database_keeps_payment_amounts_valid(
        string sequence, string receivedAmount, string carryForwardUsed, string differenceKind, string differenceAmount, string constraint)
    {
        var (_, invoice) = await ShipAndInvoicePerSaleAsync();
        await RegisterAsync(await RequestAsync("C0003", 2_319m, (invoice.Id, 2_319m)));

        // いまの入金の行を写して、決めた列だけを変えて足す(連番の「customer_sequence」は、同じ連番)
        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(
            $"""
            INSERT INTO customer_payments (
                id, number, customer_id, customer_sequence, received_on, received_amount, carry_forward_used,
                difference_kind, difference_amount, recorded_at, recorded_by_user_id, recorded_by_name)
            SELECT gen_random_uuid(), 'CP-2601-9999', customer_id, {sequence}, received_on,
                {receivedAmount}, {carryForwardUsed}, {differenceKind}, {differenceAmount},
                recorded_at, recorded_by_user_id, recorded_by_name
            FROM customer_payments
            """));

        Assert.Equal(constraint, exception.ConstraintName);
    }

    [Theory(DisplayName = "DBの側でも、消込の行は、1円以上で、1つの入金の中で同じ請求書は1回まで。無い請求書は指せない")]
    [InlineData("invoice_id", "0", "ck_customer_payment_applications_amount")]
    [InlineData("invoice_id", "1", "pk_customer_payment_applications")]
    [InlineData("gen_random_uuid()", "1", "fk_customer_payment_applications_invoices_invoice_id")]
    public async Task Database_keeps_applications_valid(string invoiceId, string amount, string constraint)
    {
        var (_, invoice) = await ShipAndInvoicePerSaleAsync();
        await RegisterAsync(await RequestAsync("C0003", 1_000m, (invoice.Id, 1_000m)));

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(
            $"""
            INSERT INTO customer_payment_applications (customer_payment_id, invoice_id, amount)
            SELECT customer_payment_id, {invoiceId}, {amount} FROM customer_payment_applications
            """));

        Assert.Equal(constraint, exception.ConstraintName);
    }

    [Theory(DisplayName = "作業のまとまりの中で、入金や消込の行を書き換え・消そうとしても、保存の前に止まる(トリガーの手前の守り)")]
    [InlineData("入金額を書き換える")]
    [InlineData("消込の額を書き換える")]
    [InlineData("入金を消す")]
    public async Task Unit_of_work_refuses_to_change_payments(string change)
    {
        var (_, invoice) = await ShipAndInvoicePerSaleAsync();
        await RegisterAsync(await RequestAsync("C0003", 2_319m, (invoice.Id, 2_319m)));
        var before = await PaymentRowsAsync();

        // 入金の口(ICustomerPaymentRepository)には、足す操作しか無い。ここでは、中の DbContext をじかに使って、まちがいを作る
        // (作業のまとまりを作る前に読む。作ったあとは、トランザクションの外の読み出しを、見張りが止める)
        var db = _app.CreateDbContext();
        var payment = await db.CustomerPayments.SingleAsync();
        await using var unitOfWork = new EfUnitOfWork(db);
        switch (change)
        {
            case "入金額を書き換える":
                db.Entry(payment).Property(entry => entry.ReceivedAmount).CurrentValue = 1m;
                break;
            case "消込の額を書き換える":
                db.Entry(payment.Applications[0]).Property(entry => entry.Amount).CurrentValue = 1m;
                break;
            default:
                db.CustomerPayments.Remove(payment);
                break;
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => unitOfWork.SaveChangesAsync());

        Assert.Contains("入金と消込は、足すだけです", exception.Message);
        Assert.Equal(before, await PaymentRowsAsync());
    }

    [Fact(DisplayName = "売掛の一覧は、すべての得意先を、コードの順に出す。請求の残りには、発行済みの請求書の残りだけが入り(取り消した請求書・まだ請求書を出していない売上は入らない)、売掛の残高 = 請求の残り − 繰り越しの残り")]
    public async Task Receivables_list_follows_the_rule()
    {
        // 得意先A:締めの請求書(7,018円)に、1,000円を入金。締めの日のあとの売上は、まだ請求書を出していないので入らない
        await _app.ShipNewAsync("C0001", ("P0001", 24), ("P0008", 24));
        AdvanceTo(January20);
        var closing = await IssueClosingAsync("C0001");
        await RegisterAsync(await RequestAsync("C0001", 1_000m, (closing.Id, 1_000m)));
        AdvanceTo(new DateOnly(2026, 1, 21));
        await _app.ShipNewAsync("C0001", ("P0001", 24));

        // 得意先C:取り消した請求書と、多く入った(500円を繰り越した)請求書
        var (_, cancelled) = await ShipAndInvoicePerSaleAsync();
        await CancelInvoiceAsync(cancelled.Id);
        var (_, issued) = await ShipAndInvoicePerSaleAsync();
        await RegisterAsync(
            await RequestAsync("C0003", 2_819m, (issued.Id, 2_319m)) with
            {
                DifferenceKind = PaymentDifferenceKind.CarryForward,
                DifferenceAmount = 500m,
            });

        var receivables = await _app.Payments.ListReceivablesAsync();

        var codes = (await _app.MasterData.ListCustomersAsync()).Select(customer => customer.Code).Order(StringComparer.Ordinal);
        Assert.Equal(codes, receivables.Select(receivable => receivable.CustomerCode));
        var customerA = receivables.Single(receivable => receivable.CustomerCode == "C0001");
        Assert.Equal(("みなも東町ストア", 6_018m, 0m, 6_018m), (customerA.CustomerName, customerA.OpenInvoiceAmount,
            customerA.CarryForwardBalance, customerA.ReceivableBalance));
        Assert.Equal((0m, 0m, 0m), Describe(receivables.Single(receivable => receivable.CustomerCode == "C0002")));
        Assert.Equal((0m, 500m, -500m), Describe(receivables.Single(receivable => receivable.CustomerCode == "C0003")));
    }

    [Fact(DisplayName = "入金の登録の画面の、当てる請求書は、その得意先の、残りのある発行済みの請求書だけ(全額を消し込んだ・取り消した・合計がマイナスの請求書は入らない)。合計がマイナスの請求書は、消し込めないが売掛の残高には入るので、当てる請求書とは別に返る")]
    public async Task Target_lists_only_invoices_with_an_open_amount()
    {
        var (paidSaleId, paid) = await ShipAndInvoicePerSaleAsync();
        var (_, partial) = await ShipAndInvoicePerSaleAsync();
        var (_, cancelled) = await ShipAndInvoicePerSaleAsync();
        await CancelInvoiceAsync(cancelled.Id);
        await RegisterAsync(await RequestAsync("C0003", 2_319m, (paid.Id, 2_319m)));
        await RegisterAsync(await RequestAsync("C0003", 1_000m, (partial.Id, 1_000m)));

        // 1/8 に、全額を消し込んだ請求書の売上を2本返品する(マイナスの請求書 −193円)。1/9 に、新しい請求書
        AdvanceTo(new DateOnly(2026, 1, 8));
        var returned = await _app.ReturnAsync(paidSaleId, ("P0001", 2));
        Assert.True(returned.IsSuccess, returned.Error?.Message);
        var negative = await IssuePerSaleAsync(returned.Value.SaleId);
        AdvanceTo(new DateOnly(2026, 1, 9));
        var (_, latest) = await ShipAndInvoicePerSaleAsync();

        var target = await TargetAsync("C0003");

        Assert.Equal((2, 0m), (target.LastSequence, target.CarryForwardBalance));
        Assert.Equal(
            [
                (partial.Id, new DateOnly(2026, 1, 5), 2_319m, 1_000m, 1_319m),
                (latest.Id, new DateOnly(2026, 1, 9), 2_319m, 0m, 2_319m),
            ],
            target.OpenInvoices.Select(invoice =>
                (invoice.InvoiceId, invoice.IssueDate, invoice.TotalAmount, invoice.AppliedAmount, invoice.OpenAmount)));

        // 合計がマイナスの請求書は、当てる請求書とは別に返る(画面は、差額を手数料や値引きにしないよう知らせる)
        Assert.Equal(
            [(negative.Id, negative.Number, new DateOnly(2026, 1, 8), -193m, 0m, -193m)],
            target.NegativeInvoices.Select(invoice =>
                (invoice.InvoiceId, invoice.Number, invoice.IssueDate, invoice.TotalAmount, invoice.AppliedAmount, invoice.OpenAmount)));
        Assert.Equal(-193m, (await _app.Payments.FindInvoicePaymentsAsync(negative.Id))!.OpenAmount);
        Assert.Equal((1_319m - 193m + 2_319m, 0m, 3_445m), Describe(await ReceivableAsync("C0003")));
    }

    [Fact(DisplayName = "請求書も入金も無い得意先を、入金の登録の画面で選ぶと、得意先だけが返る(最後の連番は0、繰り越しの残りは0、残りのある請求書は無い)。入金を消し込んでいない請求書の入金の欄は、消込が無く、残りは請求の金額のまま")]
    public async Task Reads_for_screens_without_payments()
    {
        // 得意先D(C0004)には、まだ請求書も入金も無い(入金の登録の画面は、「残りのある請求書はありません」と出す)
        var target = await TargetAsync("C0004");
        Assert.Equal(
            ("C0004", "みなも北町マート", 0, 0m),
            (target.CustomerCode, target.CustomerName, target.LastSequence, target.CarryForwardBalance));
        Assert.Empty(target.OpenInvoices);
        Assert.Empty(target.NegativeInvoices);

        // 請求書の画面の入金の欄:まだ入金を消し込んでいない請求書
        var (_, invoice) = await ShipAndInvoicePerSaleAsync();
        var payments = await _app.Payments.FindInvoicePaymentsAsync(invoice.Id);
        Assert.NotNull(payments);
        Assert.Empty(payments.Payments);
        Assert.Equal(
            (invoice.Number, InvoiceStatus.Issued, 2_319m, 0m, 2_319m, false),
            (payments.InvoiceNumber, payments.Status, payments.TotalAmount, payments.AppliedAmount, payments.OpenAmount,
                payments.HasPayments));
    }

    [Fact(DisplayName = "無い得意先・無い入金・無い請求書の読み出しは、何も返らない")]
    public async Task Reads_of_missing_things_return_nothing()
    {
        Assert.Null(await _app.Payments.FindTargetAsync(Guid.CreateVersion7()));
        Assert.Null(await _app.Payments.FindAsync(Guid.CreateVersion7()));
        Assert.Null(await _app.Payments.FindInvoicePaymentsAsync(Guid.CreateVersion7()));
        Assert.Empty(await _app.Payments.ListAsync());
    }

    [Fact(DisplayName = "入金のマイグレーションは、戻すと表とシーケンスが消え(足すだけの表の守りの関数は残る)、当て直すと、守りのトリガーが付いて、番号が1から始まる")]
    public async Task Payment_migration_can_be_rolled_back_and_reapplied()
    {
        var (_, invoice) = await ShipAndInvoicePerSaleAsync();
        await RegisterAsync(await RequestAsync("C0003", 1_000m, (invoice.Id, 1_000m)));

        await using (var db = _app.CreateDbContext())
        {
            var migrations = db.Database.GetMigrations().ToList();
            var previous = migrations[
                migrations.FindIndex(name => name.EndsWith("_AddCustomerPayments", StringComparison.Ordinal)) - 1];
            await db.GetService<IMigrator>().MigrateAsync(previous);
        }

        Assert.Empty(await _app.QueryStringsAsync(
            "SELECT table_name::text FROM information_schema.tables WHERE table_name LIKE 'customer_payment%'"));
        Assert.Empty(await _app.QueryStringsAsync(
            "SELECT sequence_name::text FROM information_schema.sequences WHERE sequence_name = 'customer_payment_number_seq'"));
        Assert.Equal(
            ["reject_append_only_change"],
            await _app.QueryStringsAsync("SELECT proname::text FROM pg_proc WHERE proname = 'reject_append_only_change'"));

        await _app.PrepareDatabaseAsync();

        var triggers = await _app.QueryStringsAsync(
            "SELECT tgname::text FROM pg_trigger WHERE NOT tgisinternal"
            + " AND tgrelid IN ('customer_payments'::regclass, 'customer_payment_applications'::regclass)");
        Assert.Equal(
            [
                "customer_payment_applications_append_only", "customer_payment_applications_no_truncate",
                "customer_payments_append_only", "customer_payments_no_truncate",
            ],
            triggers.Order(StringComparer.Ordinal));
        var registered = await RegisterAsync(await RequestAsync("C0003", 1_000m, (invoice.Id, 1_000m)));
        Assert.Equal("CP-2601-0001", registered.Number);
    }

    private static (decimal OpenInvoiceAmount, decimal CarryForwardBalance, decimal ReceivableBalance) Describe(
        CustomerReceivable receivable) =>
        (receivable.OpenInvoiceAmount, receivable.CarryForwardBalance, receivable.ReceivableBalance);

    /// <summary>入金の登録の画面で、開いたときの中身のまま、入金日を今日にして頼む形を作る(差額なし・繰り越しを使わない)。</summary>
    private CustomerPaymentRequest Request(
        PaymentTarget target, decimal receivedAmount, params (Guid InvoiceId, decimal Amount)[] applications) => new(
        target.CustomerId,
        target.LastSequence,
        Today,
        receivedAmount,
        CarryForwardUsed: 0m,
        DifferenceKind: null,
        DifferenceAmount: 0m,
        applications.Select(application => new PaymentApplicationInput(application.InvoiceId, application.Amount)).ToList());

    /// <summary>入金の登録の画面を開いて(得意先を選んで)、頼む形を作る。</summary>
    private async Task<CustomerPaymentRequest> RequestAsync(
        string customerCode, decimal receivedAmount, params (Guid InvoiceId, decimal Amount)[] applications) =>
        Request(await TargetAsync(customerCode), receivedAmount, applications);

    /// <summary>
    /// 入金を登録する(通ることを確かめる)。登録したあと、時計を1分進める
    /// (同じ時刻に登録した入金は、並びが決まらないので、テストでは登録ごとに時刻をずらす)。
    /// </summary>
    private async Task<CustomerPaymentRegistered> RegisterAsync(CustomerPaymentRequest request)
    {
        var registered = await _app.Payments.RegisterAsync(request, TestApp.OfficeClerk);
        Assert.True(registered.IsSuccess, registered.Error?.Message);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        return registered.Value;
    }

    private async Task<PaymentTarget> TargetAsync(string customerCode)
    {
        var target = await _app.Payments.FindTargetAsync(await _app.CustomerIdAsync(customerCode));
        Assert.NotNull(target);
        return target;
    }

    private async Task<CustomerReceivable> ReceivableAsync(string customerCode) =>
        (await _app.Payments.ListReceivablesAsync()).Single(receivable => receivable.CustomerCode == customerCode);

    /// <summary>得意先C(都度請求)に、緑茶 500ml を出荷して売上を立て、その売上の請求書を出す。</summary>
    private async Task<(Guid SaleId, InvoiceIssued Invoice)> ShipAndInvoicePerSaleAsync(int quantity = 24)
    {
        var saleId = await _app.ShipNewAsync("C0003", ("P0001", quantity));
        return (saleId, await IssuePerSaleAsync(saleId));
    }

    /// <summary>都度請求の請求書を出す。出したあと、時計を1分進める(発行した時刻をずらす)。</summary>
    private async Task<InvoiceIssued> IssuePerSaleAsync(Guid saleId)
    {
        var issued = await _app.Invoices.IssuePerSaleAsync(new PerSaleInvoiceRequest(saleId), TestApp.OfficeClerk);
        Assert.True(issued.IsSuccess, issued.Error?.Message);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        return issued.Value;
    }

    /// <summary>締めの見込みを開き、見ていた売上のまま、締めの請求書を出す。</summary>
    private async Task<InvoiceIssued> IssueClosingAsync(string customerCode)
    {
        var target = (await _app.Invoices.ListClosingTargetsAsync()).Single(candidate => candidate.CustomerCode == customerCode);
        var issued = await _app.Invoices.IssueClosingAsync(
            new ClosingInvoiceRequest(target.CustomerId, target.ClosingDate, target.Sales.Select(sale => sale.SaleId).ToList()),
            TestApp.OfficeClerk);
        Assert.True(issued.IsSuccess, issued.Error?.Message);
        return issued.Value;
    }

    /// <summary>請求書を開いて、その版のまま取り消す(通ることを確かめる)。</summary>
    private async Task CancelInvoiceAsync(Guid invoiceId)
    {
        var opened = await _app.Invoices.FindAsync(invoiceId);
        var cancelled = await _app.Invoices.CancelAsync(new InvoiceCancelRequest(invoiceId, opened!.Version), TestApp.OfficeClerk);
        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
    }

    /// <summary>テストの時計を、日本時間のその日(時刻はそのまま)まで進める。</summary>
    private void AdvanceTo(DateOnly date)
    {
        Assert.True(date >= Today, $"時計は戻せません({Today:yyyy-MM-dd} → {date:yyyy-MM-dd})。");
        _app.Clock.Advance(TimeSpan.FromDays(date.DayNumber - Today.DayNumber));
    }

    /// <summary>入金の監査の記録(「操作:番号」の、文字の順)。</summary>
    private async Task<List<string>> PaymentAuditAsync() =>
        (await _app.QueryStringsAsync(
            "SELECT action || ':' || target_number FROM audit_logs WHERE target_type = 'CustomerPayment'"))
        .Order(StringComparer.Ordinal)
        .ToList();

    /// <summary>入金の表の、いまの行(表の名前・行の版(xmin)・行の中身)。操作の前とあとで比べて、何も変わっていないことを確かめる。</summary>
    private Task<List<string>> PaymentRowsAsync() => RowsAsync(PaymentTables);

    /// <summary>請求書の表と監査の記録の、いまの行。</summary>
    private Task<List<string>> InvoiceRowsAsync() => RowsAsync(InvoiceTables);

    private async Task<List<string>> RowsAsync(IEnumerable<string> tables)
    {
        var rows = new List<string>();
        foreach (var table in tables)
        {
            rows.AddRange(await _app.QueryStringsAsync(
                $"SELECT '{table} ' || t.xmin::text || ' ' || t::text FROM {table} t ORDER BY t::text"));
        }

        return rows;
    }
}
