using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;
using TonyaKit.Domain.Tax;

namespace TonyaKit.Domain.Billing;

/// <summary>
/// 請求書(適格請求書)。締め請求は、締めの日までの、まだ請求していない売上をまとめて1枚。都度請求は、売上1件ごとに1枚。
/// 発行した請求書は書き換えない。中身(会社・宛名・行・税率ごとの合計)は、発行した時の値を写して持つ。
/// 直すときは、取り消して出し直し、どちらも残す。
/// 返品と赤黒の赤は、マイナスの行として同じ請求書に載せる(適格請求書と適格返還請求書を1枚にする。docs/phase-1.md 1-3 の「始める前に決めること」の2つめの決定)。
/// 消費税額は、税率ごとに1回だけ計算する(<see cref="InvoiceTaxRule"/>)。
/// </summary>
public sealed class Invoice
{
    private readonly List<InvoiceLine> _lines = [];
    private readonly List<InvoiceTaxSummary> _taxSummaries = [];
    private readonly List<InvoiceSale> _sales = [];

    // 保存の仕組みが読み出すときに使う
    private Invoice()
    {
        Number = null!;
        IssuerName = null!;
        RegistrationNumber = null!;
        CustomerName = null!;
    }

    private Invoice(Guid id, string number, InvoiceInput input, string registrationNumber)
    {
        Id = id;
        Number = number;
        Status = InvoiceStatus.Issued;
        BillingMethod = input.Recipient.BillingMethod;
        CustomerId = input.Recipient.CustomerId;
        IssueDate = input.IssueDate;
        ClosingDate = input.Period?.ClosingDate;
        PeriodStart = input.Period?.Start;
        DueDate = input.DueDate;
        IssuerName = input.Issuer.CompanyName;
        IssuerAddress = input.Issuer.Address;
        IssuerPhone = input.Issuer.Phone;
        RegistrationNumber = registrationNumber;
        CustomerName = input.Recipient.Name;
        BillingAddress = input.Recipient.BillingAddress;
        RoundingMode = input.RoundingMode;
        IssuedAt = input.IssuedAt;
        ReplacesInvoiceId = input.Replaces?.Id;
        ReplacesInvoiceNumber = input.Replaces?.Number;
    }

    public Guid Id { get; private set; }

    /// <summary>請求書の番号(例:IV-2701-0001)。欠番を作らない(<see cref="InvoiceNumberCounter"/>)。</summary>
    public string Number { get; private set; }

    public InvoiceStatus Status { get; private set; }

    /// <summary>請求の形(締め・都度)。発行した時の得意先の形。</summary>
    public BillingMethod BillingMethod { get; private set; }

    public Guid CustomerId { get; private set; }

    /// <summary>請求の日(発行した日。日本時間の日付)。</summary>
    public DateOnly IssueDate { get; private set; }

    /// <summary>締めの日(締め請求だけ)。</summary>
    public DateOnly? ClosingDate { get; private set; }

    /// <summary>期間の初めの日(締め請求だけ。前の月の締めの日の次の日)。</summary>
    public DateOnly? PeriodStart { get; private set; }

    /// <summary>回収の期日(締め請求は締めの日、都度請求は請求の日から、得意先の回収の期日で出す)。</summary>
    public DateOnly DueDate { get; private set; }

    /// <summary>発行する会社の名前(発行した時の会社の設定)。</summary>
    public string IssuerName { get; private set; }

    public string? IssuerAddress { get; private set; }

    public string? IssuerPhone { get; private set; }

    /// <summary>登録番号(適格請求書発行事業者の番号)。かならず持つ。</summary>
    public string RegistrationNumber { get; private set; }

    /// <summary>受け取る会社の名前(発行した時の得意先の名前)。</summary>
    public string CustomerName { get; private set; }

    /// <summary>請求先の住所(発行した時の得意先の住所。無ければ null)。</summary>
    public string? BillingAddress { get; private set; }

    /// <summary>消費税額の端数処理(発行した時の会社の設定)。</summary>
    public RoundingMode RoundingMode { get; private set; }

