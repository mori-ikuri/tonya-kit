using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.OrderIntake;

/// <summary>下書きに入れる得意先(候補か、確定した得意先)。名前とコードは、そのときのもの(直した所の書き方に使う)。</summary>
public sealed record IntakeCustomer(Guid Id, string Code, string Name);

/// <summary>下書きに入れる商品(候補か、確定した商品)。名前とコードは、そのときのもの(直した所の書き方に使う)。</summary>
public sealed record IntakeProduct(Guid Id, string Code, string Name);

/// <summary>下書きの商品の候補の出どころ。</summary>
public enum IntakeProductSource
{
    /// <summary>読み取り役の候補(候補が無いか、使えない商品のときは、商品は空)。</summary>
    Reader = 1,

    /// <summary>呼び名の表(前に人が直して確定したときに覚えた、得意先の書き方 → 商品)。</summary>
    Alias = 2,
}

/// <summary>
/// 下書きの明細の1行。LineNumber は、下書きの行の番号(1から。注文書に書いてある順)。
/// WrittenName は、書いてある品名(得意先の書き方)。数量と単位は、読み取りのまま(数量が読めなければ null)。
/// Product は、商品の候補(無ければ null)。ProductSource は、その候補の出どころ。
/// </summary>
public sealed record IntakeDraftLine(
    int LineNumber,
    string WrittenName,
    int? Quantity,
    QuantityUnit Unit,
    IntakeProduct? Product,
    IntakeProductSource ProductSource);

