using System.Data;
using TonyaKit.Application;
using TonyaKit.Application.Billing;
using TonyaKit.Domain.Billing;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 入金と売掛の読み出し(docs/phase-1.md 1-4)。
/// 1つの文で読めるもの(売掛の一覧・入金の一覧)は、1つの文で読む(得意先ごとの合計も、文の中で出す)。
/// いくつもの文に分けて読むもの(入金の登録の画面・入金の詳しく・請求書の消込)は、作業のまとまりと同じく、
/// 見張りの印を立てて、REPEATABLE READ のトランザクションの中で読む(docs/05-architecture.md の5)。
/// 確かめ方:アプリがDBに打った文を記録する。文と文のあいだに、ほかの人の入金の登録を割り込ませる。
/// 得意先C(C0003)は都度請求で、緑茶 500ml(P0001)24本の売上の請求書は 2,319円。
/// </summary>
public sealed class CustomerPaymentReadTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "売掛の一覧と入金の一覧は、どちらも1つの文で読む(得意先ごとの合計も、文の中で出す)")]
    public async Task Lists_are_read_in_one_statement()
    {
        var invoice = await ShipAndInvoiceAsync();
        await RegisterAsync(invoice.Id, 1_000m);
        await RegisterAsync(invoice.Id, 300m);

        var (receivables, receivableStatements) = await _app.Sql.RecordAsync(() => _app.Payments.ListReceivablesAsync());
        var (payments, paymentStatements) = await _app.Sql.RecordAsync(() => _app.Payments.ListAsync());

        Assert.Single(receivableStatements);
        Assert.Equal(1_019m, receivables.Single(receivable => receivable.CustomerCode == "C0003").ReceivableBalance);
        Assert.Single(paymentStatements);
        Assert.Equal(["CP-2601-0002", "CP-2601-0001"], payments.Select(payment => payment.Number));
    }

    [Fact(DisplayName = "入金の登録の画面を読み出している途中(得意先の数を読んだあと)に、ほかの人が入金を登録しても、最後の連番と請求書の残りは、はじめの文の時点にそろう。その画面からの登録は「ぶつかった」になる")]
    public async Task Target_read_sees_one_point_in_time()
    {
        var invoice = await ShipAndInvoiceAsync();
        var customerId = await _app.CustomerIdAsync("C0003");

        // はじめの文(得意先の数)を読んだあと、2番めの文(残りのある請求書)を打つ前に、ほかの人が入金を登録する
        var interrupted = false;
        _app.Sql.BeforeStatement(2, async () =>
        {
            await RegisterAsync(invoice.Id, 1_000m);
            interrupted = true;
        });
        var (target, statements) = await _app.Sql.RecordAsync(() => _app.Payments.FindTargetAsync(customerId));

        Assert.True(interrupted, "2番めの文の直前に、割り込めていません(得意先の数と請求書を、2つの文で読んでいない)。");
        Assert.NotNull(target);
        Assert.Equal(0, target.LastSequence);
        Assert.Equal([(2_319m, 0m)], target.OpenInvoices.Select(open => (open.TotalAmount, open.AppliedAmount)));
        Assert.Equal(2, statements.Count);
        AssertWatchedRepeatableRead(statements);

        // 古い画面のまま登録すると「ぶつかった」。読み直すと、割り込ませた入金が見える
        var stale = await _app.Payments.RegisterAsync(
            new CustomerPaymentRequest(
                customerId, target.LastSequence, new DateOnly(2026, 1, 5), 2_319m, 0m, null, 0m,
                [new PaymentApplicationInput(invoice.Id, 2_319m)]),
            TestApp.OfficeClerk);
        Assert.Equal(ApplicationErrors.Conflict, stale.Error);
        var reread = await _app.Payments.FindTargetAsync(customerId);
        Assert.Equal(1, reread!.LastSequence);
        Assert.Equal([(2_319m, 1_000m)], reread.OpenInvoices.Select(open => (open.TotalAmount, open.AppliedAmount)));
    }

    [Fact(DisplayName = "請求書の消込を読み出している途中(請求書を読んだあと)に、ほかの人がその請求書に入金を消し込んでも、残りは、はじめの文の時点にそろう")]
    public async Task Invoice_payments_read_sees_one_point_in_time()
    {
        var invoice = await ShipAndInvoiceAsync();

        var interrupted = false;
        _app.Sql.BeforeStatement(2, async () =>
        {
            await RegisterAsync(invoice.Id, 1_000m);
            interrupted = true;
        });
        var (payments, statements) = await _app.Sql.RecordAsync(() => _app.Payments.FindInvoicePaymentsAsync(invoice.Id));

        Assert.True(interrupted, "2番めの文の直前に、割り込めていません(請求書と入金を、2つの文で読んでいない)。");
        Assert.NotNull(payments);
        Assert.Empty(payments.Payments);
        Assert.Equal((2_319m, 2_319m), (payments.TotalAmount, payments.OpenAmount));
        Assert.Equal(2, statements.Count);
        AssertWatchedRepeatableRead(statements);

        var reread = await _app.Payments.FindInvoicePaymentsAsync(invoice.Id);
        Assert.Equal((1_000m, 1_319m), (reread!.AppliedAmount, reread.OpenAmount));
    }

    [Fact(DisplayName = "入金の詳しくは、入金(消込の行つき)と、消込の行の請求書の、2つの文で読む(見張りの対象のまま、REPEATABLE READ のトランザクションの中で)")]
    public async Task Detail_is_read_in_a_watched_repeatable_read()
    {
        var first = await ShipAndInvoiceAsync();
        var second = await ShipAndInvoiceAsync();
        var registered = await _app.Payments.RegisterAsync(
            new CustomerPaymentRequest(
                await _app.CustomerIdAsync("C0003"), 0, new DateOnly(2026, 1, 5), 4_638m, 0m, null, 0m,
                [new PaymentApplicationInput(second.Id, 2_319m), new PaymentApplicationInput(first.Id, 2_319m)]),
            TestApp.OfficeClerk);
        Assert.True(registered.IsSuccess, registered.Error?.Message);

        var (detail, statements) = await _app.Sql.RecordAsync(() => _app.Payments.FindAsync(registered.Value.Id));

        Assert.NotNull(detail);
        Assert.Equal(
            [("IV-2601-0001", InvoiceStatus.Issued, 2_319m), ("IV-2601-0002", InvoiceStatus.Issued, 2_319m)],
            detail.Applications.Select(line => (line.InvoiceNumber, line.InvoiceStatus, line.Amount)));
        Assert.Equal(2, statements.Count);
        AssertWatchedRepeatableRead(statements);
    }

    [Fact(DisplayName = "無い得意先・無い入金・無い請求書を読み出すと、何も返らない(このときも、見張りの対象のまま、REPEATABLE READ のトランザクションの中で読む)")]
    public async Task Reads_of_missing_things_are_watched()
    {
        var (target, targetStatements) = await _app.Sql.RecordAsync(() => _app.Payments.FindTargetAsync(Guid.CreateVersion7()));
        var (detail, detailStatements) = await _app.Sql.RecordAsync(() => _app.Payments.FindAsync(Guid.CreateVersion7()));
        var (payments, paymentStatements) = await _app.Sql.RecordAsync(
            () => _app.Payments.FindInvoicePaymentsAsync(Guid.CreateVersion7()));

        Assert.Null(target);
        Assert.Null(detail);
        Assert.Null(payments);
        Assert.All([targetStatements, detailStatements, paymentStatements], statements =>
        {
            Assert.NotEmpty(statements);
            AssertWatchedRepeatableRead(statements);
        });
    }

    /// <summary>
    /// どの文も、見張りの対象の DbContext(トランザクションの外で文が走ったら、その場で止まる)で、
    /// REPEATABLE READ のトランザクションの中で走っている。
    /// </summary>
    private static void AssertWatchedRepeatableRead(IReadOnlyList<RecordedStatement> statements)
    {
        Assert.All(statements, statement => Assert.True(statement.Watched, "見張りの対象ではない DbContext で、文が走りました。"));
        Assert.All(statements, statement => Assert.Equal(IsolationLevel.RepeatableRead, statement.IsolationLevel));
    }

    /// <summary>得意先C(都度請求)に、緑茶 500ml を24本出荷して、その売上の請求書(2,319円)を出す。</summary>
    private async Task<InvoiceIssued> ShipAndInvoiceAsync()
    {
        var saleId = await _app.ShipNewAsync("C0003", ("P0001", 24));
        var issued = await _app.Invoices.IssuePerSaleAsync(new PerSaleInvoiceRequest(saleId), TestApp.OfficeClerk);
        Assert.True(issued.IsSuccess, issued.Error?.Message);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        return issued.Value;
    }

    /// <summary>ほかの人が、入金の登録の画面を開いて、得意先Cの請求書に入金を消し込む(別の作業のまとまりで、保存まで終える)。</summary>
    private async Task RegisterAsync(Guid invoiceId, decimal amount)
    {
        var target = await _app.Payments.FindTargetAsync(await _app.CustomerIdAsync("C0003"));
        var registered = await _app.Payments.RegisterAsync(
            new CustomerPaymentRequest(
                target!.CustomerId, target.LastSequence, new DateOnly(2026, 1, 5), amount, 0m, null, 0m,
                [new PaymentApplicationInput(invoiceId, amount)]),
            TestApp.OfficeClerk);
        Assert.True(registered.IsSuccess, registered.Error?.Message);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
    }
}