    /// <summary>発行した時刻。</summary>
    public DateTimeOffset IssuedAt { get; private set; }

    /// <summary>取り消した時刻(取り消していなければ null)。</summary>
    public DateTimeOffset? CancelledAt { get; private set; }

    /// <summary>出し直した請求書なら、取り消した前の請求書。</summary>
    public Guid? ReplacesInvoiceId { get; private set; }

    /// <summary>
    /// 出し直した請求書なら、取り消した前の請求書の番号(発行した時に写して持つ。発行した請求書は書き換えないため)。
    /// 写しと画面に「この請求書は、IV-2701-0001 を取り消して出し直したものです」と載せる。
    /// 期1-4 より前に出し直した請求書は、番号を写していないので null(写しにも載っていない。前の請求書は <see cref="ReplacesInvoiceId"/> で分かる)。
    /// </summary>
    public string? ReplacesInvoiceNumber { get; private set; }

    /// <summary>
    /// 写し(発行した時の請求書のファイル。書類の保存に、種類「請求書」で入れたもの)。発行と同じ作業のまとまりで、保存の前に付ける。
    /// 付ける前は Guid.Empty。保存した請求書には、かならずある(DBでも必須で、書類の保存の書類を指す。付け忘れると、保存で断られる)。
    /// </summary>
    public Guid CopyDocumentId { get; private set; }

    /// <summary>行(売上の日・売上の番号・売上の行の順)。</summary>
    public IReadOnlyList<InvoiceLine> Lines => _lines.OrderBy(line => line.LineNumber).ToList();

    /// <summary>税率ごとの合計と消費税額(標準、軽減の順)。</summary>
    public IReadOnlyList<InvoiceTaxSummary> TaxSummaries =>
        _taxSummaries.OrderBy(summary => summary.TaxCategory).ThenByDescending(summary => summary.TaxPercent).ToList();

    /// <summary>
    /// この請求書に入れた売上(売上の Id の順)。取り消すと、どれも「取り消した」の印が付く(別の請求書に入れられるようになる)。
    /// DBからは集まりごとに文を分けて読むので、読んだ順は、DBの読み方しだいになる。発行の時と読み直した時で、
    /// 並び(監査の記録の中身など)が揺れないように、Id の順にそろえて返す。
    /// .NET の Guid の比べ方は、文字の形(xxxxxxxx-xxxx-…)の順と同じなので、時刻順の UUID(版7)の順と、DBの uuid の並びに合う。
    /// </summary>
    public IReadOnlyList<InvoiceSale> Sales => _sales.OrderBy(sale => sale.SaleId).ToList();

    /// <summary>税抜の合計(税率ごとの差し引きの額の合計)。</summary>
    public decimal TaxableAmount => _taxSummaries.Sum(summary => summary.TaxableAmount);

    /// <summary>消費税額の合計(税率ごとに1回だけ丸めた額の合計)。</summary>
    public decimal TaxAmount => _taxSummaries.Sum(summary => summary.TaxAmount);

    /// <summary>請求の金額(税込)。</summary>
    public decimal TotalAmount => TaxableAmount + TaxAmount;

