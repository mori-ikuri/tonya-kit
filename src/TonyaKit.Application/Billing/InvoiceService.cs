using TonyaKit.Application.Audit;
using TonyaKit.Application.Documents;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Billing;
using TonyaKit.Domain.Documents;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Billing;

/// <summary>
/// 請求のユースケース。締めの請求書と都度請求の請求書を出す・取り消す・取り消して出し直す。
/// 請求書の番号は、発行と同じ作業のまとまりで、番号の行を進めて採る(欠番を作らない。docs/05 §7)。
/// 発行と取り消しは、監査の記録といっしょに行う。
/// 発行した請求書の写し(描き出したファイル)は、発行と同じ作業のまとまりで、書類の保存(種類は請求書)に入れる。
/// 入金を消し込んだ請求書は、取り消しも出し直しもできない(<see cref="BillingErrors.InvoiceHasPayments"/>)。
/// 取り消しと出し直しは、得意先の売掛の版を進める(同じ得意先の入金の登録と重なったら、あとから保存したほうが「ぶつかった」になる。
/// 版は得意先ごとなので、同じ得意先なら、別の請求書の取り消し・出し直しどうしが重なったときも、あとから保存したほうが「ぶつかった」になる)。
/// 発行(締め・都度)は進めない:新しい請求書を足すだけで、いまある請求書の状態も残りも変えない。入金の登録の判断
/// (最後の連番・繰り越しの残り・消し込む請求書の残り)は、発行が足す請求書に左右されず、発行は、入金の表を読まない。
/// 入金の登録の決まりが、得意先の請求の合計(発行で変わる数)を使うようになったら、発行でも版を進める。
/// </summary>
public sealed class InvoiceService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IInvoiceQueries queries,
    IInvoiceRenderer renderer,
    IFileStore fileStore,
    TimeProvider clock)
{
    /// <summary>締め請求の得意先ごとの、締めの見込み(今日までに来た、いちばん新しい締めの日)。</summary>
    public Task<IReadOnlyList<ClosingTarget>> ListClosingTargetsAsync(CancellationToken cancellationToken = default) =>
        queries.ListClosingTargetsAsync(JapanCalendar.DateOf(clock.GetUtcNow()), cancellationToken);

    /// <summary>都度請求の得意先の、まだ請求していない売上。</summary>
    public Task<IReadOnlyList<UninvoicedSale>> ListPerSaleTargetsAsync(CancellationToken cancellationToken = default) =>
        queries.ListPerSaleTargetsAsync(cancellationToken);

    /// <summary>請求書の一覧(新しい順)。</summary>
    public Task<IReadOnlyList<InvoiceSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        queries.ListAsync(cancellationToken);

    /// <summary>請求書の中身(行・税率ごとの合計・出し直しの履歴)。無ければ null。</summary>
    public Task<InvoiceDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        queries.FindAsync(id, cancellationToken);

    /// <summary>
    /// 請求書を取り消して出し直したら、出し直した請求書に入る売上(出し直しの確かめの欄に並べ、出し直すときに、そのまま渡す)。
    /// </summary>
    public Task<IReadOnlyList<UninvoicedSale>> ListReissueSalesAsync(Guid invoiceId, CancellationToken cancellationToken = default) =>
        queries.ListReissueSalesAsync(invoiceId, cancellationToken);

    /// <summary>
    /// 締めの請求書を出す。締めの日までの、まだ請求していない売上(前の期間の残りも含む)を、まとめて1枚にする。
    /// 画面で見ていた売上と、いまの売上が違えば、何も出さずに「ぶつかった」を返す。
    /// </summary>
    public async Task<Result<InvoiceIssued>> IssueClosingAsync(
        ClosingInvoiceRequest request, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        await using var unitOfWork = unitOfWorkFactory.Begin();
        var customer = await unitOfWork.Invoices.FindCustomerAsync(request.CustomerId, cancellationToken);
        if (customer is null)
        {
            return ApplicationErrors.CustomerNotFound;
        }

        var period = ClosingPeriodOf(customer, request.ClosingDate);
        if (period.IsFailure)
        {
            return period.Error;
        }

        if (await unitOfWork.Invoices.HasIssuedClosingInvoiceAsync(customer.Id, request.ClosingDate, cancellationToken))
        {
            return BillingErrors.ClosingAlreadyIssued;
        }

        var sales = await unitOfWork.Invoices.ListUninvoicedSalesAsync(customer.Id, request.ClosingDate, null, cancellationToken);
        if (!sales.Select(sale => sale.Id).ToHashSet().SetEquals(request.ExpectedSaleIds))
        {
            return ApplicationErrors.Conflict;
        }

        var now = clock.GetUtcNow();
        var issued = await IssueAsync(unitOfWork, actor, customer, period.Value, sales, null, now, cancellationToken);
        if (issued.IsFailure)
        {
            return issued.Error;
        }

        RecordIssue(unitOfWork, actor, now, issued.Value);
        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new InvoiceIssued(issued.Value.Id, issued.Value.Number);
    }

    /// <summary>都度請求の請求書を出す(売上1件につき1枚。返品・赤・黒の売上も、それぞれ1枚)。</summary>
    public async Task<Result<InvoiceIssued>> IssuePerSaleAsync(
        PerSaleInvoiceRequest request, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        await using var unitOfWork = unitOfWorkFactory.Begin();
        var sale = await unitOfWork.Sales.FindAsync(request.SaleId, cancellationToken);
        if (sale is null)
        {
            return ApplicationErrors.SaleNotFound;
        }

        var customer = await unitOfWork.Invoices.FindCustomerAsync(sale.CustomerId, cancellationToken);
        if (customer is null)
        {
            return ApplicationErrors.CustomerNotFound;
        }

        if (customer.BillingMethod != BillingMethod.PerSale)
        {
            return BillingErrors.NotPerSaleCustomer;
        }

        if (await unitOfWork.Invoices.IsInvoicedAsync(sale.Id, cancellationToken))
        {
            return BillingErrors.SaleAlreadyInvoiced;
        }

        var now = clock.GetUtcNow();
        var issued = await IssueAsync(unitOfWork, actor, customer, null, [sale], null, now, cancellationToken);
        if (issued.IsFailure)
        {
            return issued.Error;
        }

        RecordIssue(unitOfWork, actor, now, issued.Value);
        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new InvoiceIssued(issued.Value.Id, issued.Value.Number);
    }

    /// <summary>
    /// 請求書を取り消す。中身と番号は残る。入れていた売上は、まだ請求していない売上に戻る(次に出す請求書に入る)。
    /// 画面で読み出したあとに、ほかの人が取り消していたら、何も変えずに「ぶつかった」を返す。
    /// 入金を消し込んだ請求書は、取り消せない。同じ得意先の入金の登録と、同じ時に重なったら、あとから保存したほうが「ぶつかった」になる。
    /// </summary>
    public async Task<Result<InvoiceCancelled>> CancelAsync(
        InvoiceCancelRequest request, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        await using var unitOfWork = unitOfWorkFactory.Begin();
        var opened = await OpenAsync(unitOfWork, request.InvoiceId, request.Version, cancellationToken);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        var invoice = opened.Value;
        var withoutPayments = await EnsureNoPaymentsAsync(unitOfWork, invoice, cancellationToken);
        if (withoutPayments.IsFailure)
        {
            return withoutPayments.Error;
        }

        var now = clock.GetUtcNow();
        var cancelled = await CancelInvoiceAsync(unitOfWork, actor, now, invoice, cancellationToken);
        if (cancelled.IsFailure)
        {
            return cancelled.Error;
        }

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new InvoiceCancelled(invoice.Id, invoice.Number);
    }

    /// <summary>
    /// 請求書を取り消して、出し直す(1つの作業のまとまりで。どちらも残る)。
    /// 出し直した請求書は、前の請求書を指し、締め請求なら同じ締めの日までの、都度請求なら同じ売上の、いまの中身で出す。
    /// 画面で読み出したあとに、ほかの人が取り消していたら、何も変えずに「ぶつかった」を返す。
    /// 確かめの欄で見ていた売上と、いまの売上が違っても(確かめを開いたあとに、その期間の売上が立った)、「ぶつかった」を返す。
    /// 入金を消し込んだ請求書は、出し直せない(取り消せないため)。同じ得意先の入金の登録と、同じ時に重なったら、
    /// あとから保存したほうが「ぶつかった」になる(出し直しが「ぶつかった」ときは、請求書の番号も進まない)。
    /// </summary>
    public async Task<Result<InvoiceReissued>> ReissueAsync(
        InvoiceReissueRequest request, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);

        await using var unitOfWork = unitOfWorkFactory.Begin();
        var opened = await OpenAsync(unitOfWork, request.InvoiceId, request.Version, cancellationToken);
        if (opened.IsFailure)
        {
            return opened.Error;
        }

        var previous = opened.Value;
        if (previous.Status == InvoiceStatus.Cancelled)
        {
            return BillingErrors.AlreadyCancelled;
        }

        var withoutPayments = await EnsureNoPaymentsAsync(unitOfWork, previous, cancellationToken);
        if (withoutPayments.IsFailure)
        {
            return withoutPayments.Error;
        }

        var customer = await unitOfWork.Invoices.FindCustomerAsync(previous.CustomerId, cancellationToken)
            ?? throw new InvalidOperationException("請求書の得意先が見つかりません。");

        // 出し直しは、前の請求書と同じ形で出す(得意先の請求の形が、その後に変わっていたら出せない)
        ClosingPeriod? period = null;
        IReadOnlyList<Sale> sales;
        if (previous.BillingMethod == BillingMethod.Closing)
        {
            var closing = ClosingPeriodOf(customer, previous.ClosingDate!.Value);
            if (closing.IsFailure)
            {
                return closing.Error;
            }

            period = closing.Value;
            sales = await unitOfWork.Invoices.ListUninvoicedSalesAsync(
                customer.Id, closing.Value.ClosingDate, previous.Id, cancellationToken);
        }
        else
        {
            if (customer.BillingMethod != BillingMethod.PerSale)
            {
                return BillingErrors.NotPerSaleCustomer;
            }

            sales = await unitOfWork.Sales.ListAsync(previous.Sales.Select(sale => sale.SaleId).ToList(), cancellationToken);
        }

        // 最初の発行と同じく、画面で見ていた売上のまま出す(請求書の版は、売上が立っても進まないので、売上も比べる)
        if (!sales.Select(sale => sale.Id).ToHashSet().SetEquals(request.ExpectedSaleIds))
        {
            return ApplicationErrors.Conflict;
        }

        var now = clock.GetUtcNow();
        var cancelled = await CancelInvoiceAsync(unitOfWork, actor, now, previous, cancellationToken);
        if (cancelled.IsFailure)
        {
            return cancelled.Error;
        }

        var issued = await IssueAsync(
            unitOfWork, actor, customer, period, sales, new ReplacedInvoice(previous.Id, previous.Number), now, cancellationToken);
        if (issued.IsFailure)
        {
            return issued.Error;
        }

        RecordIssue(unitOfWork, actor, now, issued.Value);
        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new InvoiceReissued(
            new InvoiceCancelled(previous.Id, previous.Number),
            new InvoiceIssued(issued.Value.Id, issued.Value.Number));
    }

    /// <summary>得意先の締日と締めの日から、締めの期間を出す。締め請求でなければ失敗。</summary>
    private static Result<ClosingPeriod> ClosingPeriodOf(Customer customer, DateOnly closingDate)
    {
        if (customer.BillingMethod != BillingMethod.Closing || customer.ClosingDay is not { } closingDay)
        {
            return BillingErrors.NotClosingCustomer;
        }

        return ClosingPeriod.Of(closingDay, closingDate);
    }

    /// <summary>請求書を読み出し、画面で読み出したときの版と比べる。違えば「ぶつかった」。</summary>
    private static async Task<Result<Invoice>> OpenAsync(
        IUnitOfWork unitOfWork, Guid invoiceId, RowVersion version, CancellationToken cancellationToken)
    {
        var invoice = await unitOfWork.Invoices.FindAsync(invoiceId, cancellationToken);
        if (invoice is null)
        {
            return ApplicationErrors.InvoiceNotFound;
        }

        if (unitOfWork.Invoices.VersionOf(invoice) != version)
        {
            return ApplicationErrors.Conflict;
        }

        return invoice;
    }

    /// <summary>
    /// 入金を消し込んだ請求書は、取り消せない(取り消すと、入金が、取り消した請求書に当たったまま残る。仮決め)。
    /// 取り消した請求書は、ここでは見ない(取り消しの決まりが「もう取り消してある」を返す)。
    /// 同じ時に、入金の登録が、この請求書に消し込んでいたら、ここでは見えない(読み出しは、はじめに読んだ時点の中身)。
    /// その重なりは、取り消しも入金の登録も、得意先の売掛の版を進めることで防ぐ(<see cref="CancelInvoiceAsync"/>。
    /// あとから保存したほうが「ぶつかった」になり、取り消した請求書に、消込は残らない)。
    /// </summary>
    private static async Task<Result> EnsureNoPaymentsAsync(IUnitOfWork unitOfWork, Invoice invoice, CancellationToken cancellationToken)
    {
        if (invoice.Status == InvoiceStatus.Issued
            && await unitOfWork.CustomerPayments.HasApplicationsAsync(invoice.Id, cancellationToken))
        {
            return BillingErrors.InvoiceHasPayments;
        }

        return Result.Success();
    }

    /// <summary>
    /// 請求書を発行して、写しといっしょに、作業のまとまりに足す(保存は呼ぶ側)。
    /// 会社の設定・元の売上・商品・税率を読み、番号の行を進めて番号を採る。
    /// 出し直しなら、取り消した前の請求書(Id と番号)を渡す(番号は、出し直した請求書に写して、写しに載る)。
    /// 発行が通らなければ、保存しないので、番号も進まない(写しのファイルだけが置かれることはある。どの版からも指されない)。
    /// </summary>
    private async Task<Result<Invoice>> IssueAsync(
        IUnitOfWork unitOfWork,
        Actor actor,
        Customer customer,
        ClosingPeriod? period,
        IReadOnlyList<Sale> sales,
        ReplacedInvoice? replaces,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // 会社の設定が無ければ、登録番号も無いので、請求書は出せない
        var settings = await unitOfWork.CompanySettings.FindAsync(cancellationToken);
        if (settings is null)
        {
            return BillingErrors.RegistrationNumberRequired;
        }

        var originalIds = sales
            .Where(sale => sale.OriginalSaleId is not null)
            .Select(sale => sale.OriginalSaleId!.Value)
            .Distinct()
            .ToList();
        var originals = originalIds.Count == 0
            ? new Dictionary<Guid, Sale>()
            : (await unitOfWork.Sales.ListAsync(originalIds, cancellationToken)).ToDictionary(sale => sale.Id);
        var productIds = sales.SelectMany(sale => sale.Lines).Select(line => line.ProductId).Distinct().ToList();
        var products = await unitOfWork.Invoices.GetProductsAsync(productIds, cancellationToken);
        var taxRates = await unitOfWork.Invoices.LoadTaxRatesAsync(cancellationToken);
        var counter = await unitOfWork.Invoices.GetNumberCounterAsync(cancellationToken);

        // 回収の期日は、締め請求は締めの日から、都度請求は請求の日から数える
        var today = JapanCalendar.DateOf(now);
        var dueDate = customer.CollectionDue.DueDateFrom(period?.ClosingDate ?? today);
        var number = DocumentNumber.Format(DocumentNumber.InvoicePrefix, today, counter.Next());
        var issued = Invoice.Issue(
            Guid.CreateVersion7(now),
            number,
            new InvoiceInput(
                new InvoiceIssuer(settings.CompanyName, settings.Address, settings.Phone, settings.RegistrationNumber),
                new InvoiceRecipient(customer.Id, customer.Name, customer.BillingAddress, customer.BillingMethod),
                today,
                period,
                dueDate,
                settings.RoundingMode,
                now,
                replaces),
            new InvoiceSource(sales, originals, products, taxRates));
        if (issued.IsFailure)
        {
            return issued.Error;
        }

        // 写し:発行した中身を描き出し、書類の保存に入れる(取引の年月日は請求の日、金額は請求の金額、取引先は宛名)
        var invoice = issued.Value;
        var copy = renderer.Render(invoice);
        var stored = await StoredDocumentWriter.AddAsync(
            unitOfWork,
            fileStore,
            new StoredDocumentUpload(
                StoredDocumentType.Invoice,
                invoice.IssueDate,
                invoice.TotalAmount,
                invoice.CustomerName,
                copy.FileName,
                copy.ContentType,
                copy.Content),
            actor,
            now,
            cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        invoice.AttachCopy(stored.Value.Id);
        unitOfWork.Invoices.Add(invoice);
        return invoice;
    }

    /// <summary>
    /// 請求書を取り消し、監査の記録を足し、得意先の売掛の版を進める(保存は呼ぶ側)。取り消しも出し直しも、ここを通る
    /// (出し直しは、取り消しと発行を1つの作業のまとまりで行うので、版を進めるのは、ここでの1回だけ)。
    /// 版を進めるので、同じ得意先の入金の登録が、同じ時に走っていたら、あとから保存したほうが「ぶつかった」になる
    /// (「消込は無い」と読んだあとに消し込まれた請求書を、取り消さない)。
    /// </summary>
    private static async Task<Result> CancelInvoiceAsync(
        IUnitOfWork unitOfWork, Actor actor, DateTimeOffset now, Invoice invoice, CancellationToken cancellationToken)
    {
        var before = InvoiceSnapshot.Of(invoice);
        var cancelled = invoice.Cancel(now);
        if (cancelled.IsFailure)
        {
            return cancelled.Error;
        }

        unitOfWork.AuditLogs.Record(actor, now, TargetOf(invoice), AuditAction.Cancel, before, InvoiceSnapshot.Of(invoice));
        await unitOfWork.CustomerPayments.AdvanceReceivableVersionAsync(invoice.CustomerId, cancellationToken);
        return Result.Success();
    }

    private static void RecordIssue(IUnitOfWork unitOfWork, Actor actor, DateTimeOffset now, Invoice invoice) =>
        unitOfWork.AuditLogs.Record(actor, now, TargetOf(invoice), AuditAction.Issue, null, InvoiceSnapshot.Of(invoice));

    private static AuditTarget TargetOf(Invoice invoice) => new(AuditTargetType.Invoice, invoice.Id, invoice.Number);
}