/// <summary>
/// 取り込みの下書き:読み取りの結果に、マスタと呼び名の表を当てたもの。人は、原本を見ながら、これを直して確定する。
/// 得意先は候補(無ければ null)と、書いてある名前。注文書の日付は、読めなければ取り込んだ日(今日)。
/// 見せた下書きは、取り込みに残し、確定した中身との差を「直した所」にする(<see cref="IntakeAmendments"/>)。
/// </summary>
public sealed record IntakeDraft(
    IntakeCustomer? Customer,
    string? CustomerWrittenName,
    DateOnly DocumentDate,
    DateOnly? RequestedDeliveryDate,
    IReadOnlyList<IntakeDraftLine> Lines,
    IReadOnlyList<string> UnreadableParts)
{
    /// <summary>
    /// 読んだ得意先から、得意先の候補を引く。読み取り役の候補のコード(前後の空白を除いて、そのまま)で引き、
    /// 無ければ(コードが無いか、そのコードの得意先が無ければ)、書いてある名前で引く。名前は、そろえた形
    /// (NFKC・前後の空白を除く・続く空白を1つに)で比べ、合う得意先が1つだけのときに、それを候補にする。
    /// 引けなければ null(得意先は、人が選ぶ)。
    /// </summary>
    public static IntakeCustomer? FindCustomer(OrderDocumentReadingCustomer? read, IEnumerable<IntakeCustomer> customers)
    {
        ArgumentNullException.ThrowIfNull(customers);

        if (read is null)
        {
            return null;
        }

        var all = customers.ToList();
        var code = read.CustomerCode?.Trim();
        if (!string.IsNullOrEmpty(code))
        {
            var byCode = all.SingleOrDefault(customer => string.Equals(customer.Code, code, StringComparison.Ordinal));
            if (byCode is not null)
            {
                return byCode;
            }
        }

        var name = WrittenText.Normalize(read.WrittenName);
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var byName = all
            .Where(customer => string.Equals(WrittenText.Normalize(customer.Name), name, StringComparison.Ordinal))
            .ToList();
        return byName.Count == 1 ? byName[0] : null;
    }

    /// <summary>
    /// 下書きを作る。明細ごとに、(得意先, そろえた書き方)が呼び名の表にあれば、その商品を候補にする(出どころ:呼び名の表)。
    /// 無ければ、読み取り役の商品の候補(コードで引く)にする(出どころ:読み取り役)。候補が無いか、使えない商品なら、商品は空。
    /// 数量と単位は、読み取りのまま。注文書の日付は、読み取りのまま(読めなければ今日)。読めなかった所は、そのまま並べる。
    /// </summary>
    /// <param name="reading">読み取りの結果。</param>
    /// <param name="customer">得意先の候補(<see cref="FindCustomer"/>。無ければ null。null なら、呼び名の表は当てない)。</param>
    /// <param name="aliases">その得意先の呼び名の表(ほかの得意先の行は、当てない)。</param>
    /// <param name="products">
    /// 使える商品(読み取り役の候補のコードの商品と、呼び名の表の商品)。ここに無い商品は、使えない商品として扱う
    /// (呼び名の表の商品が使えなければ、読み取り役の候補にする)。
    /// </param>
    /// <param name="today">取り込んだ日(日本時間)。注文書の日付が読めなかったときに使う。</param>
    public static IntakeDraft Build(
        OrderDocumentReading reading,
        IntakeCustomer? customer,
        IEnumerable<CustomerProductAlias> aliases,
        IEnumerable<IntakeProduct> products,
        DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(reading);
        ArgumentNullException.ThrowIfNull(reading.Lines);
        ArgumentNullException.ThrowIfNull(reading.UnreadableParts);
        ArgumentNullException.ThrowIfNull(aliases);
        ArgumentNullException.ThrowIfNull(products);

        var usable = products.DistinctBy(product => product.Id).ToList();
        var productsById = usable.ToDictionary(product => product.Id);
        var productsByCode = usable.ToDictionary(product => product.Code, StringComparer.Ordinal);
        var aliasProducts = customer is null
            ? new Dictionary<string, Guid>(StringComparer.Ordinal)
            : aliases
                .Where(alias => alias.CustomerId == customer.Id)
                .ToDictionary(alias => alias.WrittenName, alias => alias.ProductId, StringComparer.Ordinal);

        var lines = new List<IntakeDraftLine>(reading.Lines.Count);
        foreach (var read in reading.Lines)
        {
            var (product, source) = CandidateOf(read, aliasProducts, productsById, productsByCode);
            lines.Add(new IntakeDraftLine(lines.Count + 1, read.WrittenName, read.Quantity, read.Unit, product, source));
        }

        return new IntakeDraft(
            customer,
            reading.Customer?.WrittenName,
            reading.DocumentDate ?? today,
            reading.RequestedDeliveryDate,
            lines,
            reading.UnreadableParts.ToList());
    }

    /// <summary>
    /// 確定する明細が指す下書きの行(手で足した行は null)が、下書きにあり、2回指されていないかを確かめる。
    /// 古い画面から確定しようとしたときなどに、行の取り違えを、確定の前に断る。
    /// </summary>
    public Result CheckLineReferences(IEnumerable<int?> draftLineNumbers)
    {
        ArgumentNullException.ThrowIfNull(draftLineNumbers);

        var referenced = new HashSet<int>();
        foreach (var number in draftLineNumbers)
        {
            if (number is not { } lineNumber)
            {
                continue;
            }

            if (!Lines.Any(line => line.LineNumber == lineNumber) || !referenced.Add(lineNumber))
            {
                return IntakeErrors.DraftLineNotFound;
            }
        }

        return Result.Success();
    }

    private static (IntakeProduct? Product, IntakeProductSource Source) CandidateOf(
        OrderDocumentReadingLine read,
        Dictionary<string, Guid> aliasProducts,
        Dictionary<Guid, IntakeProduct> productsById,
        Dictionary<string, IntakeProduct> productsByCode)
    {
        // 呼び名の表が先(人が前に直した対応は、読み取り役の候補より確か)
        var writtenName = CustomerProductAlias.NormalizeWrittenName(read.WrittenName);
        if (writtenName.IsSuccess
            && aliasProducts.TryGetValue(writtenName.Value, out var aliasProductId)
            && productsById.TryGetValue(aliasProductId, out var aliasProduct))
        {
            return (aliasProduct, IntakeProductSource.Alias);
        }

        var code = read.ProductCode?.Trim();
        var candidate = string.IsNullOrEmpty(code) ? null : productsByCode.GetValueOrDefault(code);
        return (candidate, IntakeProductSource.Reader);
    }
}