    /// <summary>
    /// 請求書を発行する。売上の行を、発行した時の中身で写す(売上の日・番号・種類、元の売上の日と番号、商品のコードと名前、税率)。
    /// 行の税率は、売上の日(返品は、元の売上の日)に使う税率。赤と黒の売上の日は、もともと元の売上の日。
    /// 決まりに反していれば(登録番号が無い・売上が無い・締めの日がまだ来ていない・税率が無い)、失敗を返す。
    /// 渡し方のまちがい(ほかの得意先の売上・締めの日より後の売上・元の売上や商品を渡していない)は、例外にする。
    /// </summary>
    public static Result<Invoice> Issue(Guid id, string number, InvoiceInput input, InvoiceSource source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(source);
        EnsureWellFormed(input, source);

        var registrationNumber = input.Issuer.RegistrationNumber?.Trim();
        if (!RegistrationNumberRule.IsValid(registrationNumber))
        {
            return BillingErrors.RegistrationNumberRequired;
        }

        if (source.Sales.Count == 0)
        {
            return BillingErrors.NoSalesToInvoice;
        }

        if (input.Period is { } period && period.ClosingDate > input.IssueDate)
        {
            return BillingErrors.ClosingDateNotReached;
        }

        var invoice = new Invoice(id, number, input, registrationNumber!);
        var lineNumber = 0;
        foreach (var sale in source.Sales.OrderBy(sale => sale.SalesDate).ThenBy(sale => sale.Number, StringComparer.Ordinal))
        {
            var original = OriginalOf(sale, source);

            // 返品は、返品の日に立つが、税率は、元の売上の日の税率にする(元の取引の税率で返す)
            var taxDate = sale.Kind == SaleKind.Return ? original!.SalesDate : sale.SalesDate;
            foreach (var line in sale.Lines.OrderBy(line => line.LineNumber))
            {
                var rate = source.TaxRates.RateOn(line.TaxCategory, taxDate);
                if (rate.IsFailure)
                {
                    return rate.Error;
                }

                if (!source.Products.TryGetValue(line.ProductId, out var product))
                {
                    throw new ArgumentException("請求書に載せる商品の、コードと名前が渡されていません。", nameof(source));
                }

                invoice._lines.Add(new InvoiceLine(
                    Guid.CreateVersion7(input.IssuedAt),
                    ++lineNumber,
                    new InvoiceLineSale(sale.Id, sale.Number, sale.Kind, sale.SalesDate, original?.Number, original?.SalesDate),
                    product,
                    line.Quantity,
                    line.UnitPrice,
                    line.Amount,
                    line.TaxCategory,
                    rate.Value.Percent));
            }

            invoice._sales.Add(new InvoiceSale(sale.Id));
        }

        var totals = InvoiceTaxRule.Summarize(
            invoice._lines.Select(line => new InvoiceTaxableLine(line.TaxCategory, line.TaxPercent, line.Amount)),
            input.RoundingMode);
        foreach (var total in totals)
        {
            invoice._taxSummaries.Add(new InvoiceTaxSummary(
                Guid.CreateVersion7(input.IssuedAt), total.TaxCategory, total.TaxPercent, total.TaxableAmount, total.TaxAmount));
        }

        return invoice;
    }

    /// <summary>
    /// 写しを付ける。発行するときに1回だけ(保存したあとは、取り消しのほかは書き換えないので、付け直せない)。
    /// </summary>
    public void AttachCopy(Guid documentId)
    {
        if (documentId == Guid.Empty)
        {
            throw new ArgumentException("写しの書類の Id が空です。", nameof(documentId));
        }

        if (CopyDocumentId != Guid.Empty)
        {
            throw new InvalidOperationException("この請求書には、もう写しが付いています。写しは、発行するときに1回だけ付けます。");
        }

        CopyDocumentId = documentId;
    }

    /// <summary>
    /// 取り消す。中身はそのまま残し(番号も残す)、状態を取消にする。
    /// 入れていた売上は、どれも「取り消した」の印を付け、別の請求書(出し直した請求書)に入れられるようにする。
    /// </summary>
    public Result Cancel(DateTimeOffset cancelledAt)
    {
        if (Status == InvoiceStatus.Cancelled)
        {
            return BillingErrors.AlreadyCancelled;
        }

        Status = InvoiceStatus.Cancelled;
        CancelledAt = cancelledAt;
        foreach (var sale in _sales)
        {
            sale.Cancel();
        }

        return Result.Success();
    }

    private static Sale? OriginalOf(Sale sale, InvoiceSource source)
    {
        if (sale.OriginalSaleId is not { } originalSaleId)
        {
            return null;
        }

        return source.Originals.TryGetValue(originalSaleId, out var original)
            ? original
            : throw new ArgumentException($"売上 {sale.Number} の、元の売上が渡されていません。", nameof(source));
    }

