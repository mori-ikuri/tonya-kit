using TonyaKit.Application.Audit;
using TonyaKit.Application.Documents;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.Sales;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Documents;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.OrderIntake;

namespace TonyaKit.Application.OrderIntake;

/// <summary>
/// 注文書の取り込みのユースケース(docs/03-business.md の6「注文書をAIで読む」。事務のアプリが使う)。
/// 取り込む:ファイルを確かめ、読み取り役に読ませ、下書きを作って残す(ファイルの本体は、ファイルの置き場所に置く)。
/// 確定する:人が原本を見ながら確かめた中身で、受注を作って確定し、原本を保存した書類にし、直した所を残し、呼び名の表を覚える。
/// 確定は人だけがする(読み取り役は確定しない)。取り込みと確定は、事務のアプリに入れる役ならだれでもできる(書類の保存と同じ)。
/// </summary>
public sealed class OrderIntakeService(
    IUnitOfWorkFactory unitOfWorkFactory,
    IOrderIntakeQueries queries,
    IOrderDocumentReader reader,
    IFileStore fileStore,
    IMasterDataQueries masterData,
    IDocumentNumberSequence numbers,
    TimeProvider clock)
{
    private readonly SalesOrderWriter _orders = new(masterData, numbers);

    /// <summary>取り込みの一覧(新しい順)。</summary>
    public Task<IReadOnlyList<OrderIntakeSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        queries.ListAsync(cancellationToken);

    /// <summary>取り込み1件の中身(下書き・版つき)。無ければ null。</summary>
    public Task<OrderIntakeDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        queries.FindAsync(id, cancellationToken);

    /// <summary>
    /// 注文書を取り込む:ファイルを確かめ(ファイル名・空でない・20MBまで・中身の頭のバイトで PDF か PNG か JPEG)、
    /// 読み取り役に読ませ、下書き(読み取りの結果に、マスタと呼び名の表を当てたもの)を作って、取り込みとして残す。
    /// ファイルの本体は、ファイルの置き場所に、中身の SHA-256 で置く。監査の記録(取り込み・作成)も残す。
    /// ファイルが決まりに反していれば、読み取り役に渡さずに、失敗を返す。
    /// </summary>
    public async Task<Result<OrderIntakeSaved>> ReadAsync(
        OrderDocumentUpload upload, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(upload);
        ArgumentNullException.ThrowIfNull(actor);

        var fileChecked = OrderDocumentIntake.ValidateFile(upload.FileName, upload.Content.Length);
        if (fileChecked.IsFailure)
        {
            return fileChecked.Error;
        }

        // 種類は、中身の頭のバイトで決める(ファイル名や、送ってきた側の言う種類は信じない。書類の差し替えと同じ決まり)。
        // 原本は、確定のあとに保存した書類として開くので、HTML などを入れさせない
        var contentType = DocumentContentType.Detect(upload.Content.Span);
        if (contentType is null)
        {
            return DocumentErrors.UnsupportedContentType;
        }

        var fileName = upload.FileName.Trim();
        var sha256 = StoredDocumentWriter.Sha256Of(upload.Content.Span);
        var reading = await reader.ReadAsync(
            new OrderDocumentFile(fileName, contentType, upload.Content.ToArray(), sha256), cancellationToken);

        var now = clock.GetUtcNow();
        await using var unitOfWork = unitOfWorkFactory.Begin();
        var customer = IntakeDraft.FindCustomer(reading.Customer, await unitOfWork.OrderIntakes.ListCustomersAsync(cancellationToken));
        var draft = await BuildDraftAsync(unitOfWork, reading, customer, JapanCalendar.DateOf(now), cancellationToken);

        var created = OrderDocumentIntake.Read(
            Guid.CreateVersion7(now),
            new OrderDocumentIntakeInput(
                fileName, contentType, sha256, upload.Content.Length, reader.Name, reading, draft, actor.UserId, actor.Name, now));
        if (created.IsFailure)
        {
            return created.Error;
        }

        var intake = created.Value;

        // ファイルを先に置いてから、DBに書く(保存した書類と同じ順。DBの保存に失敗しても、置いたファイルは、どこからも指されないだけ)
        await fileStore.SaveAsync(sha256, upload.Content, cancellationToken);
        unitOfWork.OrderIntakes.Add(intake);
        unitOfWork.AuditLogs.Record(actor, now, TargetOf(intake), AuditAction.Create, null, OrderIntakeSnapshot.Of(intake));

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new OrderIntakeSaved(intake.Id, unitOfWork.OrderIntakes.VersionOf(intake));
    }

    /// <summary>
    /// その得意先で確定するときの、下書きの明細:行の番号・書き方・数量・単位は、見せた下書きと同じ。
    /// 商品の候補と出どころは、その得意先で出したもの(下書きの得意先なら、見せた下書きのまま。ほかの得意先なら、
    /// 読み取りの結果に、その得意先の呼び名の表を当て直したもの。表に無い書き方は、読み取り役の候補)。
    /// 画面が、得意先を選び直したときに、まだ直していない行の候補を出し直すのに使う。
    /// 確定(<see cref="ConfirmAsync"/>)が、呼び名の表に覚えるかどうかを比べる相手と、同じ決まりで出す。
    /// 読むだけで、何も変えない。取り込みか得意先が無ければ null。
    /// </summary>
    public async Task<IReadOnlyList<IntakeDraftLine>?> ListCandidateLinesAsync(
        Guid intakeId, Guid customerId, CancellationToken cancellationToken = default)
    {
        // いくつもの文に分けて読むので、作業のまとまり(REPEATABLE READ)で読む。保存しないので、閉じるときに取り消される
        await using var unitOfWork = unitOfWorkFactory.Begin();
        var intake = await unitOfWork.OrderIntakes.FindAsync(intakeId, cancellationToken);
        if (intake is null)
        {
            return null;
        }

        var customer = await unitOfWork.OrderIntakes.FindCustomerAsync(customerId, cancellationToken);
        return customer is null ? null : await CandidateLinesForAsync(unitOfWork, intake, customer, cancellationToken);
    }

    /// <summary>
    /// 確定する:人が原本を見ながら確かめた中身で、1つの作業のまとまりで、次の全部を行う(全部通るか、何も変わらないか)。
    /// (1) 受注を作って確定する(受注の画面の「確定する」と同じ中身。単価は、得意先ごとの単価か、商品の標準の単価)。
    /// (2) 原本を、保存した書類(種類:注文書。取引の年月日:注文書の日付。金額:受注の明細の金額の合計(税抜)。取引先:得意先の名前)にする。
    /// (3) 直した所(取り込んだときに見せた下書きと、確定した中身の差)を残す。
    /// (4) 呼び名の表を覚える:下書きの行から来た明細で、商品が、確定した得意先で出した候補
    ///     (<see cref="CandidateLinesForAsync"/>。下書きの得意先のままなら、見せた下書きの候補)と違う(候補が空だったものを含む)とき、
    ///     (確定した得意先, そろえた書き方) → 確定した商品。あれば変える。
    /// (5) 取り込みを確定にする(作った受注・書類・直した所を入れる)。
    /// 監査の記録:受注の確定・書類の保存・呼び名の作成と変更・取り込みの確定(中身に直した所)。
    /// 画面を開いたときの版(confirmation.Version)から、取り込みが変わっていたら(ほかの人が確定していたら)、何も変えずに「ぶつかった」を返す。
    /// 画面が見せていた候補(明細の CandidateProductId)が、確定する得意先でいま出した候補と違うときも
    /// (画面が候補を出したあとに、ほかの人が、その得意先の呼び名の表を変えていたら)、番号を採る前に、何も変えずに「ぶつかった」を返す。
    /// </summary>
    public async Task<Result<OrderIntakeConfirmed>> ConfirmAsync(
        OrderIntakeConfirmation confirmation, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        ArgumentNullException.ThrowIfNull(confirmation.Lines);
        ArgumentNullException.ThrowIfNull(actor);

        await using var unitOfWork = unitOfWorkFactory.Begin();
        var intake = await unitOfWork.OrderIntakes.FindAsync(confirmation.IntakeId, cancellationToken);
        if (intake is null)
        {
            return ApplicationErrors.OrderIntakeNotFound;
        }

        // 画面を開いてから、ほかの人が確定していないかを、何かを変える前・番号を採る前・入力を確かめる前に確かめる。
        // いま読んでから保存するまでの間の確定は、保存のときに、同じ版で見つける(IUnitOfWork.SaveChangesAsync)
        if (unitOfWork.OrderIntakes.VersionOf(intake) != confirmation.Version)
        {
            return ApplicationErrors.Conflict;
        }

        if (intake.Status != OrderDocumentIntakeStatus.Read)
        {
            return IntakeErrors.AlreadyConfirmed;
        }

        // 番号を採る前に、入力を確かめる(入力のまちがいで、番号を無駄に進めないため)
        if (confirmation.DocumentDate == default)
        {
            return IntakeErrors.DocumentDateRequired;
        }

        var referenced = intake.Draft.CheckLineReferences(confirmation.Lines.Select(line => line.DraftLineNumber));
        if (referenced.IsFailure)
        {
            return referenced.Error;
        }

        // 確定する得意先で、いま候補を出し、画面が見せていた候補と同じかを、番号を採る前に確かめる。
        // 違えば、画面が候補を出したあとに、ほかの人が、その得意先の呼び名の表を変えている。そのまま進めると、
        // 見直していない行を、古い候補で覚え、ほかの人が覚えた対応を書き戻すので、何も変えずに「ぶつかった」を返す
        // (請求書の締めが、画面で見ていた売上と、いまの売上を比べるのと同じ考え)。
        // 下書きの得意先のままなら、比べる相手は、見せた下書き(保存してある)なので、かならず同じになる。
        // 得意先が無いときは、ここでは比べない(下で、受注の書き込み役が、番号を採る前に断る)
        var customer = await unitOfWork.OrderIntakes.FindCustomerAsync(confirmation.CustomerId, cancellationToken);
        var candidates = customer is null
            ? null
            : await CandidateLinesForAsync(unitOfWork, intake, customer, cancellationToken);
        if (candidates is not null && !ShownCandidatesMatch(confirmation.Lines, candidates))
        {
            return ApplicationErrors.Conflict;
        }

        // 原本を、取り込んだときのまま読めるかを確かめる(読めなければ、受注を作らない)
        var content = await fileStore.ReadAsync(intake.Sha256, cancellationToken);
        if (content is null)
        {
            return ApplicationErrors.StoredFileMissing;
        }

        if (StoredDocumentWriter.Sha256Of(content) != intake.Sha256)
        {
            return ApplicationErrors.StoredFileChanged;
        }

        var now = clock.GetUtcNow();

        // (1) 受注を作って確定する(引当と、出荷待ちの出荷と、受注の確定の監査の記録も、この作業のまとまりに入る)
        var written = await _orders.SaveAsync(
            unitOfWork,
            new SalesOrderDraft(
                null,
                null,
                confirmation.CustomerId,
                confirmation.ShipToId,
                confirmation.RequestedDeliveryDate,
                confirmation.Lines.Select(line => new SalesOrderDraftLine(line.ProductId, line.Quantity, line.Unit)).ToList()),
            actor,
            now,
            cancellationToken);
        if (written.IsFailure)
        {
            return written.Error;
        }

        // 得意先は、上で、この作業のまとまりの読み出しで読んである(受注の書き込み役は、別の読み出しで確かめる。
        // この作業のまとまりが読み始めたあとに足された得意先は、ここで断る)
        var order = written.Value;
        if (customer is null || candidates is null)
        {
            return ApplicationErrors.CustomerNotFound;
        }

        // (2) 原本を、保存した書類にする。金額は、受注の明細の金額(数量 × 単価を、会社の設定の端数処理で丸めたもの)の合計(税抜)
        var settings = await unitOfWork.CompanySettings.FindAsync(cancellationToken);
        var rounding = settings?.RoundingMode ?? RoundingMode.Floor;
        var amount = order.Lines.Sum(line => YenRounding.Round(line.Quantity * line.UnitPrice, rounding));
        var stored = await StoredDocumentWriter.AddAsync(
            unitOfWork,
            fileStore,
            new StoredDocumentUpload(
                StoredDocumentType.OrderDocument,
                confirmation.DocumentDate,
                amount,
                customer.Name,
                intake.FileName,
                intake.ContentType,
                content),
            actor,
            now,
            cancellationToken);
        if (stored.IsFailure)
        {
            return stored.Error;
        }

        // (3) 直した所:取り込んだときに見せた下書きと、確定した中身の差。
        // 得意先を選び直して、候補が出し直された行は、人が触っていなくても、下書きと違えば、商品の直した所に残る
        // (記録の意味は変えない。得意先の直した所が、その理由を示す)
        var products = (await unitOfWork.OrderIntakes.ListProductsAsync(
                [], confirmation.Lines.Select(line => line.ProductId).Distinct().ToList(), cancellationToken))
            .ToDictionary(product => product.Id);
        var confirmedLines = new List<IntakeConfirmedLine>(confirmation.Lines.Count);
        foreach (var line in confirmation.Lines)
        {
            if (!products.TryGetValue(line.ProductId, out var product))
            {
                return ApplicationErrors.ProductNotFound;
            }

            confirmedLines.Add(new IntakeConfirmedLine(line.DraftLineNumber, product, line.Quantity, line.Unit));
        }

        var confirmedOrder = new IntakeConfirmedOrder(
            customer, confirmation.DocumentDate, confirmation.RequestedDeliveryDate, confirmedLines);
        var amendments = IntakeAmendments.Between(intake.Draft, confirmedOrder);
        if (amendments.IsFailure)
        {
            return amendments.Error;
        }

        // (4) 呼び名の表を覚える。比べる相手は、上で出した、確定した得意先の候補(画面が見せていたものと同じ)
        await LearnAliasesAsync(unitOfWork, candidates, confirmedOrder, actor, now, cancellationToken);

        // (5) 取り込みを確定にする
        var before = OrderIntakeSnapshot.Of(intake);
        var confirmed = intake.Confirm(order.Id, stored.Value.Id, amendments.Value, actor.UserId, actor.Name, now);
        if (confirmed.IsFailure)
        {
            return confirmed.Error;
        }

        unitOfWork.AuditLogs.Record(
            actor, now, TargetOf(intake), AuditAction.Confirm, before, OrderIntakeSnapshot.Of(intake));

        // 受注・引当・出荷・書類・呼び名・取り込み・監査の記録を、1回で保存する(全部通るか、何も変わらないか)
        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new OrderIntakeConfirmed(intake.Id, order.Id, order.Number, stored.Value.Id, amendments.Value);
    }

    /// <summary>
    /// 取り込んだファイル(原本)を開く。置き場所から読んだ中身のハッシュ値を、取り込んだときの値と比べ、
    /// 合わなければ(ファイルが書き換えられていたら)、中身を返さずに失敗を返す(保存した書類を開くときと同じ)。
    /// </summary>
    public async Task<Result<StoredDocumentFile>> OpenFileAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var intake = await queries.FindAsync(id, cancellationToken);
        if (intake is null)
        {
            return ApplicationErrors.OrderIntakeNotFound;
        }

        var content = await fileStore.ReadAsync(intake.Sha256, cancellationToken);
        if (content is null)
        {
            return ApplicationErrors.StoredFileMissing;
        }

        if (StoredDocumentWriter.Sha256Of(content) != intake.Sha256)
        {
            return ApplicationErrors.StoredFileChanged;
        }

        return new StoredDocumentFile(intake.FileName, intake.ContentType, content);
    }

    /// <summary>
    /// 商品の候補を出す決まりは、ここ1か所:その得意先で確定するときの、下書きの明細を返す。
    /// 取り込んだときの下書きの得意先と同じ得意先なら、見せた下書きの明細のまま(DBは読まない。取り込んだあとに、その得意先の
    /// 呼び名の表が変わっていても、見せたものと比べる)。
    /// 違えば(下書きに得意先の候補が無かったときを含む)、保存してある読み取りの結果に、その得意先の呼び名の表を当て直す
    /// (<see cref="BuildDraftAsync"/>。表に無い書き方は、読み取り役の候補。下書きの得意先の呼び名は当てない)。
    /// 行の番号は、どちらも、読み取りの明細の順なので、見せた下書きと同じ。
    /// 画面が見せる候補(<see cref="ListCandidateLinesAsync"/>)と、確定が比べる相手(<see cref="ConfirmAsync"/>)の両方が、ここを通る
    /// (画面に見えていた候補と、覚えるかどうかを比べる相手を、同じにするため)。
    /// </summary>
    private static async Task<IReadOnlyList<IntakeDraftLine>> CandidateLinesForAsync(
        IUnitOfWork unitOfWork, OrderDocumentIntake intake, IntakeCustomer customer, CancellationToken cancellationToken)
    {
        if (intake.Draft.Customer?.Id == customer.Id)
        {
            return intake.Draft.Lines;
        }

        // 使うのは明細だけ(日付は使わない)なので、日付には、見せた下書きの日付を渡す
        var rebuilt = await BuildDraftAsync(unitOfWork, intake.Reading, customer, intake.Draft.DocumentDate, cancellationToken);
        return rebuilt.Lines;
    }

    /// <summary>
    /// 画面が見せていた候補(明細の CandidateProductId)が、確定する得意先でいま出した候補と、同じか。
    /// 下書きの行を指している明細だけを比べる(手で足した明細には、候補が無い。画面で消した行は、送られてこない)。
    /// 下書きの行の指し方は、先に確かめてある(<see cref="IntakeDraft.CheckLineReferences"/>)。
    /// </summary>
    private static bool ShownCandidatesMatch(
        IReadOnlyList<OrderIntakeConfirmationLine> lines, IReadOnlyList<IntakeDraftLine> candidates) =>
        lines.All(line =>
            line.DraftLineNumber is not { } lineNumber
            || candidates.Single(candidate => candidate.LineNumber == lineNumber).Product?.Id == line.CandidateProductId);

    /// <summary>
    /// 読み取りの結果に、その得意先の呼び名の表と、マスタを当てて、下書きを作る(<see cref="IntakeDraft.Build"/>)。
    /// その得意先の呼び名と、商品(読み取り役の候補のコードと、呼び名の商品)を、作業のまとまりの中で読む。
    /// 得意先は、呼ぶ側が決める(取り込むときは、読み取りから引いた候補。無ければ null で、呼び名の表は当てない。
    /// 得意先を選び直したときは、選び直した得意先)。
    /// </summary>
    private static async Task<IntakeDraft> BuildDraftAsync(
        IUnitOfWork unitOfWork,
        OrderDocumentReading reading,
        IntakeCustomer? customer,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var writtenNames = reading.Lines
            .Select(line => CustomerProductAlias.NormalizeWrittenName(line.WrittenName))
            .Where(normalized => normalized.IsSuccess)
            .Select(normalized => normalized.Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        IReadOnlyList<CustomerProductAlias> aliases = customer is null || writtenNames.Count == 0
            ? []
            : await unitOfWork.CustomerProductAliases.ListAsync(customer.Id, writtenNames, cancellationToken);

        var codes = reading.Lines
            .Select(line => line.ProductCode?.Trim())
            .OfType<string>()
            .Where(code => code.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var aliasProductIds = aliases.Select(alias => alias.ProductId).Distinct().ToList();
        var products = codes.Count == 0 && aliasProductIds.Count == 0
            ? []
            : await unitOfWork.OrderIntakes.ListProductsAsync(codes, aliasProductIds, cancellationToken);

        return IntakeDraft.Build(reading, customer, aliases, products, today);
    }

    /// <summary>
    /// 呼び名の表を覚える:下書きの行から来た明細で、商品が、確定した得意先で出した候補(<paramref name="candidates"/>。
    /// <see cref="CandidateLinesForAsync"/>)と違う(候補が空だったものを含む)とき、
    /// (確定した得意先, そろえた書き方) → 確定した商品。あれば変え、無ければ作る。どちらも監査の記録に残す(マスタの変更)。
    /// 候補のまま確定した行は、覚えない(得意先を選び直したあと、見直さずに確定しても、前の得意先の候補を、選び直した得意先の表に覚えない)。
    /// 同じ書き方の行が2つあって、違う商品にしたときは、あとの行の商品を覚える。
    /// 書き方がそろえられない(空・長すぎる・扱えない文字)行は、覚えない。
    /// </summary>
    private static async Task LearnAliasesAsync(
        IUnitOfWork unitOfWork,
        IReadOnlyList<IntakeDraftLine> candidates,
        IntakeConfirmedOrder confirmed,
        Actor actor,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var learned = new Dictionary<string, IntakeProduct>(StringComparer.Ordinal);
        foreach (var line in confirmed.Lines)
        {
            if (line.DraftLineNumber is not { } lineNumber)
            {
                continue;
            }

            var draftLine = candidates.Single(candidate => candidate.LineNumber == lineNumber);
            if (draftLine.Product?.Id == line.Product.Id)
            {
                continue;
            }

            var writtenName = CustomerProductAlias.NormalizeWrittenName(draftLine.WrittenName);
            if (writtenName.IsSuccess)
            {
                learned[writtenName.Value] = line.Product;
            }
        }

        if (learned.Count == 0)
        {
            return;
        }

        var existing = (await unitOfWork.CustomerProductAliases.ListAsync(confirmed.Customer.Id, learned.Keys.ToList(), cancellationToken))
            .ToDictionary(alias => alias.WrittenName, StringComparer.Ordinal);
        foreach (var (writtenName, product) in learned)
        {
            if (existing.TryGetValue(writtenName, out var alias))
            {
                if (alias.ProductId == product.Id)
                {
                    continue;
                }

                var before = CustomerProductAliasSnapshot.Of(alias);
                alias.ChangeProduct(product.Id, now);
                unitOfWork.AuditLogs.Record(
                    actor, now, TargetOf(alias, confirmed.Customer), AuditAction.Update, before, CustomerProductAliasSnapshot.Of(alias));
                continue;
            }

            var created = CustomerProductAlias.Create(Guid.CreateVersion7(now), confirmed.Customer.Id, writtenName, product.Id, now);
            if (created.IsFailure)
            {
                // 書き方は、そろえて確かめたものなので、かならず作れる
                throw new InvalidOperationException($"呼び名を作れませんでした({created.Error.Code})。");
            }

            unitOfWork.CustomerProductAliases.Add(created.Value);
            unitOfWork.AuditLogs.Record(
                actor, now, TargetOf(created.Value, confirmed.Customer), AuditAction.Create, null, CustomerProductAliasSnapshot.Of(created.Value));
        }
    }

    /// <summary>
    /// 取り込みの監査の記録の対象。取り込みには伝票の番号が無いので、人が見分けやすいファイル名を、対象の番号にする
    /// (作成と確定で同じ番号にして、1つの取り込みの記録を並べて探せるようにする)。
    /// 番号の長さの上限(50文字)を超えるファイル名は、頭から49文字に「…」を付ける(対になった文字の途中では切らない)。
    /// </summary>
    private static AuditTarget TargetOf(OrderDocumentIntake intake) =>
        new(AuditTargetType.OrderDocumentIntake, intake.Id, Shorten(intake.FileName, AuditLog.TargetNumberMaxLength));

    /// <summary>
    /// 呼び名の監査の記録の対象。番号は、得意先のコード(20文字まで)にする。得意先ごとの呼び名の変更を、番号で探せる。
    /// 書き方と商品は、前と後の中身に入る。
    /// </summary>
    private static AuditTarget TargetOf(CustomerProductAlias alias, IntakeCustomer customer) =>
        new(AuditTargetType.CustomerProductAlias, alias.Id, customer.Code);

    private static string Shorten(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        var length = maxLength - 1;
        if (char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }

        return string.Concat(text.AsSpan(0, length), "…");
    }
}
