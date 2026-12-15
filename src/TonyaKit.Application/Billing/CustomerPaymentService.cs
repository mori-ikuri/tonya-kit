using TonyaKit.Application.Audit;
using TonyaKit.Application.Sales;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Billing;

namespace TonyaKit.Application.Billing;

/// <summary>
/// 入金と消込のユースケース(docs/03-business.md の「入金と消込」。S13)。
/// 入金を登録して、得意先の発行済みの請求書に消し込む。差額は、手数料・値引き・繰り越しのどれかとして記録する。
/// 入金は足すだけで、書き換えも取り消しもしない。登録は、監査の記録といっしょに行う。
/// </summary>
public sealed class CustomerPaymentService(
    IUnitOfWorkFactory unitOfWorkFactory,
    ICustomerPaymentQueries queries,
    IDocumentNumberSequence numbers,
    TimeProvider clock)
{
    /// <summary>得意先ごとの売掛(得意先のコードの順)。</summary>
    public Task<IReadOnlyList<CustomerReceivable>> ListReceivablesAsync(CancellationToken cancellationToken = default) =>
        queries.ListReceivablesAsync(cancellationToken);

    /// <summary>
    /// 入金を登録する画面に出すもの(得意先・最後の入金の連番・繰り越しの残り・残りのある請求書・残りがマイナスの請求書)。
    /// 得意先が無ければ null。
    /// </summary>
    public Task<PaymentTarget?> FindTargetAsync(Guid customerId, CancellationToken cancellationToken = default) =>
        queries.FindTargetAsync(customerId, cancellationToken);

    /// <summary>入金の一覧(新しい順)。</summary>
    public Task<IReadOnlyList<CustomerPaymentSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        queries.ListAsync(cancellationToken);

    /// <summary>入金の詳しく。無ければ null。</summary>
    public Task<CustomerPaymentDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        queries.FindAsync(id, cancellationToken);

    /// <summary>請求書の消込と残り。請求書が無ければ null。</summary>
    public Task<InvoicePayments?> FindInvoicePaymentsAsync(Guid invoiceId, CancellationToken cancellationToken = default) =>
        queries.FindInvoicePaymentsAsync(invoiceId, cancellationToken);

    /// <summary>
    /// その中身で、いま、入金を登録できるかを確かめる(入金の登録の画面が、確かめの1枚を出す前に呼ぶ)。
    /// 登録(<see cref="RegisterAsync"/>)と同じ確かめを、同じ順でする(得意先・最後の入金の連番・入金の決まり)。何も変えず、伝票の番号も採らない。
    /// 通っても、登録できるとは限らない(このあとに、ほかの人が同じ得意先の入金を登録したり、請求書を取り消したりしたら、登録のときに断られる)。
    /// </summary>
    public async Task<Result> CheckAsync(CustomerPaymentRequest request, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(request.Applications);

        // 読むだけで、保存せずに閉じる(作業のまとまりは、保存しなければ、何も変えない)
        await using var unitOfWork = unitOfWorkFactory.Begin();
        var registrable = await CheckRegistrableAsync(unitOfWork, request, actor, cancellationToken);
        return registrable.IsSuccess ? Result.Success() : registrable.Error;
    }

    /// <summary>
    /// 入金を登録する(番号 CP。年月は、登録した日の年月)。消込の行の請求書は、その得意先の発行済みの請求書だけ。
    /// 画面を開いたあとに、ほかの人が同じ得意先の入金を登録していたら(最後の連番が違う)、何も登録せずに「ぶつかった」を返す。
    /// 同じ時に2人が登録したときは、あとの保存が「ぶつかった」になる(同じ連番になり、DBの一意の索引が断る)。
    /// 同じ得意先の請求書の取り消し・出し直しと、同じ時に重なったときも、あとから保存したほうが「ぶつかった」になる
    /// (どちらも、得意先の売掛の版を進める。取り消した請求書に、消込を残さない)。
    /// </summary>
    public async Task<Result<CustomerPaymentRegistered>> RegisterAsync(
        CustomerPaymentRequest request, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(request.Applications);

        await using var unitOfWork = unitOfWorkFactory.Begin();

        // 伝票の番号を採る前に、登録できるかを確かめる(通らない入金で、番号を進めない)
        var registrable = await CheckRegistrableAsync(unitOfWork, request, actor, cancellationToken);
        if (registrable.IsFailure)
        {
            return registrable.Error;
        }

        var (input, state) = registrable.Value;
        var now = input.RecordedAt;
        var serial = await numbers.NextAsync(DocumentKind.CustomerPayment, cancellationToken);
        var number = DocumentNumber.Format(DocumentNumber.CustomerPaymentPrefix, JapanCalendar.DateOf(now), serial);
        var registered = CustomerPayment.Register(Guid.CreateVersion7(now), number, input, state);
        if (registered.IsFailure)
        {
            return registered.Error;
        }

        var payment = registered.Value;
        unitOfWork.CustomerPayments.Add(payment);

        // 売掛の版を進める:同じ得意先の請求書の取り消し・出し直しが、同じ時に走っていたら、あとから保存したほうが「ぶつかった」になる
        // (「発行済み」と読んだ請求書が、保存までのあいだに取り消されていても、その請求書に消込を残さない)
        await unitOfWork.CustomerPayments.AdvanceReceivableVersionAsync(input.CustomerId, cancellationToken);
        unitOfWork.AuditLogs.Record(
            actor,
            now,
            new AuditTarget(AuditTargetType.CustomerPayment, payment.Id, payment.Number),
            AuditAction.Create,
            null,
            CustomerPaymentSnapshot.Of(payment));
        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new CustomerPaymentRegistered(payment.Id, payment.Number);
    }

    /// <summary>
    /// 登録できるかの確かめ(登録の前半)。得意先を読む → 売掛のいまを読む → 最後の入金の連番を比べる → 入金の決まりを確かめる。
    /// 読むだけで、何も変えず、伝票の番号も採らない。通ったら、登録に使うもの(入金の中身と、売掛のいま)を返す。
    /// <see cref="CheckAsync"/> と <see cref="RegisterAsync"/> の両方が、これを呼ぶ(画面が確かめの1枚を出す前の確かめと、登録のときの確かめが、ずれないように)。
    /// </summary>
    private async Task<Result<(CustomerPaymentInput Input, ReceivableState State)>> CheckRegistrableAsync(
        IUnitOfWork unitOfWork, CustomerPaymentRequest request, Actor actor, CancellationToken cancellationToken)
    {
        var customer = await unitOfWork.Invoices.FindCustomerAsync(request.CustomerId, cancellationToken);
        if (customer is null)
        {
            return ApplicationErrors.CustomerNotFound;
        }

        var invoiceIds = request.Applications.Select(application => application.InvoiceId).Distinct().ToList();
        var state = await unitOfWork.CustomerPayments.LoadReceivableStateAsync(customer.Id, invoiceIds, cancellationToken);

        // 画面で見ていた売掛(請求書の残り・繰り越しの残り)が、いまと違うかもしれないので、決まりを確かめる前に比べる
        if (state.LastSequence != request.ExpectedLastSequence)
        {
            return ApplicationErrors.Conflict;
        }

        var input = new CustomerPaymentInput(
            customer.Id,
            request.ReceivedOn,
            request.ReceivedAmount,
            request.CarryForwardUsed,
            request.DifferenceKind,
            request.DifferenceAmount,
            request.Applications,
            clock.GetUtcNow(),
            actor.UserId,
            actor.Name);

        var valid = CustomerPayment.Validate(input, state);
        if (valid.IsFailure)
        {
            return valid.Error;
        }

        return (input, state);
    }
}