    /// <summary>渡し方のまちがい(呼ぶ側のプログラムのまちがい)を、例外にする。</summary>
    private static void EnsureWellFormed(InvoiceInput input, InvoiceSource source)
    {
        var recipient = input.Recipient;
        if (!Enum.IsDefined(recipient.BillingMethod))
        {
            throw new ArgumentException("請求の形が、決まりに合いません。", nameof(input));
        }

        if ((recipient.BillingMethod == BillingMethod.Closing) != input.Period.HasValue)
        {
            throw new ArgumentException("締めの期間は、締め請求のときだけ渡します。", nameof(input));
        }

        if (recipient.BillingMethod == BillingMethod.PerSale && source.Sales.Count > 1)
        {
            throw new ArgumentException("都度請求の請求書には、売上を1件だけ入れます。", nameof(source));
        }

        if (source.Sales.DistinctBy(sale => sale.Id).Count() != source.Sales.Count)
        {
            throw new ArgumentException("同じ売上が、2回渡されています。", nameof(source));
        }

        if (input.Replaces is { } replaced && (replaced.Id == Guid.Empty || string.IsNullOrWhiteSpace(replaced.Number)))
        {
            throw new ArgumentException("出し直しの、取り消した前の請求書は、Id と番号を渡します。", nameof(input));
        }

        foreach (var sale in source.Sales)
        {
            if (sale.CustomerId != recipient.CustomerId)
            {
                throw new ArgumentException($"売上 {sale.Number} は、ほかの得意先の売上です。", nameof(source));
            }

            if (input.Period is { } period && sale.SalesDate > period.ClosingDate)
            {
                throw new ArgumentException($"売上 {sale.Number} は、締めの日より後の売上です。", nameof(source));
            }
        }
    }
}

/// <summary>請求書を発行するときに渡すもの(発行する会社・宛名・日付・端数処理)。</summary>
/// <param name="Period">締めの期間(締め請求だけ。都度請求は null)。</param>
/// <param name="Replaces">出し直しなら、取り消した前の請求書(Id と番号)。</param>
public sealed record InvoiceInput(
    InvoiceIssuer Issuer,
    InvoiceRecipient Recipient,
    DateOnly IssueDate,
    ClosingPeriod? Period,
    DateOnly DueDate,
    RoundingMode RoundingMode,
    DateTimeOffset IssuedAt,
    ReplacedInvoice? Replaces = null);

/// <summary>出し直しで取り消した、前の請求書(Id と番号)。番号は、出し直した請求書に写して、写しに載せる。</summary>
public readonly record struct ReplacedInvoice(Guid Id, string Number);

/// <summary>請求書を出す会社(発行した時の会社の設定を写す)。登録番号が無ければ、請求書は出せない。</summary>
public sealed record InvoiceIssuer(string CompanyName, string? Address, string? Phone, string? RegistrationNumber);

/// <summary>請求書の宛名(発行した時の得意先を写す)。</summary>
public sealed record InvoiceRecipient(Guid CustomerId, string Name, string? BillingAddress, BillingMethod BillingMethod);

/// <summary>
/// 請求書に載せる売上と、行を写すのに要るもの。
/// 元の売上(返品・赤・黒の元)は、元の売上の Id ごと。商品のコードと名前は、商品の Id ごと。
/// </summary>
public sealed record InvoiceSource(
    IReadOnlyCollection<Sale> Sales,
    IReadOnlyDictionary<Guid, Sale> Originals,
    IReadOnlyDictionary<Guid, InvoiceProduct> Products,
    TaxRateTable TaxRates);

/// <summary>請求書の行に写す、商品のコードと名前。</summary>
public readonly record struct InvoiceProduct(string Code, string Name);

/// <summary>請求書の行に写す、売上の中身(売上の Id・番号・種類・日と、元の売上の番号と日)。</summary>
public readonly record struct InvoiceLineSale(
    Guid SaleId,
    string SaleNumber,
    SaleKind SaleKind,
    DateOnly SalesDate,
    string? OriginalSaleNumber,
    DateOnly? OriginalSalesDate);
